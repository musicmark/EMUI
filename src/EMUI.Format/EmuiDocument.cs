// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using EMUI.Format.Toml;

namespace EMUI.Format {
    /// <summary>레이아웃 또는 위젯 노드.</summary>
    public sealed class EmuiNode {
        internal EmuiNode(NodeKind kind, string id, int line, int sourceIndex) {
            Kind = kind; Id = id; Line = line; SourceIndex = sourceIndex;
        }

        public NodeKind Kind { get; }
        public string Id { get; }
        public int Line { get; }
        /// <summary>노드들 사이의 파일 등장 순서 (0부터). 형제 순서 기본값이자 IdSlot.</summary>
        public int SourceIndex { get; }
        public int IdSlot => SourceIndex;
        public string Type { get; internal set; } = "";
        public TypeSpec? Spec { get; internal set; }
        public string? ParentId { get; internal set; }
        public EmuiNode? Parent { get; internal set; }
        public bool IsTemplate => ParentId == "template";
        public long Order { get; internal set; }
        public Dictionary<string, TomlEntry> Props { get; } = new Dictionary<string, TomlEntry>(StringComparer.Ordinal);
        public List<EmuiNode> Children { get; } = new List<EmuiNode>();

        public Expr? EnableIf { get; internal set; }
        public Expr? VisibleIf { get; internal set; }

        /// <summary>조건식에서의 값 타입 (참조 불가면 None).</summary>
        public ValueType ValueType { get; internal set; }
        public bool IsIntegerValue { get; internal set; }

        public TomlValue? Get(string prop) => Props.TryGetValue(prop, out var e) ? e.Value : null;
        public string? GetString(string prop) { var v = Get(prop); return v != null && v.Kind == TomlKind.String ? v.String : null; }
        public bool GetBool(string prop, bool fallback = false) { var v = Get(prop); return v != null && v.Kind == TomlKind.Boolean ? v.Boolean : fallback; }
        public double? GetNumber(string prop) { var v = Get(prop); return v != null && v.IsNumber ? v.AsDouble : (double?)null; }

        /// <summary>dropdown/segmented/multi_dropdown 옵션 원본 문자열.</summary>
        public IReadOnlyList<string> Options {
            get {
                var list = new List<string>();
                var v = Get("options");
                if (v != null && v.Kind == TomlKind.Array) foreach (var i in v.Items) if (i.Kind == TomlKind.String) list.Add(i.String);
                return list;
            }
        }

        public override string ToString() => $"{Kind.ToString().ToLowerInvariant()}.{Id} ({Type})";
    }

    /// <summary>파싱·검증된 .emui 문서.</summary>
    public sealed class EmuiDocument {
        public const int SupportedFormat = 1;

        internal EmuiDocument(string? path) { Path = path; }

        public string? Path { get; }
        public long Format { get; internal set; }
        public string DocId { get; internal set; } = "";
        public string DefaultLang { get; internal set; } = "en";
        public string? I18nDir { get; internal set; }
        public Dictionary<string, TomlEntry> Window { get; } = new Dictionary<string, TomlEntry>(StringComparer.Ordinal);

        /// <summary>모든 노드(소스 순서).</summary>
        public List<EmuiNode> Nodes { get; } = new List<EmuiNode>();
        /// <summary>root 직계 자식 (형제 순서 적용).</summary>
        public List<EmuiNode> Roots { get; } = new List<EmuiNode>();
        public List<EmuiNode> Templates { get; } = new List<EmuiNode>();

        /// <summary>언어 태그 → (키 → 값). 언어는 소스 순서.</summary>
        public Dictionary<string, Dictionary<string, string>> I18n { get; } = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        public List<string> Languages { get; } = new List<string>();
        /// <summary>문서가 참조한 i18n 키 (등장 순서, 중복 없음).</summary>
        public List<string> UsedKeys { get; } = new List<string>();

        /// <summary>문서가 사용하는 피처 (`features.controls` / `features.systems` 키).</summary>
        public SortedSet<string> UsedControls { get; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> UsedSystems { get; } = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>피처가 처음 사용된 위치 (EMUI003 보고용).</summary>
        public Dictionary<string, (int line, int column)> FeatureSites { get; } = new Dictionary<string, (int, int)>(StringComparer.Ordinal);

        internal void UseFeature(bool control, string feature, int line, int column) {
            (control ? UsedControls : UsedSystems).Add(feature);
            if (!FeatureSites.ContainsKey(feature)) FeatureSites[feature] = (line, column);
        }

        public EmuiNode? Find(string id) {
            foreach (var n in Nodes) if (n.Id == id) return n;
            return null;
        }

        /// <summary>형제 순서를 적용한 전위 순회 (템플릿 제외).</summary>
        public IEnumerable<EmuiNode> PreOrder() {
            var stack = new Stack<EmuiNode>();
            for (int i = Roots.Count - 1; i >= 0; i--) stack.Push(Roots[i]);
            while (stack.Count > 0) {
                var n = stack.Pop();
                yield return n;
                for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
            }
        }

        /// <summary>.emui 텍스트를 파싱·검증합니다. 진단은 <paramref name="diagnostics"/>에 쌓입니다.</summary>
#if !EMUI_OPT_BINARY_LAYOUT // source-embedded + binary_layout: 해석기(EmuiLoader·TomlParser)를 DLL에서 뺍니다 (.emuib만 읽음).
        public static EmuiDocument Load(string text, string? path, DiagnosticBag diagnostics) =>
            new EmuiLoader(path, diagnostics).Load(text);
#endif
    }
}
