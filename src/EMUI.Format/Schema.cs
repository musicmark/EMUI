// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace EMUI.Format {
    public enum NodeKind { Layout, Widget }

    /// <summary>속성 값의 허용 형태.</summary>
    public enum PropKind {
        String,       // 일반 문자열 (@key i18n 허용)
        Text,         // 표시 텍스트 (@key 권장)
        Color,        // @color.* 토큰 또는 #RRGGBB(AA)
        Bool,
        Integer,
        Number,
        IntPair,      // [w, h]
        IntQuad,      // [l, t, r, b]
        TextArray,    // ["@a", "b"]
        Expression,   // enable_if / visible_if
        Enum,         // 정해진 문자열 집합
        Any,          // default 등 타입별 검사
        NodeRef,      // parent, template
    }

    /// <summary>조건식에서 위젯이 갖는 값 타입.</summary>
    public enum ValueType { None, Bool, Number, String }

    public sealed class PropSpec {
        public PropSpec(string name, PropKind kind, params string[] enumValues) { Name = name; Kind = kind; EnumValues = enumValues; }
        public string Name { get; }
        public PropKind Kind { get; }
        public IReadOnlyList<string> EnumValues { get; }
    }

    public sealed class TypeSpec {
        public TypeSpec(string name, NodeKind kind, string? featureFlag, bool container, params PropSpec[] props) {
            Name = name; Kind = kind; FeatureFlag = featureFlag; IsContainer = container;
            foreach (var p in props) Props[p.Name] = p;
        }
        public string Name { get; }
        public NodeKind Kind { get; }
        /// <summary>emui.conf `features.controls` 키 (레이아웃은 null = 항상 포함).</summary>
        public string? FeatureFlag { get; }
        public bool IsContainer { get; }
        public Dictionary<string, PropSpec> Props { get; } = new Dictionary<string, PropSpec>(StringComparer.Ordinal);
        /// <summary>enum 순서 (.emuib SubType).</summary>
        public int Ordinal { get; internal set; }
    }

    /// <summary>위젯·레이아웃·[window]·[meta] 스키마 (spec/EMUI_FORMAT.md §2).</summary>
    public static class Schema {
        private static PropSpec P(string n, PropKind k, params string[] e) => new PropSpec(n, k, e);

        private static readonly PropSpec[] CommonNode = {
            P("parent", PropKind.NodeRef), P("type", PropKind.String), P("order", PropKind.Integer),
        };
        private static readonly PropSpec[] CommonWidget = {
            P("tooltip", PropKind.Text), P("width", PropKind.Integer), P("height", PropKind.Integer),
            P("enable_if", PropKind.Expression), P("visible_if", PropKind.Expression),
            P("color", PropKind.Color), P("bg", PropKind.Color),
        };

        private static TypeSpec Layout(string name, params PropSpec[] props) {
            var all = new List<PropSpec>(CommonNode);
            all.AddRange(props);
            all.Add(P("width", PropKind.Integer));
            all.Add(P("height", PropKind.Integer));
            all.Add(P("visible_if", PropKind.Expression));
            all.Add(P("bg", PropKind.Color));
            return new TypeSpec(name, NodeKind.Layout, null, true, all.ToArray());
        }

        private static TypeSpec Widget(string name, bool container, params PropSpec[] props) {
            var all = new List<PropSpec>(CommonNode);
            all.AddRange(CommonWidget);
            all.AddRange(props);
            return new TypeSpec(name, NodeKind.Widget, name, container, all.ToArray());
        }

        private static readonly string[] Aligns = { "start", "center", "end", "stretch" };

        public static readonly IReadOnlyList<TypeSpec> LayoutTypes = Number(new[] {
            Layout("row", P("spacing", PropKind.Integer), P("padding", PropKind.IntQuad), P("align", PropKind.Enum, Aligns), P("expand", PropKind.Bool)),
            Layout("column", P("spacing", PropKind.Integer), P("padding", PropKind.IntQuad), P("align", PropKind.Enum, Aligns), P("expand", PropKind.Bool)),
            Layout("grid", P("columns", PropKind.Integer), P("cell_size", PropKind.IntPair), P("spacing", PropKind.Integer), P("padding", PropKind.IntQuad)),
            Layout("scroll", P("spacing", PropKind.Integer), P("padding", PropKind.IntQuad)),
        });

        public static readonly IReadOnlyList<TypeSpec> WidgetTypes = Number(new[] {
            Widget("label", false, P("text", PropKind.Text), P("style", PropKind.Enum, "h1", "h2", "body", "caption"), P("align", PropKind.Enum, "left", "center", "right")),
            Widget("button", false, P("label", PropKind.Text), P("icon", PropKind.String), P("accent", PropKind.Color)),
            Widget("toggle", false, P("label", PropKind.Text), P("default", PropKind.Any)),
            Widget("slider", false, P("label", PropKind.Text), P("min", PropKind.Number), P("max", PropKind.Number), P("step", PropKind.Number),
                P("default", PropKind.Any), P("format", PropKind.String), P("scale", PropKind.Enum, "linear", "log"), P("math_eval", PropKind.Bool)),
            Widget("input_field", false, P("label", PropKind.Text), P("placeholder", PropKind.Text), P("default", PropKind.Any),
                P("multiline", PropKind.Bool), P("monospace", PropKind.Bool), P("math_eval", PropKind.Bool)),
            Widget("dropdown", false, P("label", PropKind.Text), P("options", PropKind.TextArray), P("default", PropKind.Any)),
            Widget("multi_dropdown", false, P("label", PropKind.Text), P("options", PropKind.TextArray), P("default", PropKind.Any)),
            Widget("segmented", false, P("label", PropKind.Text), P("options", PropKind.TextArray), P("default", PropKind.Any)),
            Widget("color_picker", false, P("label", PropKind.Text), P("default", PropKind.Any), P("alpha", PropKind.Bool)),
            Widget("virtual_list", false, P("item_height", PropKind.Integer), P("template", PropKind.NodeRef)),
            Widget("separator", false, P("thickness", PropKind.Integer)),
            Widget("card", true, P("title", PropKind.Text), P("collapsible", PropKind.Bool), P("default_open", PropKind.Bool),
                P("toggleable", PropKind.Bool), P("default", PropKind.Any)),
        });

        public static readonly IReadOnlyDictionary<string, PropSpec> MetaProps = Map(
            P("format", PropKind.Integer), P("id", PropKind.String), P("i18n_dir", PropKind.String), P("default_lang", PropKind.String));

        public static readonly IReadOnlyDictionary<string, PropSpec> WindowProps = Map(
            P("title", PropKind.Text), P("size", PropKind.IntPair), P("min_size", PropKind.IntPair), P("max_size", PropKind.IntPair),
            P("resizable", PropKind.Bool), P("scroll", PropKind.Bool), P("padding", PropKind.IntQuad), P("spacing", PropKind.Integer),
            P("bg", PropKind.Color));

        /// <summary>표준 시맨틱 테마 토큰 (순서 = 토큰 ID).</summary>
        public static readonly IReadOnlyList<string> ThemeTokens = new[] {
            "window_bg", "topbar_bg", "surface", "surface_alt", "control_bg", "control_hover",
            "text", "text_muted", "text_disabled",
            "accent", "accent_hover", "border", "success", "warning", "danger",
        };

        public static TypeSpec? FindType(NodeKind kind, string name) {
            foreach (var t in kind == NodeKind.Layout ? LayoutTypes : WidgetTypes)
                if (t.Name == name) return t;
            return null;
        }

        /// <summary>대화형(값 또는 동작을 가진) 위젯인지.</summary>
        public static bool IsInteractive(string widgetType) =>
            widgetType != "label" && widgetType != "separator" && widgetType != "card";

        private static IReadOnlyList<TypeSpec> Number(TypeSpec[] types) {
            for (int i = 0; i < types.Length; i++) types[i].Ordinal = i;
            return types;
        }

        private static IReadOnlyDictionary<string, PropSpec> Map(params PropSpec[] props) {
            var d = new Dictionary<string, PropSpec>(StringComparer.Ordinal);
            foreach (var p in props) d[p.Name] = p;
            return d;
        }
    }
}
