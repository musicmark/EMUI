// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.EventSystems;

namespace EMUI.Host.Systems {
    /// <summary>
    /// hotkey_manager의 입력 차단: EMUI 입력칸에 포커스가 있는 동안만 게임과 다른 모드의 키 입력을 막습니다.
    /// EMUI가 쓰는 유일한 Harmony 패치입니다 (docs/ARCHITECTURE.md §5.1 예외).
    /// - UnityEngine.Input의 키 메서드(GetKey/GetKeyDown/GetKeyUp, inputString)
    /// - ADOFAI RDInput(메뉴·게임 입력 집계), AsyncInput(SkyHook 비동기 입력)
    /// - anyKeyDown은 Unity 내부 호출이라 직접 패치할 수 없어, 이를 쓰는 게임 메서드에서 호출만 바꿔 끼웁니다.
    /// EMUI 자신의 키 읽기는 EmuiRawInput(Unity 내부 호출 직접 사용)을 거쳐 차단되지 않습니다.
    /// 게임 타입은 이름으로 찾으므로, 게임 업데이트로 대상이 사라지면 그 패치만 건너뛰고 로그에 남깁니다.
    /// </summary>
    internal static class InputGate {
        private static int _mainThread;
        private static int _frame = -1;
        private static bool _focused;
        private static Transform? _emuiRoot;
        private static GameObject? _lastSelected;
        private static TMPro.TMP_InputField? _lastField;

        /// <summary>테스트용: 입력칸 포커스와 관계없이 차단 (--emui-phase3-test).</summary>
        public static bool ForceBlock;
        public static int Installed { get; private set; }
        public static int BlockedCalls;

        /// <summary>EMUI 입력칸에 포커스가 있는지 (프레임당 1회 계산, 메인 스레드 밖에서는 마지막 값).</summary>
        public static bool TextFocused {
            get {
                if (Thread.CurrentThread.ManagedThreadId != _mainThread) return _focused;
                int f = Time.frameCount;
                if (f != _frame) { _frame = f; _focused = ComputeFocused(); }
                return _focused;
            }
        }

        /// <summary>추가 차단 조건 (예: undo_redo 창 위에서 Ctrl 누름). 메인 스레드에서 프레임당 1회만 계산합니다.</summary>
        public static Func<bool>? ExtraBlock;
        private static int _extraFrame = -1;
        private static bool _extra;

        private static bool Extra {
            get {
                if (ExtraBlock == null) return false;
                if (Thread.CurrentThread.ManagedThreadId != _mainThread) return _extra;
                int f = Time.frameCount;
                if (f != _extraFrame) {
                    _extraFrame = f;
                    try { _extra = ExtraBlock(); } catch { _extra = false; }
                }
                return _extra;
            }
        }

        public static bool Blocking => ForceBlock || TextFocused || Extra;

        private static bool ComputeFocused() {
            var es = EventSystem.current;
            var sel = es != null ? es.currentSelectedGameObject : null;
            if (sel == null) { _lastSelected = null; _lastField = null; return false; }
            if (!ReferenceEquals(sel, _lastSelected)) {
                _lastSelected = sel;
                _lastField = _emuiRoot != null && sel.transform.IsChildOf(_emuiRoot) ? sel.GetComponent<TMPro.TMP_InputField>() : null;
            }
            return _lastField != null && _lastField.isFocused;
        }

