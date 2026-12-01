// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Host {
    /// <summary>
    /// 7th Beat Games 모딩 규정: 로그 파일(Player.log 등)에 modded 상태를 표기해야 합니다.
    /// 프로세스당 1회만 출력하며, 단독 실행되는 Source-Embedded 모드와 중복되지 않도록 AppDomain 데이터로 표시합니다.
    /// </summary>
    internal static class ModdedLogFlag {
        private const string Key = "EMUI.ModdedLogged";

        public static void Emit(string component, string version) {
            var domain = AppDomain.CurrentDomain;
            lock (typeof(AppDomain)) {
                if (domain.GetData(Key) is bool done && done) return;
                domain.SetData(Key, true);
            }
            UnityEngine.Debug.Log($"[EMUI] This game is modded. {component} {version} loaded.");
        }
    }
}
