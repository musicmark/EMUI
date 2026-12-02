// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Format.Config;

namespace EMUI.Host.Logic {
    /// <summary>
    /// auto_persist: Persist = true 슬롯을 UserData/EMUI/&lt;ModId&gt;/settings.json과 주고받습니다 (Unity 비의존).
    /// 키는 .emui ID, 값은 위젯 종류별로 bool / 숫자 / 문자열 / 옵션 인덱스(정수) / 색("#RRGGBBAA")입니다.
    /// </summary>
    public static class PersistLogic {
        public enum SlotKind { None, Bool, Number, String, Index, Color }

        public static SlotKind KindOf(EmuiNode n) {
            switch (n.Type) {
                case "toggle": case "card": return SlotKind.Bool;
                case "slider": return SlotKind.Number;
                case "input_field": return n.ValueType == EMUI.Format.ValueType.Number ? SlotKind.Number : SlotKind.String;
                case "dropdown": case "segmented": case "multi_dropdown": return SlotKind.Index;
                case "color_picker": return SlotKind.Color;
                default: return SlotKind.None;
            }
        }

        private static IEnumerable<EmuiNode> PersistNodes(IEmuiGeneratedWindow w, EmuiDocument doc) {
            var slots = new HashSet<int>(w.PersistSlots);
            return doc.Nodes.Where(n => slots.Contains(n.IdSlot) && KindOf(n) != SlotKind.None);
        }

        public static string Save(IEmuiGeneratedWindow w, EmuiDocument doc) {
            var parts = new List<string>();
            foreach (var n in PersistNodes(w, doc)) {
                string v;
                switch (KindOf(n)) {
                    case SlotKind.Bool: v = w.GetBool(n.IdSlot) ? "true" : "false"; break;
                    case SlotKind.Number: {
                        double d = w.GetNumber(n.IdSlot);
                        v = double.IsNaN(d) || double.IsInfinity(d) ? "0" : d.ToString("R", CultureInfo.InvariantCulture);
                        break;
                    }
                    case SlotKind.String: v = Q(w.GetString(n.IdSlot) ?? ""); break;
                    case SlotKind.Index: v = w.GetIndex(n.IdSlot).ToString(CultureInfo.InvariantCulture); break;
                    case SlotKind.Color: v = Q("#" + w.GetColor(n.IdSlot).ToString("X8", CultureInfo.InvariantCulture)); break;
                    default: continue;
                }
                parts.Add("  " + Q(n.Id) + ": " + v);
            }
            return "{\n" + string.Join(",\n", parts) + (parts.Count > 0 ? "\n" : "") + "}\n";
        }

        /// <summary>
        /// 저장값을 적용합니다. 형식이 맞지 않거나 검증(EmuiValidate)에 거부된 값은 건너뜁니다.
        /// 모드 코드 예외는 호출자에게 전달합니다(Host가 격리). 적용한 항목 수를 돌려줍니다.
        /// </summary>
        public static int Load(IEmuiGeneratedWindow w, EmuiDocument doc, string? json, List<string>? rejected = null) {
            if (string.IsNullOrWhiteSpace(json) || !(MiniJson.Parse(json!) is Dictionary<string, object?> d)) return 0;
            int applied = 0;
            foreach (var n in PersistNodes(w, doc)) {
                if (!d.TryGetValue(n.Id, out var raw) || raw == null) continue;
                bool ok;
                switch (KindOf(n)) {
                    case SlotKind.Bool: ok = raw is bool b && w.SetBool(n.IdSlot, b); break;
                    case SlotKind.Number: ok = raw is double x && !double.IsNaN(x) && w.SetNumber(n.IdSlot, x); break;
                    case SlotKind.String: ok = raw is string s && w.SetString(n.IdSlot, s); break;
                    case SlotKind.Index: ok = raw is double i && i >= int.MinValue && i <= uint.MaxValue && w.SetIndex(n.IdSlot, unchecked((int)(long)i)); break;
                    case SlotKind.Color:
                        ok = raw is string c && c.Length == 9 && c[0] == '#'
                             && uint.TryParse(c.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba) && w.SetColor(n.IdSlot, rgba);
                        break;
                    default: ok = false; break;
                }
                if (ok) applied++; else rejected?.Add(n.Id);
            }
            return applied;
        }

        private static string Q(string s) {
            var sb = new StringBuilder("\"");
            foreach (var ch in s) {
                switch (ch) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
