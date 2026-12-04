// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EMUI.Bridge;
using EMUI.Format;

namespace EMUI.Host.Logic {
    /// <summary>위젯 값 한 개를 종류에 맞게 읽고 씁니다 (undo_redo·profiles 공용, Unity 비의존).</summary>
    public static class ValueLogic {
        /// <summary>값을 가진 노드(템플릿 셀 제외).</summary>
        public static IEnumerable<EmuiNode> ValueNodes(EmuiDocument doc) =>
            doc.Nodes.Where(n => PersistLogic.KindOf(n) != PersistLogic.SlotKind.None && !InTemplate(n) && (n.Type != "card" || n.GetBool("toggleable")));

        public static bool InTemplate(EmuiNode n) {
            for (var p = n; p != null; p = p.Parent) if (p.IsTemplate) return true;
            return false;
        }

        /// <summary>현재 값 (bool / double / string / int(인덱스) / uint(RGBA)). 값이 없는 노드는 null.</summary>
        public static object? Read(IEmuiGeneratedWindow w, EmuiNode n) {
            switch (PersistLogic.KindOf(n)) {
                case PersistLogic.SlotKind.Bool: return w.GetBool(n.IdSlot);
                case PersistLogic.SlotKind.Number: return w.GetNumber(n.IdSlot);
                case PersistLogic.SlotKind.String: return w.GetString(n.IdSlot) ?? "";
                case PersistLogic.SlotKind.Index: return w.GetIndex(n.IdSlot);
                case PersistLogic.SlotKind.Color: return w.GetColor(n.IdSlot);
                default: return null;
            }
        }

        /// <returns>모드가 값을 받아들였으면 true (검증 거부·형식 불일치면 false).</returns>
        public static bool Write(IEmuiGeneratedWindow w, EmuiNode n, object? value) {
            switch (PersistLogic.KindOf(n)) {
                case PersistLogic.SlotKind.Bool: return value is bool b && w.SetBool(n.IdSlot, b);
                case PersistLogic.SlotKind.Number: return value is double d && w.SetNumber(n.IdSlot, d);
                case PersistLogic.SlotKind.String: return value is string s && w.SetString(n.IdSlot, s);
                case PersistLogic.SlotKind.Index: return value is int i && w.SetIndex(n.IdSlot, i);
                case PersistLogic.SlotKind.Color: return value is uint c && w.SetColor(n.IdSlot, c);
                default: return false;
            }
        }

        public static bool Same(object? a, object? b) =>
            a is double x && b is double y ? x.Equals(y) : Equals(a, b);
    }

    /// <summary>값 변경 한 건 (같은 동작으로 바뀐 여러 값은 한 묶음으로 기록).</summary>
    public sealed class ValueChange {
        public ValueChange(EmuiNode node, object? oldValue, object? newValue) { Node = node; Old = oldValue; New = newValue; }
        public EmuiNode Node { get; }
        public object? Old { get; }
        public object? New { get; }
    }

    /// <summary>
    /// undo_redo: 창별 변경 기록 (Ctrl+Z / Ctrl+Y). 사용자가 확정해 받아들여진 변경만 기록하며, 새 변경이 들어오면 다시 실행 기록을 비웁니다.
    /// 되돌릴 때 모드 검증이 거부한 값은 건너뜁니다.
    /// </summary>
    public sealed class UndoHistory {
        public const int DefaultCapacity = 100;
        private readonly List<IReadOnlyList<ValueChange>> _undo = new List<IReadOnlyList<ValueChange>>();
        private readonly List<IReadOnlyList<ValueChange>> _redo = new List<IReadOnlyList<ValueChange>>();
        private readonly int _capacity;

        public UndoHistory(int capacity = DefaultCapacity) { _capacity = Math.Max(1, capacity); }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        public void Record(IReadOnlyList<ValueChange> group) {
            if (group.Count == 0) return;
            _undo.Add(group);
            if (_undo.Count > _capacity) _undo.RemoveAt(0);
            _redo.Clear();
        }

        public void Clear() { _undo.Clear(); _redo.Clear(); }

