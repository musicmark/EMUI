// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace EMUI.Host.Logic {
    /// <summary>단축키 충돌 판정 (Unity 비의존).</summary>
    public static class HotkeyLogic {
        /// <summary>"modId/id" 형식의 단축키 키.</summary>
        public static string Key(string modId, string id) => modId + "/" + id;

        /// <summary>
        /// 조합이 겹치는 항목의 키를 돌려줍니다. 빈 조합(해제)과 해석할 수 없는 조합은 충돌로 보지 않습니다.
        /// 조합 비교는 정규화된 표기(<see cref="KeyCombo.ToString"/>)로 대소문자 구분 없이 합니다.
        /// </summary>
        public static HashSet<string> FindConflicts(IEnumerable<KeyValuePair<string, string>> combos) {
            var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in combos) {
                if (!KeyCombo.TryParse(kv.Value ?? "", out var c)) continue;
                var norm = c.ToString();
                if (!groups.TryGetValue(norm, out var list)) groups[norm] = list = new List<string>();
                list.Add(kv.Key);
            }
            return new HashSet<string>(groups.Values.Where(g => g.Count > 1).SelectMany(g => g), StringComparer.Ordinal);
        }

        /// <summary>사용자 재지정이 있으면 그 값, 없으면 기본 조합. 재지정 값 ""는 "해제".</summary>
        public static string Effective(string key, string defaultCombo, IReadOnlyDictionary<string, string> overrides) =>
            overrides.TryGetValue(key, out var o) ? o : defaultCombo;
    }
}
