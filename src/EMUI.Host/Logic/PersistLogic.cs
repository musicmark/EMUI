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

        public static string Save(IEmuiGeneratedWindow w, EmuiDocument doc) => Serialize(w, PersistNodes(w, doc));

        /// <summary>노드들의 현재 값을 JSON 객체로 (키 = .emui ID).</summary>
        public static string Serialize(IEmuiGeneratedWindow w, IEnumerable<EmuiNode> nodes) {
            var parts = new List<string>();
            foreach (var n in nodes) {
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
            var values = Decode(PersistNodes(w, doc), json, rejected);
            if (values == null) return 0;
            int applied = 0;
            foreach (var kv in values) {
                if (ValueLogic.Write(w, kv.Key, kv.Value)) applied++; else rejected?.Add(kv.Key.Id);
            }
            return applied;
        }

        /// <summary>
        /// JSON 객체에서 노드별 값을 꺼냅니다 (bool / double / string / int 인덱스 / uint RGBA). 없는 키는 건너뛰고,
        /// 형식이 틀린 값은 <paramref name="rejected"/>에 넣습니다. 객체가 아니면 null.
        /// </summary>
        public static List<KeyValuePair<EmuiNode, object?>>? Decode(IEnumerable<EmuiNode> nodes, string? json, List<string>? rejected = null) {
            if (string.IsNullOrWhiteSpace(json) || !(MiniJson.Parse(json!) is Dictionary<string, object?> d)) return null;
            var list = new List<KeyValuePair<EmuiNode, object?>>();
            foreach (var n in nodes) {
                if (!d.TryGetValue(n.Id, out var raw) || raw == null) continue;
                object? v = null;
                switch (KindOf(n)) {
                    case SlotKind.Bool: if (raw is bool b) v = b; break;
                    case SlotKind.Number: if (raw is double x && !double.IsNaN(x)) v = x; break;
                    case SlotKind.String: if (raw is string s) v = s; break;
                    case SlotKind.Index: if (raw is double i && i >= int.MinValue && i <= uint.MaxValue) v = unchecked((int)(long)i); break;
                    case SlotKind.Color:
                        if (raw is string c && c.Length == 9 && c[0] == '#' && uint.TryParse(c.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba)) v = rgba;
                        break;
                }
                if (v != null) list.Add(new KeyValuePair<EmuiNode, object?>(n, v)); else rejected?.Add(n.Id);
            }
            return list;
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
