// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using EMUI.Bridge;
using EMUI.Host.Logic;
using EMUI.O5Kit.Input;
using MelonLoader;
using UnityEngine;

namespace EMUI.Host.Systems {
    /// <summary>
    /// hotkey_manager: EmuiHotkeys에 등록된 단축키를 실행하고, 조합 충돌(런처 단축키 포함)을 표시하며,
    /// 사용자 재지정을 host.json에 저장합니다. EMUI 입력칸 포커스 중에는 실행하지 않습니다.
    /// </summary>
    internal sealed class HotkeyService {
        public const string LauncherKey = "emui.host/launcher";

        private sealed class Bound {
            public EmuiHotkey Hotkey = null!;
            public KeyCode Key;
            public KeyCombo Combo = null!;
        }

        private readonly HostSettings _settings;
        private readonly Func<string> _launcherCombo;
        private readonly List<Bound> _bound = new List<Bound>();
        private volatile bool _dirty = true;

        public HotkeyService(HostSettings settings, Func<string> launcherCombo) {
            _settings = settings;
            _launcherCombo = launcherCombo;
            EmuiHotkeys.Changed += () => _dirty = true;
        }

        public event Action? TableChanged;
        public bool LauncherConflicts { get; private set; }
        public int Count => _bound.Count;

        public void MarkDirty() => _dirty = true;

        /// <summary>매 프레임: 테이블이 바뀌었으면 다시 계산하고, 눌린 단축키를 실행합니다.</summary>
        public void Update(bool textInputFocused) {
            if (_dirty) Rebuild();
            if (textInputFocused || _bound.Count == 0) return;
            for (int i = 0; i < _bound.Count; i++) {
                var b = _bound[i];
                if (b.Hotkey.HasConflict || !EmuiRawInput.GetKeyDown(b.Key) || !ModifiersMatch(b.Combo)) continue;
                try { b.Hotkey.OnPressed(); }
                catch (Exception e) { MelonLogger.Error($"[EMUI] hotkey '{b.Hotkey.ModId}/{b.Hotkey.Id}' threw: {e}"); }
            }
        }

        public static bool ModifiersMatch(KeyCombo c) {
            bool ctrl = EmuiRawInput.GetKey(KeyCode.LeftControl) || EmuiRawInput.GetKey(KeyCode.RightControl);
            bool shift = EmuiRawInput.GetKey(KeyCode.LeftShift) || EmuiRawInput.GetKey(KeyCode.RightShift);
            bool alt = EmuiRawInput.GetKey(KeyCode.LeftAlt) || EmuiRawInput.GetKey(KeyCode.RightAlt);
            return ctrl == c.Ctrl && shift == c.Shift && alt == c.Alt;
        }

        /// <summary>재지정합니다. null이면 기본값으로 되돌리고, ""이면 해제합니다. 해석할 수 없으면 false.</summary>
        public bool Rebind(EmuiHotkey hk, string? combo) {
            var key = HotkeyLogic.Key(hk.ModId, hk.Id);
            if (combo == null) _settings.HotkeyOverrides.Remove(key);
            else {
                combo = combo.Trim();
                if (combo.Length > 0) {
                    if (!TryKey(combo, out _, out var parsed)) return false;
                    combo = parsed.ToString();
                }
                if (string.Equals(combo, hk.DefaultCombo, StringComparison.OrdinalIgnoreCase)) _settings.HotkeyOverrides.Remove(key);
                else _settings.HotkeyOverrides[key] = combo;
            }
            _dirty = true;
            return true;
        }

        private void Rebuild() {
            _dirty = false;
            _bound.Clear();
            var all = EmuiHotkeys.All;
            var combos = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(LauncherKey, _launcherCombo()) };
            foreach (var hk in all) {
                hk.Combo = HotkeyLogic.Effective(HotkeyLogic.Key(hk.ModId, hk.Id), hk.DefaultCombo, _settings.HotkeyOverrides);
                combos.Add(new KeyValuePair<string, string>(HotkeyLogic.Key(hk.ModId, hk.Id), hk.Combo));
            }
            var conflicts = HotkeyLogic.FindConflicts(combos);
            LauncherConflicts = conflicts.Contains(LauncherKey);
            foreach (var hk in all) {
                var k = HotkeyLogic.Key(hk.ModId, hk.Id);
                bool was = hk.HasConflict;
                hk.HasConflict = conflicts.Contains(k);
                if (hk.HasConflict && !was)
                    MelonLogger.Warning($"[EMUI] 단축키 충돌: '{k}' ({hk.Combo})가 다른 단축키와 겹쳐 실행되지 않습니다. EMUI 설정에서 바꿀 수 있습니다.");
                if (hk.Combo.Length == 0) continue;
                if (!TryKey(hk.Combo, out var key, out var combo)) {
                    MelonLogger.Warning($"[EMUI] 단축키 '{k}'의 조합 '{hk.Combo}'를 해석할 수 없습니다.");
                    continue;
                }
                _bound.Add(new Bound { Hotkey = hk, Key = key, Combo = combo });
            }
            TableChanged?.Invoke();
        }

        public static bool TryKey(string text, out KeyCode key, out KeyCombo combo) {
            key = KeyCode.None;
            return KeyCombo.TryParse(text, out combo) && Enum.TryParse(combo.Key, true, out key) && key != KeyCode.None;
        }
    }
}
