// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace EMUI.Bridge {
    /// <summary>
    /// 중앙 단축키 테이블 (계약 1.1, hotkey_manager). 모드는 단축키를 직접 검사하지 않고 여기에 등록하며,
    /// Host가 충돌 감지·재지정(UserData/EMUI/host.json 저장)·입력칸 포커스 중 차단을 맡습니다.
    /// Host가 없으면 등록만 보관되고 콜백은 호출되지 않습니다.
    /// </summary>
    public static class EmuiHotkeys {
        private static readonly object Gate = new object();
        private static readonly List<EmuiHotkey> List = new List<EmuiHotkey>();

        /// <summary>등록·해제·재지정이 일어나면 발생합니다 (Host가 충돌을 다시 계산).</summary>
        public static event Action? Changed;

        /// <summary>EMUI 입력칸에 포커스가 있는지. Host가 매 프레임 갱신합니다. 모드가 자체 키 검사를 할 때 참고합니다.</summary>
        public static bool IsTextInputFocused { get; private set; }

        public static IReadOnlyList<EmuiHotkey> All {
            get { lock (Gate) return List.ToArray(); }
        }

        /// <summary>
        /// 단축키를 등록합니다. 같은 (modId, id)가 있으면 교체합니다.
        /// <paramref name="defaultCombo"/>는 "Ctrl+Shift+K" 형식이며 키 이름은 UnityEngine.KeyCode 이름입니다.
        /// </summary>
        public static EmuiHotkey Register(string modId, string id, string displayName, string defaultCombo, Action onPressed) {
            if (string.IsNullOrEmpty(modId)) throw new ArgumentException("modId is required", nameof(modId));
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("id is required", nameof(id));
            if (onPressed == null) throw new ArgumentNullException(nameof(onPressed));
            var hk = new EmuiHotkey(modId, id, string.IsNullOrEmpty(displayName) ? id : displayName, defaultCombo ?? "", onPressed);
            lock (Gate) {
                int i = IndexOf(modId, id);
                if (i >= 0) List[i] = hk; else List.Add(hk);
            }
            Changed?.Invoke();
            return hk;
        }

        public static bool Unregister(string modId, string id) {
            lock (Gate) {
                int i = IndexOf(modId, id);
                if (i < 0) return false;
                List.RemoveAt(i);
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>모드의 단축키를 모두 해제합니다 (모드 비활성화 시).</summary>
        public static int UnregisterAll(string modId) {
            int n;
            lock (Gate) n = List.RemoveAll(h => string.Equals(h.ModId, modId, StringComparison.Ordinal));
            if (n > 0) Changed?.Invoke();
            return n;
        }

        /// <summary>Host 전용: 입력칸 포커스 상태 갱신.</summary>
        public static void HostSetTextInputFocused(bool focused) => IsTextInputFocused = focused;

        /// <summary>Host 전용: 재지정 등으로 테이블이 바뀌었음을 알림.</summary>
        public static void HostNotifyChanged() => Changed?.Invoke();

        private static int IndexOf(string modId, string id) {
            for (int i = 0; i < List.Count; i++)
                if (string.Equals(List[i].ModId, modId, StringComparison.Ordinal) && string.Equals(List[i].Id, id, StringComparison.Ordinal)) return i;
            return -1;
        }
    }

    /// <summary>등록된 단축키 하나.</summary>
    public sealed class EmuiHotkey {
        internal EmuiHotkey(string modId, string id, string displayName, string defaultCombo, Action onPressed) {
            ModId = modId; Id = id; DisplayName = displayName; DefaultCombo = defaultCombo; Combo = defaultCombo; OnPressed = onPressed;
        }

        public string ModId { get; }
        public string Id { get; }
        public string DisplayName { get; }
        public string DefaultCombo { get; }
        /// <summary>현재 조합 (사용자가 재지정했으면 그 값). Host가 설정합니다. 빈 문자열이면 해제 상태.</summary>
        public string Combo { get; set; }
        /// <summary>다른 단축키와 조합이 겹치는지. 겹치면 Host는 어느 쪽도 실행하지 않습니다.</summary>
        public bool HasConflict { get; set; }
        public Action OnPressed { get; }
    }
}