        /// <summary>마지막 묶음을 되돌립니다. <paramref name="apply"/>는 (노드, 값)을 모드에 쓰고 받아들였는지 돌려줍니다.</summary>
        public bool Undo(Func<EmuiNode, object?, bool> apply) => Move(_undo, _redo, apply, undo: true);

        public bool Redo(Func<EmuiNode, object?, bool> apply) => Move(_redo, _undo, apply, undo: false);

        private static bool Move(List<IReadOnlyList<ValueChange>> from, List<IReadOnlyList<ValueChange>> to, Func<EmuiNode, object?, bool> apply, bool undo) {
            if (from.Count == 0) return false;
            var group = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            bool any = false;
            // 되돌리기는 기록의 역순으로 적용합니다 (같은 값이 여러 번 바뀐 묶음 대비).
            if (undo) for (int i = group.Count - 1; i >= 0; i--) any |= apply(group[i].Node, group[i].Old);
            else for (int i = 0; i < group.Count; i++) any |= apply(group[i].Node, group[i].New);
            to.Add(group);
            return any;
        }
    }

    /// <summary>
    /// profiles: 모드 창 값 전체를 이름 붙은 프로필로 저장·불러오기·내보내기(JSON 텍스트).
    /// 파일: UserData/EMUI/&lt;ModId&gt;/profiles/&lt;이름&gt;.json, 형식은 auto_persist와 같음 (키 = .emui ID).
    /// </summary>
    public static class ProfileLogic {
        public const int MaxNameLength = 40;

        /// <summary>파일 이름으로 쓸 수 없는 문자를 빼고 길이를 줄입니다. 비면 null.</summary>
        public static string? CleanName(string? name) {
            if (name == null) return null;
            var bad = new HashSet<char>(Path.GetInvalidFileNameChars()) { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };
            var chars = name.Trim().Where(c => !bad.Contains(c) && !char.IsControl(c)).ToArray();
            var s = new string(chars).Trim().TrimEnd('.');
            if (s.Length > MaxNameLength) s = s.Substring(0, MaxNameLength).TrimEnd();
            return s.Length == 0 ? null : s;
        }

        public static List<string> List(string dir) {
            if (!Directory.Exists(dir)) return new List<string>();
            return Directory.GetFiles(dir, "*.json").Select(Path.GetFileNameWithoutExtension).Where(n => n != null)
                .Select(n => n!).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string PathOf(string dir, string name) => Path.Combine(dir, name + ".json");

        /// <summary>"프로필 1", "프로필 2"... 중 비어 있는 첫 이름.</summary>
        public static string NextName(IEnumerable<string> existing, string prefix = "프로필") {
            var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            for (int i = 1; ; i++) {
                var n = prefix + " " + i.ToString(CultureInfo.InvariantCulture);
                if (!set.Contains(n)) return n;
            }
        }

        /// <summary>창의 모든 값(템플릿 셀 제외)을 JSON으로.</summary>
        public static string Export(IEmuiGeneratedWindow w, EmuiDocument doc) => PersistLogic.Serialize(w, ValueLogic.ValueNodes(doc));

        /// <summary>
        /// JSON을 창에 적용하고 바뀐 값 목록(undo 묶음)을 돌려줍니다. 형식이 틀리거나 거부된 항목은 <paramref name="rejected"/>에.
        /// JSON이 객체가 아니면 null.
        /// </summary>
        public static List<ValueChange>? Import(IEmuiGeneratedWindow w, EmuiDocument doc, string? json, List<string>? rejected = null) {
            var values = PersistLogic.Decode(ValueLogic.ValueNodes(doc), json, rejected);
            if (values == null) return null;
            var changes = new List<ValueChange>();
            foreach (var kv in values) {
                var before = ValueLogic.Read(w, kv.Key);
                if (ValueLogic.Same(before, kv.Value)) continue;
                if (ValueLogic.Write(w, kv.Key, kv.Value)) changes.Add(new ValueChange(kv.Key, before, ValueLogic.Read(w, kv.Key)));
                else rejected?.Add(kv.Key.Id);
            }
            return changes;
        }
    }
}
