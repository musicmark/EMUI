// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Reflection;
using UnityEngine;

namespace EMUI.O5Kit.Input {
    /// <summary>
    /// UnityEngine.Input의 내부 호출(GetKeyInt 등)을 직접 부르는 키 읽기. Host의 입력 차단 패치는 공개 메서드
    /// (Input.GetKey 등)에만 걸리므로, EMUI 컨트롤은 입력칸 포커스 중에도 자기 키를 읽을 수 있습니다.
    /// 내부 호출을 찾지 못하면(Unity 버전 차이) 공개 메서드로 대체합니다.
    /// </summary>
    public static class EmuiRawInput {
        private static readonly Func<KeyCode, bool>? s_key = Create("GetKeyInt");
        private static readonly Func<KeyCode, bool>? s_down = Create("GetKeyDownInt");
        private static readonly Func<KeyCode, bool>? s_up = Create("GetKeyUpInt");

        private static Func<KeyCode, bool>? Create(string name) {
            try {
                var m = typeof(UnityEngine.Input).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(KeyCode) }, null);
                return m != null ? (Func<KeyCode, bool>)Delegate.CreateDelegate(typeof(Func<KeyCode, bool>), m) : null;
            } catch {
                return null;
            }
        }

        public static bool GetKey(KeyCode key) => s_key != null ? s_key(key) : UnityEngine.Input.GetKey(key);
        public static bool GetKeyDown(KeyCode key) => s_down != null ? s_down(key) : UnityEngine.Input.GetKeyDown(key);
        public static bool GetKeyUp(KeyCode key) => s_up != null ? s_up(key) : UnityEngine.Input.GetKeyUp(key);

        /// <summary>내부 호출을 찾았는지 (진단용).</summary>
        public static bool UsesInternalCalls => s_key != null && s_down != null && s_up != null;
    }
}
