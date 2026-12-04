// SPDX-License-Identifier: LGPL-3.0-or-later
// source-embedded 런타임 (spec/EMUI_CONFIG.md §2, ARCHITECTURE.md §2.2-3).
// 빌드 시 EMUI.Source.targets가 이 파일을 모드 전용 이름공간(EmuiEmbeddedNamespace, 기본 <RootNamespace>.Emui)으로 옮겨 모드 DLL에 넣습니다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Host.Logic;
using EMUI.Host.Runtime;
using EMUI.O5Kit.Core;
using EMUI.O5Kit.Factory;
using EMUI.O5Kit.Input;
using UnityEngine;

namespace EMUI.Embedded {
    /// <summary>
    /// source-embedded 모드의 진입점. <see cref="Start"/>를 모드 초기화 때 한 번 부르면:
    /// <list type="bullet">
    /// <item>EMUI Host(와 Bridge)가 설치되어 있으면 중앙 런처에 합류합니다 (창은 Host가 그림).</item>
    /// <item>없으면 모드 안에 포함된 위젯만으로 창 하나를 직접 띄우고, <c>toggleKey</c>로 엽니다 (단독 폴백).</item>
    /// </list>
    /// Bridge 형식은 별칭 참조(extern alias)로 격리된 <see cref="BridgeJoin"/> 안에서만 쓰므로, Bridge가 없어도 이 모드는 로드됩니다.
    /// 여기서 쓰는 <c>EMUI.Bridge.IEmuiGeneratedWindow</c>는 모드 안에 함께 컴파일된 사본입니다.
    /// </summary>
    public static class EmuiEmbedded {
        private static readonly Dictionary<string, EmbeddedRuntime> Runtimes = new Dictionary<string, EmbeddedRuntime>(StringComparer.Ordinal);

        /// <param name="window">[EmuiWindow] 생성 창.</param>
        /// <param name="toggleKey">단독 실행일 때 창을 여닫는 단축키 ("Ctrl+Shift+M" 형식, 키 이름은 KeyCode 이름).</param>
        public static void Start(IEmuiGeneratedWindow window, string toggleKey = "Ctrl+Shift+M") {
            if (window == null) throw new ArgumentNullException(nameof(window));
            var id = window.Descriptor.ModId;
            if (Runtimes.ContainsKey(id)) return;
            var go = new GameObject("EMUI.Embedded:" + id);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var rt = go.AddComponent<EmbeddedRuntime>();
            rt.Init(window, toggleKey, BridgeJoin.TryRegister(window));
            Runtimes[id] = rt;
        }

        /// <summary>창을 닫고 런타임을 정리합니다 (모드 비활성화 시).</summary>
        public static void Stop(IEmuiGeneratedWindow window) {
            if (window == null || !Runtimes.TryGetValue(window.Descriptor.ModId, out var rt)) return;
            Runtimes.Remove(window.Descriptor.ModId);
            rt.Shutdown();
        }

        /// <summary>
        /// 단독 실행 중이면 창을 열거나 닫습니다 (모드가 자체 버튼·명령으로 열 때). Hub 합류 중이면 아무것도 하지 않습니다
        /// (그때는 중앙 런처에서 엽니다). 창이 열려 있으면 true.
        /// </summary>
        public static bool Toggle(IEmuiGeneratedWindow window) =>
            window != null && Runtimes.TryGetValue(window.Descriptor.ModId, out var rt) && rt && rt.ToggleWindow();

        /// <summary>현재 동작 방식 ("hub", "standalone", "pending", 없으면 null). 진단·테스트용.</summary>
        public static string? ModeOf(IEmuiGeneratedWindow window) =>
            window != null && Runtimes.TryGetValue(window.Descriptor.ModId, out var rt) && rt ? rt.Mode : null;

        /// <summary>진단용: 단독 실행 창의 GameObject 수.</summary>
        public static int WindowObjectCount(IEmuiGeneratedWindow window) =>
            window != null && Runtimes.TryGetValue(window.Descriptor.ModId, out var rt) && rt ? rt.WindowObjectCount : 0;

        internal static void Log(string modId, string msg) => Debug.Log($"[EMUI.Embedded:{modId}] {msg}");
    }

    /// <summary>모드마다 하나. Hub 합류 대기 → (Host 없음) 단독 실행.</summary>
    internal sealed class EmbeddedRuntime : MonoBehaviour {
        /// <summary>Bridge는 있는데 Host가 아직 붙지 않았을 때 기다리는 시간 (MelonLoader 모드 로드 순서 대비).</summary>
        private const float HostWaitSeconds = 3f;

        private IEmuiGeneratedWindow _w = null!;
        private string _id = "";
        private KeyCombo _combo = null!;
        private KeyCode _key;
        private float _waitUntil;

        private O5Context? _ctx;
        private O5WindowManager? _wm;
        private O5Window? _win;
        private DocWindow? _doc;
        private EmuiDocument? _parsed;
        private float _saveDue = -1f;