        public static void Install(Transform emuiRoot) {
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            _emuiRoot = emuiRoot;
            var h = new HarmonyLib.Harmony("emui.host.inputgate");
            var skipped = new List<string>();
            var boolBlock = new HarmonyMethod(typeof(InputGate), nameof(BlockBool));

            void Prefix(MethodBase? m, HarmonyMethod p, string label) {
                if (m == null) { skipped.Add(label); return; }
                try { h.Patch(m, prefix: p); Installed++; }
                catch (Exception e) { skipped.Add($"{label} ({e.GetType().Name})"); }
            }

            // UnityEngine.Input (게임·다른 모드 공통)
            foreach (var name in new[] { "GetKey", "GetKeyDown", "GetKeyUp" }) {
                Prefix(AccessTools.Method(typeof(Input), name, new[] { typeof(KeyCode) }), boolBlock, $"Input.{name}(KeyCode)");
                Prefix(AccessTools.Method(typeof(Input), name, new[] { typeof(string) }), boolBlock, $"Input.{name}(string)");
            }
            Prefix(AccessTools.PropertyGetter(typeof(Input), "inputString"), new HarmonyMethod(typeof(InputGate), nameof(BlockString)), "Input.inputString");

            // ADOFAI 입력 집계
            var rd = AccessTools.TypeByName("RDInput");
            if (rd == null) skipped.Add("RDInput");
            else {
                Prefix(AccessTools.Method(rd, "GetState"), boolBlock, "RDInput.GetState");
                Prefix(AccessTools.Method(rd, "GetMain"), new HarmonyMethod(typeof(InputGate), nameof(BlockInt)), "RDInput.GetMain");
                Prefix(AccessTools.Method(rd, "GetStateKeys"), new HarmonyMethod(typeof(InputGate), nameof(BlockList)), "RDInput.GetStateKeys");
                foreach (var n in new[] { "WentDown", "WentUp", "IsDown" }) Prefix(AccessTools.Method(rd, n, new[] { typeof(KeyCode) }), boolBlock, "RDInput." + n);
                foreach (var n in new[] { "holdingControl", "holdingShift", "holdingAlt" }) Prefix(AccessTools.PropertyGetter(rd, n), boolBlock, "RDInput." + n);
            }
            var async = AccessTools.TypeByName("AsyncInput");
            if (async == null) skipped.Add("AsyncInput");
            else foreach (var m in AccessTools.GetDeclaredMethods(async).Where(m => m.IsStatic && m.ReturnType == typeof(bool) && m.Name.StartsWith("GetKey", StringComparison.Ordinal)))
                Prefix(m, boolBlock, "AsyncInput." + m.Name);

            // Input.anyKeyDown(내부 호출)을 쓰는 게임 메서드: 호출만 InputGate.AnyKeyDown으로 교체
            var anyKeyDown = AccessTools.PropertyGetter(typeof(Input), "anyKeyDown");
            var tr = new HarmonyMethod(typeof(InputGate), nameof(ReplaceAnyKeyDown));
            foreach (var (type, method) in new[] { ("scrController", "Update"), ("scrPlayer", "ValidInputWasTriggered"), ("scnCalibration", "GetInputTypeForDown"), ("RDCheatCode", "CheckCheatCode") }) {
                var t = AccessTools.TypeByName(type);
                var m = t != null ? AccessTools.Method(t, method) : null;
                if (m == null) { skipped.Add($"{type}.{method}"); continue; }
                try { h.Patch(m, transpiler: tr); Installed++; }
                catch (Exception e) { skipped.Add($"{type}.{method} ({e.GetType().Name})"); }
            }
            _ = anyKeyDown;

            MelonLogger.Msg($"[EMUI] Input gate: {Installed} patches" + (skipped.Count > 0 ? $"; skipped: {string.Join(", ", skipped)}" : ""));
        }

        // ---- 패치 본문 (Blocking이 false면 원래 메서드를 그대로 실행)

        private static bool BlockBool(ref bool __result) {
            if (!Blocking) return true;
            __result = false; BlockedCalls++;
            return false;
        }

        private static bool BlockInt(ref int __result) {
            if (!Blocking) return true;
            __result = 0; BlockedCalls++;
            return false;
        }

        private static bool BlockString(ref string __result) {
            if (!Blocking) return true;
            __result = ""; BlockedCalls++;
            return false;
        }

        private static bool BlockList(IList keys) {
            if (!Blocking) return true;
            keys?.Clear(); BlockedCalls++;
            return false;
        }

        public static bool AnyKeyDown() => !Blocking && Input.anyKeyDown;

        private static IEnumerable<CodeInstruction> ReplaceAnyKeyDown(IEnumerable<CodeInstruction> code) {
            var target = AccessTools.PropertyGetter(typeof(Input), "anyKeyDown");
            var repl = AccessTools.Method(typeof(InputGate), nameof(AnyKeyDown));
            foreach (var ins in code) {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && Equals(ins.operand, target)) ins.operand = repl;
                yield return ins;
            }
        }
    }
}
