// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EMUI.Format.Toml;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Format {
    /// <summary>.emui 로더 겸 호환성 린터 (EMUI000, 004~011, 014~018).</summary>
    internal sealed class EmuiLoader {
        private static readonly Regex IdPattern = new Regex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant);
        private static readonly Regex LangTag = new Regex("^[a-z]{2,3}(-[a-z0-9]{2,8})*$", RegexOptions.CultureInvariant);
        private static readonly Regex HexColor = new Regex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant);

        private readonly DiagnosticBag _d;
        private readonly EmuiDocument _doc;
        private readonly List<(string key, int line, int col)> _keyUses = new List<(string, int, int)>();
        private readonly Dictionary<string, int> _langLines = new Dictionary<string, int>(StringComparer.Ordinal);

        public EmuiLoader(string? path, DiagnosticBag d) { _d = d; _doc = new EmuiDocument(path); }

        public EmuiDocument Load(string text) {
            var toml = TomlParser.Parse(text, _d);
            TomlTable? meta = null, window = null;

            foreach (var t in toml.Tables) {
                var p = t.Path;
                if (p.Count == 0) {
                    foreach (var e in t.Entries) _d.Add(C.UnknownProperty, e.Line, e.Column, $"섹션 밖의 키 '{e.Key}'는 무시됩니다.");
                    continue;
                }
                if (p.Count == 1 && p[0] == "meta") { meta = t; continue; }
                if (p.Count == 1 && p[0] == "window") { window = t; continue; }
                if (p.Count == 2 && (p[0] == "layout" || p[0] == "widget")) { AddNode(t, p[0] == "layout" ? NodeKind.Layout : NodeKind.Widget, p[1]); continue; }
                if (p.Count == 2 && p[0] == "i18n") { AddLanguage(t, p[1]); continue; }
                if (p.Count > 2 && (p[0] == "layout" || p[0] == "widget")) {
                    _d.Add(C.Tree, t.Line, 1, $"[{t.Name}]: ID에는 점을 쓸 수 없습니다.");
                    continue;
                }
                _d.Add(C.UnknownProperty, t.Line, 1, $"알 수 없는 섹션 [{t.Name}]은(는) 무시됩니다.");
            }

            foreach (var t in toml.Tables)
                foreach (var e in t.Entries)
                    if (e.Dotted && !(t.Path.Count == 2 && t.Path[0] == "i18n"))
                        _d.Add(C.Syntax, e.Line, e.Column, $"점 키 '{e.Key}'는 [i18n.<lang>] 섹션에서만 쓸 수 있습니다.");

            LoadMeta(meta);
            LoadWindow(window);
            foreach (var n in _doc.Nodes) ValidateNode(n);
            ResolveTree();
            CheckExpressions();
            CheckI18n();
            return _doc;
        }

        // ---------------------------------------------------------------- meta / window

        private void LoadMeta(TomlTable? meta) {
            if (meta == null) { _d.Add(C.FormatVersion, 1, 1, "[meta] 섹션과 format이 필요합니다."); return; }
            foreach (var e in meta.Entries) {
                if (!Schema.MetaProps.TryGetValue(e.Key, out var spec)) { UnknownProp("meta", e); continue; }
                CheckKind(spec, e);
            }
            var format = meta.Find("format");
            if (format == null || format.Value.Kind != TomlKind.Integer) {
                _d.Add(C.FormatVersion, meta.Line, 1, "[meta] format(정수)이 필요합니다.");
            } else {
                _doc.Format = format.Value.Integer;
                if (_doc.Format != EmuiDocument.SupportedFormat)
                    _d.Add(C.FormatVersion, format.Line, format.Column, $"지원하지 않는 format {_doc.Format} (지원: {EmuiDocument.SupportedFormat}).");
            }
            var id = meta.Find("id");
            if (id == null || id.Value.Kind != TomlKind.String || id.Value.String.Length == 0)
                _d.Add(C.InvalidValue, meta.Line, 1, "[meta] id(문자열)가 필요합니다.");
            else _doc.DocId = id.Value.String;
            var lang = meta.Find("default_lang");
            if (lang != null && lang.Value.Kind == TomlKind.String) {
                _doc.DefaultLang = lang.Value.String;
                if (!LangTag.IsMatch(_doc.DefaultLang)) _d.Add(C.I18n, lang.Line, lang.Column, $"잘못된 언어 태그 '{_doc.DefaultLang}' (소문자 BCP 47).");
            }
            var dir = meta.Find("i18n_dir");
            if (dir != null && dir.Value.Kind == TomlKind.String) _doc.I18nDir = dir.Value.String;
        }

        private void LoadWindow(TomlTable? window) {
            if (window == null) { _d.Add(C.InvalidValue, 1, 1, "[window] 섹션이 필요합니다."); return; }
            foreach (var e in window.Entries) {
                if (!Schema.WindowProps.TryGetValue(e.Key, out var spec)) { UnknownProp("window", e); continue; }
                _doc.Window[e.Key] = e;
                CheckKind(spec, e);
            }
        }

        // ---------------------------------------------------------------- nodes

        private void AddNode(TomlTable t, NodeKind kind, string id) {
            var n = new EmuiNode(kind, id, t.Line, _doc.Nodes.Count);
            if (!IdPattern.IsMatch(id)) _d.Add(C.Tree, t.Line, 1, $"잘못된 ID '{id}' (형식: [a-z][a-z0-9_]*).");
            if (id == "root" || id == "template") _d.Add(C.Tree, t.Line, 1, $"'{id}'는 예약어라 ID로 쓸 수 없습니다.");
            var dup = _doc.Find(id);
            if (dup != null) _d.Add(C.Tree, t.Line, 1, $"ID '{id}'가 이미 {dup.Kind.ToString().ToLowerInvariant()}.{id} ({dup.Line}행)에 정의되어 있습니다 (layout·widget은 하나의 네임스페이스).");
            foreach (var e in t.Entries) n.Props[e.Key] = e;
            _doc.Nodes.Add(n);
        }

        private void ValidateNode(EmuiNode n) {
            var typeEntry = n.Props.TryGetValue("type", out var te) ? te : null;
            if (typeEntry == null || typeEntry.Value.Kind != TomlKind.String) {
                _d.Add(C.InvalidValue, n.Line, 1, $"{n}: type(문자열)이 필요합니다.");
                return;
            }
            n.Type = typeEntry.Value.String;
            n.Spec = Schema.FindType(n.Kind, n.Type);
            if (n.Spec == null) {
                var other = Schema.FindType(n.Kind == NodeKind.Layout ? NodeKind.Widget : NodeKind.Layout, n.Type);
                var hint = other != null ? $" ('{n.Type}'은(는) {(n.Kind == NodeKind.Layout ? "widget" : "layout")} 타입입니다)" : "";
                _d.Add(C.UnknownType, typeEntry.Line, typeEntry.Column, $"알 수 없는 {n.Kind.ToString().ToLowerInvariant()} 타입 '{n.Type}'{hint}.");
                return;
            }
            if (n.Kind == NodeKind.Widget) _doc.UseFeature(true, n.Spec.FeatureFlag!, typeEntry.Value.Line, typeEntry.Value.Column);

            foreach (var e in n.Props.Values) {
                if (!n.Spec.Props.TryGetValue(e.Key, out var spec)) { UnknownProp($"{n.Kind.ToString().ToLowerInvariant()}.{n.Id} ({n.Type})", e); continue; }
                CheckKind(spec, e);
                if (e.Key == "tooltip") _doc.UseFeature(false, "tooltip", e.Line, e.Column);
                if (e.Key == "math_eval" && e.Value.Kind == TomlKind.Boolean && e.Value.Boolean) _doc.UseFeature(false, "math_eval", e.Line, e.Column);
            }

            if (n.Props.TryGetValue("parent", out var pe) && pe.Value.Kind == TomlKind.String) n.ParentId = pe.Value.String;
            else if (!n.Props.ContainsKey("parent")) _d.Add(C.InvalidValue, n.Line, 1, $"{n}: parent가 필요합니다.");
            if (n.Props.TryGetValue("order", out var oe) && oe.Value.Kind == TomlKind.Integer) n.Order = oe.Value.Integer;

            if (n.Kind == NodeKind.Widget) ValidateWidget(n);
        }

        private void ValidateWidget(EmuiNode n) {
            var def = n.Props.TryGetValue("default", out var de) ? de : null;
            switch (n.Type) {
                case "toggle":
                    n.ValueType = ValueType.Bool;
                    if (def != null && def.Value.Kind != TomlKind.Boolean) Invalid(def, "toggle default는 bool이어야 합니다.");
                    break;
                case "card":
                    if (n.GetBool("toggleable")) n.ValueType = ValueType.Bool;
                    if (def != null) {
                        if (!n.GetBool("toggleable")) Invalid(def, "card default는 toggleable = true일 때만 쓸 수 있습니다.");
                        else if (def.Value.Kind != TomlKind.Boolean) Invalid(def, "card default는 bool이어야 합니다.");
                    }
                    break;
                case "slider": {
                    n.ValueType = ValueType.Number;
                    if (def != null && !def.Value.IsNumber) Invalid(def, "slider default는 숫자여야 합니다.");
                    var min = n.GetNumber("min");
                    var max = n.GetNumber("max");
                    var d = def != null && def.Value.IsNumber ? def.Value.AsDouble : (double?)null;
                    if (min.HasValue && max.HasValue && min.Value >= max.Value)
                        _d.Add(C.SliderRange, n.Props["min"].Line, n.Props["min"].Column, $"slider '{n.Id}': min({min}) >= max({max}).");
                    else if (d.HasValue && ((min.HasValue && d < min) || (max.HasValue && d > max)))
                        _d.Add(C.SliderRange, def!.Line, def.Column, $"slider '{n.Id}': default({d})가 [{min}, {max}] 범위 밖입니다.");
                    n.IsIntegerValue = AllInteger(n, "min", "max", "step", "default");
                    break;
                }
                case "input_field":
                    if (def != null && def.Value.Kind != TomlKind.String && !def.Value.IsNumber) Invalid(def, "input_field default는 문자열 또는 숫자여야 합니다.");
                    bool numeric = n.GetBool("math_eval") || (def != null && def.Value.IsNumber);
                    n.ValueType = numeric ? ValueType.Number : ValueType.String;
                    n.IsIntegerValue = numeric && def != null && def.Value.Kind == TomlKind.Integer;
                    break;
                case "dropdown":
                case "segmented":
                case "multi_dropdown": {
                    n.ValueType = ValueType.Number;
                    n.IsIntegerValue = true;
                    int count = n.Options.Count;
                    var opt = n.Props.TryGetValue("options", out var oe) ? oe : null;
                    if (opt == null || count == 0) _d.Add(C.InvalidValue, opt?.Line ?? n.Line, opt?.Column ?? 1, $"{n.Type} '{n.Id}': options(비어 있지 않은 문자열 배열)가 필요합니다.");
                    bool multi = n.Type == "multi_dropdown";
                    if (multi && count > 32) Invalid(opt!, "multi_dropdown 옵션은 최대 32개입니다.");
                    if (def != null) {
                        if (def.Value.Kind != TomlKind.Integer) Invalid(def, multi ? "multi_dropdown default는 정수 비트마스크여야 합니다." : $"{n.Type} default는 옵션 인덱스(정수)여야 합니다.");
                        else if (!multi && count > 0 && (def.Value.Integer < 0 || def.Value.Integer >= count)) Invalid(def, $"{n.Type} default {def.Value.Integer}가 옵션 범위 [0, {count - 1}] 밖입니다.");
                        else if (multi && count > 0 && count < 63 && (def.Value.Integer < 0 || def.Value.Integer >= (1L << count))) Invalid(def, $"multi_dropdown default가 옵션 {count}개의 비트 범위를 넘습니다.");
                    }
                    break;
                }
                case "color_picker":
                    if (def != null && (def.Value.Kind != TomlKind.String || !HexColor.IsMatch(def.Value.String))) Invalid(def, "color_picker default는 \"#RRGGBBAA\" 형식이어야 합니다.");
                    break;
            }
        }

        private static bool AllInteger(EmuiNode n, params string[] props) {
            foreach (var p in props) {
                var v = n.Get(p);
                if (v != null && v.Kind != TomlKind.Integer) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- tree

        private void ResolveTree() {
            var byId = new Dictionary<string, EmuiNode>(StringComparer.Ordinal);
            foreach (var n in _doc.Nodes) if (!byId.ContainsKey(n.Id)) byId[n.Id] = n;

            foreach (var n in _doc.Nodes) {
                if (n.ParentId == null) continue;
                var pe = n.Props["parent"];
                if (n.ParentId == "root") { continue; }
                if (n.ParentId == "template") {
                    if (n.Kind != NodeKind.Layout) _d.Add(C.Tree, pe.Line, pe.Column, $"{n}: parent = \"template\"은 레이아웃만 쓸 수 있습니다.");
                    continue;
                }
                if (!byId.TryGetValue(n.ParentId, out var parent)) {
                    _d.Add(C.Tree, pe.Line, pe.Column, $"{n}: 존재하지 않는 parent '{n.ParentId}'.");
                    continue;
                }
                if (parent.Spec != null && !parent.Spec.IsContainer) {
                    _d.Add(C.Tree, pe.Line, pe.Column, $"{n}: '{parent.Id}' ({parent.Type})는 컨테이너가 아닙니다 (컨테이너: 레이아웃, card).");
                    continue;
                }
                n.Parent = parent;
            }

            // 트리 순환
            var reported = new HashSet<EmuiNode>();
            foreach (var n in _doc.Nodes) {
                var seen = new HashSet<EmuiNode>();
                var cur = n;
                while (cur?.Parent != null && seen.Add(cur)) cur = cur.Parent;
                if (cur != null && cur.Parent != null && seen.Contains(cur) && reported.Add(cur)) {
                    _d.Add(C.Tree, cur.Line, 1, $"parent 순환이 있습니다: {string.Join(" -> ", CycleIds(cur))}.");
                }
            }
            foreach (var n in reported) n.Parent = null;

            foreach (var n in _doc.Nodes) {
                if (n.ParentId == null) continue;
                if (n.Parent != null) n.Parent.Children.Add(n);
                else if (n.ParentId == "root") _doc.Roots.Add(n);
                else if (n.ParentId == "template" && n.Kind == NodeKind.Layout) _doc.Templates.Add(n);
            }
            SortSiblings(_doc.Roots);
            foreach (var n in _doc.Nodes) SortSiblings(n.Children);

            // virtual_list template
            foreach (var n in _doc.Nodes) {
                if (n.Type != "virtual_list" || !n.Props.TryGetValue("template", out var te) || te.Value.Kind != TomlKind.String) continue;
                var target = byId.TryGetValue(te.Value.String, out var t) ? t : null;
                if (target == null || !target.IsTemplate) Invalid(te, $"template '{te.Value.String}'은(는) parent = \"template\"인 레이아웃이어야 합니다.");
            }
        }

        private static IEnumerable<string> CycleIds(EmuiNode start) {
            var cur = start;
            var ids = new List<string>();
            do { ids.Add(cur.Id); cur = cur.Parent!; } while (cur != start && ids.Count < 64);
            ids.Add(start.Id);
            return ids;
        }

        private static void SortSiblings(List<EmuiNode> list) {
            var sorted = list.OrderBy(x => x.Order).ThenBy(x => x.SourceIndex).ToList();
            list.Clear();
            list.AddRange(sorted);
        }

        // ---------------------------------------------------------------- expressions

        private void CheckExpressions() {
            var byId = new Dictionary<string, EmuiNode>(StringComparer.Ordinal);
            foreach (var n in _doc.Nodes) if (!byId.ContainsKey(n.Id)) byId[n.Id] = n;
            var deps = new Dictionary<EmuiNode, HashSet<EmuiNode>>();

            foreach (var n in _doc.Nodes) {
                foreach (var prop in new[] { "enable_if", "visible_if" }) {
                    if (!n.Props.TryGetValue(prop, out var e) || e.Value.Kind != TomlKind.String) continue;
                    if (n.Spec == null || !n.Spec.Props.ContainsKey(prop)) continue;
                    _doc.UseFeature(false, "conditional_ui", e.Line, e.Column);
                    Expr expr;
                    try { expr = ExprParser.Parse(e.Value.String); }
                    catch (ExprParser.ParseError pe) {
                        _d.Add(C.Expression, e.Value.Line, e.Value.Column + 1 + pe.Offset, $"{n.Id}.{prop}: {pe.Message}");
                        continue;
                    }
                    var result = ExprChecker.Check(expr, id => {
                        if (!byId.TryGetValue(id, out var target)) return null;
                        return new ExprSymbol(target.Kind == NodeKind.Widget ? target.ValueType : ValueType.None, target.IsIntegerValue, target.Type == "multi_dropdown");
                    });
                    for (int i = 0; i < result.Errors.Count; i++)
                        _d.Add(C.Expression, e.Value.Line, e.Value.Column + 1 + result.ErrorOffsets[i], $"{n.Id}.{prop}: {result.Errors[i]}");
                    if (result.References.Contains(n.Id))
                        _d.Add(C.Expression, e.Value.Line, e.Value.Column, $"{n.Id}.{prop}: 자기 자신을 참조합니다.");
                    if (result.FloatEquality)
                        _d.Add(C.FloatEquality, e.Value.Line, e.Value.Column, $"{n.Id}.{prop}: 정수가 아닌 숫자에 '=='/'!='를 쓰면 부동소수점 오차로 기대와 다를 수 있습니다.");
                    if (result.Errors.Count == 0) {
                        if (prop == "enable_if") n.EnableIf = expr; else n.VisibleIf = expr;
                    }
                    if (!deps.TryGetValue(n, out var set)) deps[n] = set = new HashSet<EmuiNode>();
                    foreach (var r in result.References) if (byId.TryGetValue(r, out var t) && t != n) set.Add(t);
                }
            }

            // 의존 순환 (A -> B -> A)
            var state = new Dictionary<EmuiNode, int>();
            var stack = new List<EmuiNode>();
            var inCycle = new HashSet<EmuiNode>();
            void Visit(EmuiNode v) {
                state[v] = 1;
                stack.Add(v);
                if (deps.TryGetValue(v, out var outs)) {
                    foreach (var w in outs) {
                        if (!state.TryGetValue(w, out var s)) Visit(w);
                        else if (s == 1) {
                            int i = stack.IndexOf(w);
                            var cycle = stack.Skip(i).ToList();
                            if (cycle.Any(inCycle.Add)) {
                                var ids = cycle.Select(c => c.Id).Concat(new[] { w.Id });
                                _d.Add(C.Expression, cycle[0].Line, 1, $"조건식 의존 순환: {string.Join(" -> ", ids)}.");
                            }
                        }
                    }
                }
                stack.RemoveAt(stack.Count - 1);
                state[v] = 2;
            }
            foreach (var n in deps.Keys.ToList()) if (!state.ContainsKey(n)) Visit(n);
        }

        // ---------------------------------------------------------------- i18n

        private void AddLanguage(TomlTable t, string lang) {
            if (!LangTag.IsMatch(lang)) _d.Add(C.I18n, t.Line, 1, $"잘못된 언어 태그 '{lang}' (소문자 BCP 47, 예: en, ko, zh-cn).");
            if (_doc.I18n.ContainsKey(lang)) return;
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            _doc.I18n[lang] = table;
            _doc.Languages.Add(lang);
            _langLines[lang] = t.Line;
            foreach (var e in t.Entries) {
                if (e.Value.Kind != TomlKind.String) { Invalid(e, $"i18n 값 '{e.Key}'는 문자열이어야 합니다."); continue; }
                if (e.Key.StartsWith("color.", StringComparison.Ordinal)) _d.Add(C.I18n, e.Line, e.Column, $"i18n 키 '{e.Key}'는 테마 토큰 접두사 'color.'와 겹칩니다.");
                table[e.Key] = e.Value.String;
            }
            foreach (var e in t.Entries)
                foreach (var other in t.Entries)
                    if (other.Key.StartsWith(e.Key + ".", StringComparison.Ordinal))
                        _d.Add(C.I18n, other.Line, other.Column, $"[i18n.{lang}] 키 '{e.Key}'가 '{other.Key}'의 접두사입니다.");
        }

        private void CheckI18n() {
            if (_keyUses.Count > 0) _doc.UseFeature(false, "i18n", _keyUses[0].line, _keyUses[0].col);
            if (_doc.I18nDir != null) return; // 외부 번역은 빌드 시 검사하지 않음
            _doc.I18n.TryGetValue(_doc.DefaultLang, out var defaults);
            foreach (var (key, line, col) in _keyUses)
                if (defaults == null || !defaults.ContainsKey(key))
                    _d.Add(C.MissingDefaultLangKey, line, col, $"i18n 키 '@{key}'가 기본 언어 [i18n.{_doc.DefaultLang}]에 없습니다.");
            foreach (var lang in _doc.Languages) {
                if (lang == _doc.DefaultLang) continue;
                var table = _doc.I18n[lang];
                foreach (var key in _doc.UsedKeys)
                    if (!table.ContainsKey(key))
                        _d.Add(C.MissingTranslation, _langLines[lang], 1, $"[i18n.{lang}]에 키 '{key}'의 번역이 없습니다.");
            }
        }

        // ---------------------------------------------------------------- value kinds

        private void CheckKind(PropSpec spec, TomlEntry e) {
            var v = e.Value;
            switch (spec.Kind) {
                case PropKind.String:
                case PropKind.Text:
                case PropKind.NodeRef:
                case PropKind.Expression:
                    if (v.Kind != TomlKind.String) { Invalid(e, $"'{e.Key}'는 문자열이어야 합니다."); return; }
                    if (spec.Kind == PropKind.Text || spec.Kind == PropKind.String) CheckTextRef(v, e.Key);
                    return;
                case PropKind.Color:
                    if (v.Kind != TomlKind.String) { Invalid(e, $"'{e.Key}'는 색상 문자열이어야 합니다."); return; }
                    if (v.String.StartsWith("@color.", StringComparison.Ordinal)) {
                        var token = v.String.Substring(7);
                        if (!Schema.ThemeTokens.Contains(token)) _d.Add(C.UnknownThemeToken, v.Line, v.Column, $"알 수 없는 테마 토큰 '{v.String}'.");
                    } else if (HexColor.IsMatch(v.String)) {
                        _d.Add(C.HexColor, v.Line, v.Column, $"하드코딩 색상 '{v.String}' 대신 @color.* 토큰을 권장합니다.");
                    } else {
                        Invalid(e, $"'{e.Key}'는 @color.* 토큰 또는 #RRGGBB(AA)여야 합니다.");
                    }
                    return;
                case PropKind.Bool:
                    if (v.Kind != TomlKind.Boolean) Invalid(e, $"'{e.Key}'는 bool이어야 합니다.");
                    return;
                case PropKind.Integer:
                    if (v.Kind != TomlKind.Integer) Invalid(e, $"'{e.Key}'는 정수여야 합니다.");
                    return;
                case PropKind.Number:
                    if (!v.IsNumber) Invalid(e, $"'{e.Key}'는 숫자여야 합니다.");
                    return;
                case PropKind.IntPair:
                case PropKind.IntQuad: {
                    int n = spec.Kind == PropKind.IntPair ? 2 : 4;
                    if (v.Kind != TomlKind.Array || v.Items.Count != n || v.Items.Any(i => i.Kind != TomlKind.Integer || i.Integer < 0))
                        Invalid(e, $"'{e.Key}'는 0 이상의 정수 {n}개 배열이어야 합니다.");
                    return;
                }
                case PropKind.TextArray:
                    if (v.Kind != TomlKind.Array || v.Items.Any(i => i.Kind != TomlKind.String)) { Invalid(e, $"'{e.Key}'는 문자열 배열이어야 합니다."); return; }
                    foreach (var i in v.Items) CheckTextRef(i, e.Key);
                    return;
                case PropKind.Enum:
                    if (v.Kind != TomlKind.String || !spec.EnumValues.Contains(v.String))
                        Invalid(e, $"'{e.Key}'는 {string.Join(" / ", spec.EnumValues.Select(x => "\"" + x + "\""))} 중 하나여야 합니다.");
                    return;
            }
        }

        private void CheckTextRef(TomlValue v, string prop) {
            var s = v.String;
            if (s.Length == 0 || s[0] != '@' || s.StartsWith("@@", StringComparison.Ordinal)) return;
            if (s.StartsWith("@color.", StringComparison.Ordinal)) {
                _d.Add(C.InvalidValue, v.Line, v.Column, $"'{prop}'는 텍스트 속성이라 테마 토큰 '{s}'을 쓸 수 없습니다 (리터럴은 '@@').");
                return;
            }
            var key = s.Substring(1);
            if (key.Length == 0) { _d.Add(C.InvalidValue, v.Line, v.Column, "빈 i18n 키 '@'."); return; }
            _keyUses.Add((key, v.Line, v.Column));
            if (!_doc.UsedKeys.Contains(key)) _doc.UsedKeys.Add(key);
        }

        private void Invalid(TomlEntry e, string msg) => _d.Add(C.InvalidValue, e.Value.Line, e.Value.Column, msg);
        private void UnknownProp(string owner, TomlEntry e) => _d.Add(C.UnknownProperty, e.Line, e.Column, $"{owner}: 알 수 없는 속성 '{e.Key}'는 무시됩니다.");
    }
}