        public string Mode { get; private set; } = "pending";

        public void Init(IEmuiGeneratedWindow w, string toggleKey, bool registeredWithBridge) {
            _w = w;
            _id = w.Descriptor.ModId;
            if (!KeyCombo.TryParse(toggleKey, out _combo) || !Enum.TryParse(_combo.Key, true, out _key)) {
                KeyCombo.TryParse("Ctrl+Shift+M", out _combo);
                _key = KeyCode.M;
            }
            if (registeredWithBridge) {
                Mode = "pending";
                _waitUntil = Time.unscaledTime + HostWaitSeconds;
            } else {
                StartStandalone("EMUI Bridge 없음");
            }
        }

        private void Update() {
            if (Mode == "pending") {
                if (BridgeJoin.HostAttached()) {
                    Mode = "hub";
                    EmuiEmbedded.Log(_id, "EMUI Host에 합류했습니다 (중앙 런처에서 열기).");
                    enabled = false;
                } else if (Time.unscaledTime >= _waitUntil) {
                    BridgeJoin.Unregister(_id);
                    StartStandalone("EMUI Host 없음");
                }
                return;
            }
            if (Mode != "standalone") return;

            if (EmuiRawInput.GetKeyDown(_key) && ModifiersMatch()) { if (_win == null) Open(); else Close(); }
            if (_win != null && EmuiRawInput.GetKeyDown(KeyCode.Escape)) Close();
            if (_win != null && _ctx != null && _wm != null) {
#if EMUI_USE_UNDO_REDO
                bool ctrl = EmuiRawInput.GetKey(KeyCode.LeftControl) || EmuiRawInput.GetKey(KeyCode.RightControl);
                if (ctrl && _doc != null && (EmuiRawInput.GetKeyDown(KeyCode.Z) || EmuiRawInput.GetKeyDown(KeyCode.Y))) {
                    bool shift = EmuiRawInput.GetKey(KeyCode.LeftShift) || EmuiRawInput.GetKey(KeyCode.RightShift);
                    if (EmuiRawInput.GetKeyDown(KeyCode.Y) || shift) _doc.Redo(); else _doc.Undo();
                }
#endif
                // Host와 같은 이벤트 기반 틱: 입력이 없으면 컨트롤 틱을 건너뜁니다 (입력 후 0.5초는 계속).
                if (InputActivity()) _tickUntil = Time.unscaledTime + 0.5f;
                if (Time.unscaledTime <= _tickUntil) O5Object.TickAll(); // 이 모드에 포함된 O5Kit 사본의 정적 상태라 다른 모드와 공유하지 않습니다.
                _ctx.Shapes.Tick(_wm.Canvas.Canvas.scaleFactor);
                _ctx.Tooltip.Tick();
            }
            if (_saveDue >= 0f && Time.unscaledTime >= _saveDue) FlushPersist();
        }

        private Vector2 _lastMouse;
        private float _tickUntil;

        private bool InputActivity() {
            var mouse = O5Input.MousePosition;
            bool moved = Application.isFocused && (mouse - _lastMouse).sqrMagnitude > 0.01f;
            _lastMouse = mouse;
            return moved || O5Input.GetMouseButton(0) || O5Input.GetMouseButton(1) || O5Input.GetMouseButton(2)
                || O5Input.MouseScrollDelta.sqrMagnitude > 0f || UnityEngine.Input.anyKey;
        }

        private bool ModifiersMatch() {
            bool ctrl = EmuiRawInput.GetKey(KeyCode.LeftControl) || EmuiRawInput.GetKey(KeyCode.RightControl);
            bool shift = EmuiRawInput.GetKey(KeyCode.LeftShift) || EmuiRawInput.GetKey(KeyCode.RightShift);
            bool alt = EmuiRawInput.GetKey(KeyCode.LeftAlt) || EmuiRawInput.GetKey(KeyCode.RightAlt);
            return ctrl == _combo.Ctrl && shift == _combo.Shift && alt == _combo.Alt;
        }

        // ------------------------------------------------------------------ 단독 실행

        /// <summary>binary_layout이면 .emuib를 읽고(해석기 없음), 아니면 .emui 원문을 해석·검증합니다.</summary>
        private EmuiDocument? LoadDoc(DiagnosticBag bag) {
            if (_w is EMUI.Bridge.IEmuiBinaryWindow bw && bw.Binary != null && bw.Binary.Length > 0) {
                try { return EMUI.Format.Binary.EmuibReader.Read(bw.Binary, _id + ".emuib"); }
                catch (FormatException ex) { bag.Add(EmuiDiagnosticCodes.Syntax, 1, 1, ex.Message); return null; }
            }
#if EMUI_OPT_BINARY_LAYOUT
            bag.Add(EmuiDiagnosticCodes.Syntax, 1, 1, "binary_layout 빌드인데 .emuib가 없습니다.");
            return null;
#else
            return EmuiDocument.Load(_w.Source, _id + ".emui", bag);
#endif
        }

