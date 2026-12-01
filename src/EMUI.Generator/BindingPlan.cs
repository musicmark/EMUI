// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EMUI.Format;
using EMUI.Format.Config;
using EMUI.Format.Toml;
using Microsoft.CodeAnalysis;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Generator {
    internal enum ValueKind { None, Bool, Number, String, Index, Color, Object, Action }
    internal enum IndexMode { Int, Enum, Flags, StringOption }

    /// <summary>노드(슬롯) 하나의 바인딩 계획.</summary>
    internal sealed class SlotPlan {
        public SlotPlan(EmuiNode node) { Node = node; }
        public EmuiNode Node { get; }
        public int Slot => Node.IdSlot;
        public string IdName { get; set; } = "";
        public ValueKind Kind { get; set; }
        public IndexMode IndexMode { get; set; }
        public MemberModel? Bind { get; set; }
        public MemberModel? Validate { get; set; }
        public MemberModel? OnChanged { get; set; }
        public MemberModel? Action { get; set; }
        /// <summary>값을 담는 C# 타입 (바인딩 프로퍼티 타입 또는 백킹 필드 기본 타입).</summary>
        public ClrType Type { get; set; } = new ClrType();
        public bool HasValue => Kind != ValueKind.None && Kind != ValueKind.Action;
        public bool UsesBacking => HasValue && Bind == null && Kind != ValueKind.Object;
        public string Backing => "__emui_v" + Slot;
    }

    internal sealed class BindingPlan {
        public List<SlotPlan> Slots { get; } = new List<SlotPlan>();
        public List<int> PersistSlots { get; } = new List<int>();
        public SlotPlan? this[string id] => Slots.FirstOrDefault(s => s.Node.Id == id);

        public static BindingPlan? Build(WindowModel w, EmuiDocument doc, EmuiFileModel file, ResolvedConfig? config,
                                         Action<string, Location?, string> report, Func<EmuiFileModel, int, int, Location> emuiLoc) {
            var plan = new BindingPlan();
            bool failed = false;
            void Err(string code, Location? loc, string msg) {
                report(code, loc, msg);
                if (C.DefaultSeverity(code) == EmuiSeverity.Error) failed = true;
            }

            var templateNodes = new HashSet<EmuiNode>();
            foreach (var t in doc.Templates) Collect(t, templateNodes);

            // Ids (EMUI021)
            var names = new Dictionary<string, EmuiNode>(StringComparer.Ordinal);
            foreach (var n in doc.Nodes) {
                var sp = new SlotPlan(n) { IdName = Names.Pascal(n.Id) };
                if (names.TryGetValue(sp.IdName, out var other))
                    Err(C.IdsCollision, emuiLoc(file, n.Line, 1), $"ID '{n.Id}'와 '{other.Id}'가 모두 Ids.{sp.IdName}로 변환됩니다.");
                else names[sp.IdName] = n;
                if (!templateNodes.Contains(n)) sp.Kind = KindOf(n);
                if (sp.HasValue) sp.Type = DefaultType(sp.Kind);
                plan.Slots.Add(sp);
            }

            // 멤버 배치
            foreach (var m in w.Members) {
                var loc = m.Location?.ToLocation();
                var slot = plan[m.Id];
                if (slot == null) { Err(C.UnknownBindingId, loc, $"'{m.Id}'는 {System.IO.Path.GetFileName(file.Path)}에 없는 ID입니다."); continue; }
                if (m.IsStatic) { Err(C.IncompatibleSignature, loc, $"'{m.Name}': EMUI 바인딩 멤버는 static일 수 없습니다."); continue; }
                switch (m.Role) {
                    case MemberRole.Bind:
                        if (slot.Bind != null) { Err(C.IncompatibleSignature, loc, $"'{m.Id}'에 [EmuiBind]가 중복되었습니다 ('{slot.Bind.Name}', '{m.Name}')."); continue; }
                        if (m.Type == null) { Err(C.IncompatibleSignature, loc, $"[EmuiBind]는 프로퍼티에만 쓸 수 있습니다 ('{m.Name}')."); continue; }
                        var err = CheckBind(slot, m);
                        if (err != null) { Err(C.IncompatibleSignature, loc, err); continue; }
                        slot.Bind = m;
                        slot.Type = m.Type;
                        if (slot.Kind == ValueKind.Object) { /* virtual_list */ }
                        if (m.Persist) {
                            plan.PersistSlots.Add(slot.Slot);
                            if (config != null && !config.IsEnabled("auto_persist"))
                                Err(C.PersistWithoutFeature, loc, $"'{m.Name}'에 Persist = true가 있지만 auto_persist 피처가 비활성입니다.");
                        }
                        break;
                    case MemberRole.Action:
                        if (slot.Kind != ValueKind.Action) { Err(C.IncompatibleSignature, loc, $"[EmuiAction]은 button에만 쓸 수 있습니다 ('{m.Id}'는 {slot.Node.Type})."); continue; }
                        if (slot.Action != null) { Err(C.IncompatibleSignature, loc, $"'{m.Id}'에 [EmuiAction]이 중복되었습니다."); continue; }
                        if (m.ReturnType == null || m.ReturnType.FullName != "void" || m.Parameters.Count != 0) { Err(C.IncompatibleSignature, loc, $"[EmuiAction] '{m.Name}'의 시그니처는 void {m.Name}()이어야 합니다."); continue; }
                        slot.Action = m;
                        break;
                    case MemberRole.Validate:
                    case MemberRole.OnChanged:
                        if (!slot.HasValue || slot.Kind == ValueKind.Object) { Err(C.IncompatibleSignature, loc, $"'{m.Id}' ({slot.Node.Type})는 값을 갖지 않아 [{(m.Role == MemberRole.Validate ? "EmuiValidate" : "EmuiOnChanged")}]를 쓸 수 없습니다."); continue; }
                        if (m.Role == MemberRole.Validate) {
                            if (slot.Validate != null) { Err(C.IncompatibleSignature, loc, $"'{m.Id}'에 [EmuiValidate]가 중복되었습니다."); continue; }
                            slot.Validate = m;
                        } else {
                            if (slot.OnChanged != null) { Err(C.IncompatibleSignature, loc, $"'{m.Id}'에 [EmuiOnChanged]가 중복되었습니다."); continue; }
                            slot.OnChanged = m;
                        }
                        break;
                }
            }

            // 검증기/알림 시그니처는 최종 값 타입이 정해진 뒤 검사
            foreach (var s in plan.Slots) {
                var t = s.Type.FullName;
                if (s.Validate is MemberModel v) {
                    bool ok = v.ReturnType?.Kind == ClrKind.Bool && v.Parameters.Count == 2 && v.Parameters.All(p => p.FullName == t);
                    if (!ok) Err(C.IncompatibleSignature, v.Location?.ToLocation(), $"[EmuiValidate] '{v.Name}'의 시그니처는 bool {v.Name}({s.Type.Display} prev, {s.Type.Display} next)이어야 합니다.");
                }
                if (s.OnChanged is MemberModel o) {
                    bool ok = o.ReturnType?.FullName == "void" && (o.Parameters.Count == 0 || (o.Parameters.Count == 1 && o.Parameters[0].FullName == t));
                    if (!ok) Err(C.IncompatibleSignature, o.Location?.ToLocation(), $"[EmuiOnChanged] '{o.Name}'의 시그니처는 void {o.Name}({s.Type.Display} value) 또는 void {o.Name}()이어야 합니다.");
                }
                // EMUI012: 대화형 위젯이 바인딩되지 않음
                bool interactive = s.Kind == ValueKind.Action || (s.HasValue && s.Node.Type != "label" && s.Node.Type != "card");
                if (interactive && s.Bind == null && s.Action == null && !templateNodes.Contains(s.Node))
                    report(C.UnboundWidget, emuiLoc(file, s.Node.Line, 1), $"'{s.Node.Id}' ({s.Node.Type})가 C#에 바인딩되지 않았습니다 (값은 생성된 필드에 보관됩니다).");
                // EMUI020: 초기화식과 .emui default 비교
                if (s.Bind != null) CheckDefault(s, report);
            }
            return failed ? null : plan;
        }

        private static void Collect(EmuiNode n, HashSet<EmuiNode> set) {
            set.Add(n);
            foreach (var c in n.Children) Collect(c, set);
        }

        private static ValueKind KindOf(EmuiNode n) {
            if (n.Kind != NodeKind.Widget) return ValueKind.None;
            switch (n.Type) {
                case "toggle": return ValueKind.Bool;
                case "card": return n.GetBool("toggleable") ? ValueKind.Bool : ValueKind.None;
                case "slider": return ValueKind.Number;
                case "input_field": return n.ValueType == Format.ValueType.Number ? ValueKind.Number : ValueKind.String;
                case "dropdown":
                case "segmented":
                case "multi_dropdown": return ValueKind.Index;
                case "color_picker": return ValueKind.Color;
                case "label": return ValueKind.String;
                case "virtual_list": return ValueKind.Object;
                case "button": return ValueKind.Action;
                default: return ValueKind.None;
            }
        }

        private static ClrType DefaultType(ValueKind k) {
            switch (k) {
                case ValueKind.Bool: return new ClrType { Kind = ClrKind.Bool, FullName = "bool", Display = "bool" };
                case ValueKind.Number: return new ClrType { Kind = ClrKind.Double, FullName = "double", Display = "double" };
                case ValueKind.String: return new ClrType { Kind = ClrKind.String, FullName = "string", Display = "string" };
                case ValueKind.Index: return new ClrType { Kind = ClrKind.Int, FullName = "int", Display = "int" };
                case ValueKind.Color: return new ClrType { Kind = ClrKind.UInt, FullName = "uint", Display = "uint" };
                default: return new ClrType { Kind = ClrKind.Other, FullName = "object", Display = "object" };
            }
        }

        /// <returns>오류 메시지 또는 null.</returns>
        private static string? CheckBind(SlotPlan s, MemberModel m) {
            var t = m.Type!;
            var n = s.Node;
            if (!m.CanRead || !m.CanWrite) return $"[EmuiBind] 프로퍼티 '{m.Name}'에는 get과 set이 모두 필요합니다.";
            string Bad(string allowed) => $"'{n.Id}' ({n.Type})는 {allowed}에 바인딩할 수 있습니다 ('{m.Name}'은(는) {t.Display}).";
            switch (s.Kind) {
                case ValueKind.None:
                    return n.Type == "card" ? $"card '{n.Id}'는 toggleable = true일 때만 바인딩할 수 있습니다."
                         : n.Kind == NodeKind.Layout ? $"레이아웃 '{n.Id}'는 바인딩할 수 없습니다."
                         : $"'{n.Id}' ({n.Type})는 바인딩할 수 없습니다.";
                case ValueKind.Action:
                    return $"button '{n.Id}'에는 [EmuiBind] 대신 [EmuiAction]을 쓰세요.";
                case ValueKind.Bool:
                    return t.Kind == ClrKind.Bool ? null : Bad("bool");
                case ValueKind.Number:
                    if (n.Type == "input_field" && t.Kind == ClrKind.String) return $"input_field '{n.Id}'는 숫자형입니다 (math_eval = true 또는 숫자 default). string에 바인딩하려면 둘 다 제거하세요.";
                    return t.Kind == ClrKind.Float || t.Kind == ClrKind.Double || t.Kind == ClrKind.Int ? null : Bad("float / double / int");
                case ValueKind.String:
                    if (n.Type == "input_field" && (t.Kind == ClrKind.Float || t.Kind == ClrKind.Double || t.Kind == ClrKind.Int))
                        return $"input_field '{n.Id}'를 숫자에 바인딩하려면 math_eval = true 또는 숫자 default를 지정하세요.";
                    return t.Kind == ClrKind.String ? null : Bad("string");
                case ValueKind.Color:
                    return t.Kind == ClrKind.UInt || t.Kind == ClrKind.UnityColor ? null : Bad("uint (RGBA) / UnityEngine.Color");
                case ValueKind.Object:
                    return t.Kind == ClrKind.ListSource ? null : Bad("IEmuiListSource<T>");
                case ValueKind.Index: {
                    int count = n.Options.Count;
                    if (n.Type == "multi_dropdown") {
                        if (t.Kind == ClrKind.Int) { s.IndexMode = IndexMode.Int; return null; }
                        if (t.Kind != ClrKind.FlagsEnum) return Bad("[Flags] enum / int");
                        if (t.EnumMembers.Count != count) return $"'{m.Name}' ({t.Display})의 0이 아닌 멤버 {t.EnumMembers.Count}개와 '{n.Id}' 옵션 {count}개가 다릅니다.";
                        s.IndexMode = IndexMode.Flags;
                        return null;
                    }
                    if (t.Kind == ClrKind.Int) { s.IndexMode = IndexMode.Int; return null; }
                    if (t.Kind == ClrKind.Enum) {
                        if (t.EnumMembers.Count != count) return $"'{m.Name}' ({t.Display})의 멤버 {t.EnumMembers.Count}개와 '{n.Id}' 옵션 {count}개가 다릅니다.";
                        s.IndexMode = IndexMode.Enum;
                        return null;
                    }
                    if (t.Kind == ClrKind.String && n.Type == "dropdown") { s.IndexMode = IndexMode.StringOption; return null; }
                    return Bad(n.Type == "dropdown" ? "int / enum / string" : "int / enum");
                }
            }
            return null;
        }

        private static void CheckDefault(SlotPlan s, Action<string, Location?, string> report) {
            var m = s.Bind!;
            var def = s.Node.Get("default");
            if (def == null) return;
            string? mismatch = null;
            switch (s.Kind) {
                case ValueKind.Bool:
                    if (m.Initializer is bool b && def.Kind == TomlKind.Boolean && b != def.Boolean) mismatch = $"{(b ? "true" : "false")} ≠ {def}";
                    break;
                case ValueKind.Number:
                    if (m.Initializer is double d && def.IsNumber && Math.Abs(d - def.AsDouble) > 1e-9)
                        mismatch = $"{d.ToString(CultureInfo.InvariantCulture)} ≠ {def}";
                    break;
                case ValueKind.String:
                    if (m.Initializer is string str && def.Kind == TomlKind.String && str != def.String) mismatch = $"\"{str}\" ≠ {def}";
                    break;
                case ValueKind.Index:
                    if (def.Kind != TomlKind.Integer) break;
                    if (s.IndexMode == IndexMode.Enum && m.InitializerEnumMember != null) {
                        int idx = s.Type.EnumMembers.IndexOf(m.InitializerEnumMember);
                        if (idx >= 0 && idx != def.Integer) mismatch = $"{m.InitializerEnumMember}(인덱스 {idx}) ≠ {def.Integer}";
                    } else if (s.IndexMode == IndexMode.Int && m.Initializer is double di && (long)di != def.Integer) {
                        mismatch = $"{(long)di} ≠ {def.Integer}";
                    }
                    break;
            }
            if (mismatch != null)
                report(C.DefaultMismatch, m.Location?.ToLocation(), $"'{m.Name}' 초기화식이 .emui default와 다릅니다 ({mismatch}). ResetAllToDefaults()는 .emui 값을 사용합니다.");
        }
    }
}
