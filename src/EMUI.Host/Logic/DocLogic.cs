// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using EMUI.Format;

namespace EMUI.Host.Logic {
    /// <summary>표시 텍스트 해석 (spec/EMUI_FORMAT.md §4.2).</summary>
    public static class TextResolver {
        /// <param name="language">"auto"면 문서의 default_lang.</param>
        public static string Resolve(EmuiDocument doc, string? raw, string language) {
            if (string.IsNullOrEmpty(raw)) return "";
            var s = raw!;
            if (s.StartsWith("@@", StringComparison.Ordinal)) return s.Substring(1);
            if (!s.StartsWith("@", StringComparison.Ordinal) || s.StartsWith("@color.", StringComparison.Ordinal)) return s;
            var key = s.Substring(1);
            var lang = language == "auto" || string.IsNullOrEmpty(language) ? doc.DefaultLang : language;
            if (doc.I18n.TryGetValue(lang, out var t) && t.TryGetValue(key, out var v)) return v;
            if (doc.I18n.TryGetValue(doc.DefaultLang, out var d) && d.TryGetValue(key, out var dv)) return dv;
            return s;
        }
    }

    /// <summary>핫리로드 호환성 (ARCHITECTURE.md §4.1): ID 집합과 위젯 타입이 같아야 정적 바인딩을 그대로 쓸 수 있습니다.</summary>
    public static class HotReloadCompat {
        /// <returns>호환되면 null, 아니면 이유.</returns>
        public static string? Check(EmuiDocument current, EmuiDocument next) {
            var a = current.Nodes.ToDictionary(n => n.Id, n => n.Kind + ":" + n.Type);
            var b = next.Nodes.ToDictionary(n => n.Id, n => n.Kind + ":" + n.Type);
            var added = b.Keys.Except(a.Keys).ToList();
            var removed = a.Keys.Except(b.Keys).ToList();
            var retyped = a.Keys.Intersect(b.Keys).Where(k => a[k] != b[k]).ToList();
            if (added.Count == 0 && removed.Count == 0 && retyped.Count == 0) {
                // 슬롯(IdSlot)은 노드 등장 순서이므로 순서가 바뀌어도 생성된 Ids와 어긋납니다.
                var orderA = current.Nodes.Select(n => n.Id).ToList();
                var orderB = next.Nodes.Select(n => n.Id).ToList();
                return orderA.SequenceEqual(orderB) ? null : "섹션 정의 순서가 바뀌어 Ids 슬롯이 달라집니다 (형제 순서는 order 속성으로 바꾸세요)";
            }
            var parts = new List<string>();
            if (added.Count > 0) parts.Add("추가: " + string.Join(", ", added));
            if (removed.Count > 0) parts.Add("삭제: " + string.Join(", ", removed));
            if (retyped.Count > 0) parts.Add("타입 변경: " + string.Join(", ", retyped));
            return string.Join(" / ", parts);
        }
    }
}