        private void StartStandalone(string reason) {
            Mode = "standalone";
            var bag = new DiagnosticBag(_id + ".emui");
            _parsed = LoadDoc(bag);
            if (bag.HasErrors) {
                Debug.LogError($"[EMUI.Embedded:{_id}] .emui 오류로 창을 만들 수 없습니다:\n" + string.Join("\n", bag.Items.Where(x => x.Severity == EmuiSeverity.Error).Take(5)));
                _parsed = null;
                return;
            }
            LoadPersist();
#if EMUI_OPT_BUNDLED_FONTS
            IFontProvider? fonts = null; // O5Kit 기본: 모드에 포함된 SUIT·JetBrains Mono
#else
            IFontProvider? fonts = new OsFontProvider(); // bundled_fonts = false: OS 글꼴 (DLL 크기 절감)
#endif
            _ctx = new O5Context(config: new O5Config { UIScale = 1f }, theme: O5Theme.Dark, fonts: fonts);
            _wm = O5WindowManager.Create(_ctx, transform, "EMUI.Embedded.Windows");
            _ctx.Tooltip.Initialize(_wm.Canvas.Root.transform);
            EmuiEmbedded.Log(_id, $"{reason}: 단독 실행합니다. {_combo}로 창을 엽니다.");
        }

        public bool ToggleWindow() {
            if (Mode != "standalone") return false;
            if (_win == null) Open(); else Close();
            return _win != null;
        }

        /// <summary>진단용: 열린 창의 GameObject 수 (닫혀 있으면 0).</summary>
        public int WindowObjectCount => _win != null ? _win.Rect.GetComponentsInChildren<Transform>(true).Length : 0;

        private void Open() {
            if (_ctx == null || _wm == null || _parsed == null) return;
            var d = _w.Descriptor;
            var title = _parsed.Window.TryGetValue("title", out var te) ? TextResolver.Resolve(_parsed, te.Value.String, "auto") : d.DisplayName;
            _win = _wm.Create(new O5WindowOptions {
                Id = "emui.embedded." + _id, Title = title, Size = new Vector2(d.Width, d.Height), MinSize = new Vector2(240f, 160f),
                Resizable = true, ClipContent = true,
            });
            _win.CloseRequested += _ => Close();
            var (_, content, _) = O5Factory.ScrollView(_ctx, _win.Content, spacing: 6f);
            var opts = new DocOptions();
#if EMUI_USE_UNDO_REDO
            opts.Undo = true;
#endif
#if EMUI_USE_PROFILES
            opts.ProfileDir = Path.Combine(Path.GetDirectoryName(PersistPath())!, "profiles");
#endif
            _doc = new DocWindow(_ctx, (RectTransform)_wm.Canvas.Root.transform, _parsed, _w, "auto", OnFault, () => _saveDue = Time.unscaledTime + 0.5f, opts);
            try { _doc.Build(content); } catch (Exception e) { OnFault("Build", e); }
        }

        private void Close() {
            FlushPersist();
            _doc?.Dispose();
            _doc = null;
            if (_win != null && _wm != null && !_win.IsDisposed) _wm.Destroy(_win);
            _win = null;
        }

        private void OnFault(string what, Exception e) {
            Debug.LogError($"[EMUI.Embedded:{_id}] {what} threw: {e}");
        }

        // ------------------------------------------------------------------ auto_persist (Host와 같은 파일 형식·위치)

        private string PersistPath() {
            var root = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData");
            var safe = _id;
            foreach (var c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
            return Path.Combine(Path.Combine(Path.Combine(root, "EMUI"), safe), "settings.json");
        }

        private void LoadPersist() {
            if (_parsed == null || _w.PersistSlots.Count == 0) return;
            try {
                var path = PersistPath();
                if (File.Exists(path)) PersistLogic.Load(_w, _parsed, File.ReadAllText(path, Encoding.UTF8));
            } catch (Exception e) { OnFault("persist load", e); }
        }

        private void FlushPersist() {
            if (_saveDue < 0f || _parsed == null) return;
            _saveDue = -1f;
            try {
                var path = PersistPath();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, PersistLogic.Save(_w, _parsed), new UTF8Encoding(false));
            } catch (Exception e) { Debug.LogWarning($"[EMUI.Embedded:{_id}] 설정 저장 실패: {e.Message}"); }
        }

        public void Shutdown() {
            if (Mode == "pending" || Mode == "hub") BridgeJoin.Unregister(_id);
            try { Close(); } catch { /* 종료 중 */ }
            try { _wm?.Dispose(); _ctx?.Dispose(); } catch { /* 종료 중 */ }
            if (this) Destroy(gameObject);
        }

        private void OnApplicationQuit() {
            try { FlushPersist(); } catch { /* 종료 중 */ }
        }
    }
}
