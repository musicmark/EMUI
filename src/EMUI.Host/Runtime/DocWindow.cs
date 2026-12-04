// SPDX-License-Identifier: LGPL-3.0-or-later
// source-embedded 모드(EMUI_EMBEDDED)에서는 이 파일이 모드 DLL에 함께 컴파일되며, emui.conf에서 켠 위젯(EMUI_USE_*)만 남습니다.
// Host 빌드에는 EMUI_EMBEDDED가 없으므로 모든 위젯이 들어갑니다. (O5Kit 파일 선택: src/EMUI.Source/EMUI.Source.targets)
#if !EMUI_EMBEDDED || EMUI_USE_SLIDER || EMUI_USE_INPUT_FIELD || EMUI_USE_COLOR_PICKER
#define EMUI_HAS_EVAL
#endif
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Format.Toml;
using EMUI.Host.Logic;
using EMUI.O5Kit.Control;
using EMUI.O5Kit.Behaviour;
using EMUI.O5Kit.Core;
#if EMUI_HAS_EVAL
using EMUI.O5Kit.Eval;
#endif
using EMUI.O5Kit.Factory;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace EMUI.Host.Runtime {
    /// <summary>multi_dropdown용 32비트 플래그 (O5MultiDropdown은 enum 타입이 필요).</summary>
    [Flags]
    public enum EmuiBits : uint {
        None = 0, B0 = 1u << 0, B1 = 1u << 1, B2 = 1u << 2, B3 = 1u << 3, B4 = 1u << 4, B5 = 1u << 5, B6 = 1u << 6, B7 = 1u << 7,
        B8 = 1u << 8, B9 = 1u << 9, B10 = 1u << 10, B11 = 1u << 11, B12 = 1u << 12, B13 = 1u << 13, B14 = 1u << 14, B15 = 1u << 15,
        B16 = 1u << 16, B17 = 1u << 17, B18 = 1u << 18, B19 = 1u << 19, B20 = 1u << 20, B21 = 1u << 21, B22 = 1u << 22, B23 = 1u << 23,
        B24 = 1u << 24, B25 = 1u << 25, B26 = 1u << 26, B27 = 1u << 27, B28 = 1u << 28, B29 = 1u << 29, B30 = 1u << 30, B31 = 1u << 31,
    }

    /// <summary>창별 선택 시스템 (모드가 emui.conf에서 켠 것만).</summary>
    internal sealed class DocOptions {
        /// <summary>undo_redo: Ctrl+Z / Ctrl+Y 변경 기록.</summary>
        public bool Undo;
        /// <summary>profiles: 프로필 저장 폴더 (null이면 끔).</summary>
        public string? ProfileDir;
    }

    /// <summary>
    /// .emui 문서 + 생성된 바인딩(IEmuiGeneratedWindow)으로 창 내용을 구성합니다.
    /// 값 변경은 이벤트 기반: 사용자가 값을 확정할 때만 Set → (실패 시 롤백) → 전체 값·조건 재적용.
    /// 모든 모드 코드 호출은 <see cref="Guard"/>로 격리합니다.
    /// </summary>
    internal sealed class DocWindow {
        private sealed class Slot {
            public EmuiNode Node = null!;
            public GameObject Root = null!;
            public O5Object? Control;
            public Action? Push;   // 모델 값 → 컨트롤
        }

        private readonly O5Context _ctx;
        private readonly RectTransform _popups;
        private readonly EmuiDocument _doc;
        private readonly IEmuiGeneratedWindow _w;
        private readonly string _lang;
        private readonly Action<string, Exception> _fault;
        private readonly Action? _committed;
        private readonly EmuiBindContext _bind = new EmuiBindContext();
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly DocOptions _opt;
        private IBind _target;          // 지금 만드는 위젯의 바인딩 대상
        private CellCtx? _cell;         // virtual_list 셀을 만드는 중이면 그 셀
#if !EMUI_EMBEDDED || EMUI_USE_VIRTUAL_LIST
        private readonly List<VirtualListView> _lists = new List<VirtualListView>();
#endif
        private readonly UndoHistory? _undo;
        private bool _pushing;

        public List<O5Object> Controls { get; } = new List<O5Object>();

        /// <param name="committed">사용자가 값을 확정해 받아들여졌을 때 (auto_persist 저장 예약용).</param>
        /// <param name="popups">색 선택 팝업을 띄울 팝업 레이어 (모든 창 위, 창 바깥까지 표시).</param>
        public DocWindow(O5Context ctx, RectTransform popups, EmuiDocument doc, IEmuiGeneratedWindow w, string language, Action<string, Exception> fault, Action? committed = null, DocOptions? options = null) {
            _ctx = ctx; _popups = popups; _doc = doc; _w = w; _lang = language; _fault = fault; _committed = committed;
            _opt = options ?? new DocOptions();
            _target = new WindowBind(w);
#if !EMUI_EMBEDDED || EMUI_USE_UNDO_REDO
            if (_opt.Undo) _undo = new UndoHistory();
#endif
        }

        /// <summary>undo_redo가 켜진 창인지.</summary>
        public bool UndoEnabled => _undo != null;

        public string Text(string? raw) => TextResolver.Resolve(_doc, raw, _lang);

        public void Build(Transform content) {
            if (!Guard("OnDynamicBind", () => _w.DynamicBind(_bind))) return;
#if !EMUI_EMBEDDED || EMUI_USE_PROFILES
            if (_opt.ProfileDir != null) BuildProfileBar(content);
#endif
            foreach (var n in _doc.Roots) BuildNode(n, content);
            RefreshAll();
        }

        public void Dispose() {
            foreach (var c in Controls) { try { c.Dispose(); } catch { /* 종료 중 파괴된 오브젝트 */ } }
            Controls.Clear();
#if !EMUI_EMBEDDED || EMUI_USE_VIRTUAL_LIST
            foreach (var l in _lists) l.Dispose();
            _lists.Clear();
#endif
            _slots.Clear();
            _bind.Clear();
        }

        // ------------------------------------------------------------------ 값·조건 동기화

        /// <summary>모델 값을 모든 컨트롤에 다시 반영하고 enable_if / visible_if를 재평가합니다.</summary>
        public void RefreshAll() {
            _pushing = true;
            try {
                foreach (var s in _slots) {
                    if (s.Push != null && !Guard("Get", s.Push)) return;
                    int slot = s.Node.IdSlot;
                    bool visible = true, enabled = true;
                    if (s.Node.VisibleIf != null && !Guard("IsVisible", () => visible = _w.IsVisible(slot))) return;
                    if (s.Node.EnableIf != null && !Guard("IsEnabled", () => enabled = _w.IsEnabled(slot))) return;
                    if (s.Root.activeSelf != visible) s.Root.SetActive(visible);
                    s.Control?.SetBlocked(!enabled);
                }
            } finally {
                _pushing = false;
            }
        }

        /// <param name="node">값을 가진 위젯 (undo 기록용, 동작만 있는 버튼은 null).</param>
        private void Commit(string what, EmuiNode? node, CellCtx? cell, Func<bool> set) {
            if (_pushing) return;
            if (cell != null) {
                // virtual_list 셀: 항목에 쓰고 그 셀만 다시 표시 (거부되면 이전 값으로 돌아감)
                Guard(what, () => set());
                RefreshCell(cell);
                return;
            }
            object? before = null;
            bool track = _undo != null && node != null;
            if (track && !Guard("Get", () => before = ValueLogic.Read(_w, node!))) return;
            bool accepted = false;
            if (!Guard(what, () => accepted = set())) return;
            if (accepted) {
                if (track) {
                    object? after = null;
                    if (Guard("Get", () => after = ValueLogic.Read(_w, node!)) && !ValueLogic.Same(before, after))
                        _undo!.Record(new[] { new ValueChange(node!, before, after) });
                }
                _committed?.Invoke();
            }
            RefreshAll(); // 거부(롤백)되었으면 이전 값이 다시 표시되고, 받아들였으면 조건이 갱신됩니다.
        }

        // ---- 인게임 자동 확인(--emui-ext-test)용: 사용자가 컨트롤로 값을 확정한 것과 같은 경로
        internal void TestCommit(EmuiNode n, object value) => Commit("Test", n, null, () => ValueLogic.Write(_w, n, value));
#if !EMUI_EMBEDDED || EMUI_USE_PROFILES
        internal void TestSaveProfile(string name) => SaveProfile(name);
        internal void TestLoadProfile(string name) => LoadProfile(name);
        internal void TestRefreshProfiles() => RefreshProfiles();
#endif
        internal string ListInfo() {
#if !EMUI_EMBEDDED || EMUI_USE_VIRTUAL_LIST
            return string.Join("; ", _lists.Select(l => $"pool {l.PoolSize} cells for {l.ItemCount} items"));
#else
            return "";
#endif
        }

        /// <summary>마지막 변경 묶음을 되돌립니다 (undo_redo). 바뀐 값이 있으면 true.</summary>
        public bool Undo() => Step(true);

        /// <summary>되돌린 변경을 다시 적용합니다 (undo_redo).</summary>
        public bool Redo() => Step(false);

        private bool Step(bool undo) {
            if (_undo == null) return false;
            bool changed = false;
            Func<EmuiNode, object?, bool> apply = (n, v) => ValueLogic.Write(_w, n, v);
            if (!Guard(undo ? "Undo" : "Redo", () => changed = undo ? _undo.Undo(apply) : _undo.Redo(apply))) return false;
            if (changed) _committed?.Invoke();
            RefreshAll();
            return changed;
        }

#if !EMUI_EMBEDDED || EMUI_USE_PROFILES
        // ------------------------------------------------------------------ profiles

        private O5Dropdown<string>? _profileDrop;
        private string _profile = "";

        /// <summary>창 맨 위 프로필 줄: [프로필 선택] [새로] [저장] [삭제] [내보내기] [가져오기]. 선택하면 그 프로필을 불러옵니다.</summary>
        private void BuildProfileBar(Transform content) {
            var dir = _opt.ProfileDir!;
            // 두 줄: 프로필 선택(전체 폭) / 동작 버튼(같은 폭으로 나눔). 좁은 창에서도 글자가 줄바꿈되지 않게 합니다.
            var top = O5Factory.Row(_ctx, content);
            top.gameObject.name = "emui:profiles";
            var th = top.gameObject.AddComponent<HorizontalLayoutGroup>();
            th.spacing = 4f; th.childControlWidth = th.childControlHeight = true; th.childForceExpandWidth = false; th.childForceExpandHeight = true;
            var row = O5Factory.Row(_ctx, content);
            row.gameObject.name = "emui:profile-actions";
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 4f; h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = true; h.childForceExpandHeight = true;
            var names = ProfileNames();
            _profile = names.Count > 0 ? names[0] : "";
            _profileDrop = O5Factory.DropDown<string>(_ctx, top, "emui_profile", o => {
                o.Values = names; o.Value = _profile; o.DefaultValue = _profile;
                o.Display = p => p.Length == 0 ? L("(프로필 없음)", "(no profile)") : p;
                o.OnChanged = p => { _profile = p ?? ""; if (_profile.Length > 0) LoadProfile(_profile); };
            });
            Flex(_profileDrop.Rect, 1f, 120f);
            Controls.Add(_profileDrop);
            ProfileButton(row, L("새로", "New"), () => { _profile = ProfileLogic.NextName(ProfileNames().Where(n => n.Length > 0)); SaveProfile(_profile); });
            ProfileButton(row, L("저장", "Save"), () => { if (_profile.Length == 0) _profile = ProfileLogic.NextName(new string[0]); SaveProfile(_profile); });
            ProfileButton(row, L("삭제", "Delete"), () => {
                if (_profile.Length == 0) return;
                try { System.IO.File.Delete(ProfileLogic.PathOf(dir, _profile)); } catch (Exception e) { _fault("profile delete", e); }
                _profile = "";
                RefreshProfiles();
            });
            ProfileButton(row, L("내보내기", "Export"), () => {
                string json = "";
                if (Guard("Export", () => json = ProfileLogic.Export(_w, _doc))) GUIUtility.systemCopyBuffer = json;
            });
            ProfileButton(row, L("가져오기", "Import"), () => ApplyProfileJson(GUIUtility.systemCopyBuffer, "가져오기"));
        }

        /// <summary>EMUI가 붙이는 UI 문구: 창 언어가 한국어면 ko, 아니면 en.</summary>
        private string L(string ko, string en) => _lang.StartsWith("ko", StringComparison.OrdinalIgnoreCase) ? ko : en;

        private List<string> ProfileNames() {
            var names = ProfileLogic.List(_opt.ProfileDir!);
            return names.Count > 0 ? names : new List<string> { "" };
        }

        private void RefreshProfiles() {
            var names = ProfileNames();
            if (!names.Contains(_profile)) _profile = names[0];
            _profileDrop?.SetValues(names);
            _profileDrop?.Set(_profile, false);
        }

        private void SaveProfile(string name) {
            var clean = ProfileLogic.CleanName(name) ?? ProfileLogic.NextName(new string[0]);
            string json = "";
            if (!Guard("Export", () => json = ProfileLogic.Export(_w, _doc))) return;
            try {
                System.IO.Directory.CreateDirectory(_opt.ProfileDir!);
                System.IO.File.WriteAllText(ProfileLogic.PathOf(_opt.ProfileDir!, clean), json, new System.Text.UTF8Encoding(false));
            } catch (Exception e) { _fault("profile save", e); return; }
            _profile = clean;
            RefreshProfiles();
        }

        private void LoadProfile(string name) {
            string json;
            try { json = System.IO.File.ReadAllText(ProfileLogic.PathOf(_opt.ProfileDir!, name), System.Text.Encoding.UTF8); }
            catch (Exception e) { _fault("profile load", e); return; }
            ApplyProfileJson(json, name);
        }

        /// <summary>프로필 JSON을 적용합니다. 바뀐 값은 하나의 undo 묶음으로 기록합니다.</summary>
        private void ApplyProfileJson(string? json, string what) {
            List<ValueChange>? changes = null;
            var rejected = new List<string>();
            if (!Guard("Import", () => changes = ProfileLogic.Import(_w, _doc, json, rejected))) return;
            if (changes == null) { Debug.LogWarning($"[EMUI] 프로필 '{what}': JSON 객체가 아닙니다."); return; }
            if (rejected.Count > 0) Debug.LogWarning($"[EMUI] 프로필 '{what}': 적용하지 않은 항목 {string.Join(", ", rejected)}");
            if (changes.Count > 0) { _undo?.Record(changes); _committed?.Invoke(); }
            RefreshAll();
        }

        private void ProfileButton(Transform row, string text, Action onClick) {
            var b = O5Factory.Button(_ctx, row, "emui_profile_" + text, o => { o.Text = text; o.OnClick = onClick; });
            Flex(b.Rect, 1f, 0f);
            Controls.Add(b);
        }

        private static void Flex(RectTransform r, float flexible, float preferred) {
            var le = r.GetComponent<LayoutElement>() ?? r.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = flexible; le.preferredWidth = preferred; le.minWidth = Math.Min(preferred, 60f);
        }
#endif

        private bool Guard(string what, Action action) {
            try { action(); return true; }
            catch (Exception e) { _fault(what, e); return false; }
        }

        // ------------------------------------------------------------------ 트리 구성

        private void BuildNode(EmuiNode n, Transform parent) {
            if (n.Spec == null) return;
            if (n.Kind == NodeKind.Layout) { BuildLayout(n, parent); return; }
            BuildWidget(n, parent);
        }

        private void BuildLayout(EmuiNode n, Transform parent) {
            var go = new GameObject($"{n.Type}:{n.Id}", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            if (n.GetNumber("height") is double h) le.preferredHeight = (float)h;
            if (n.GetNumber("width") is double w) le.preferredWidth = (float)w;
            le.flexibleWidth = 1f;
            Transform childParent = go.transform;
            int spacing = (int)(n.GetNumber("spacing") ?? 6);
            switch (n.Type) {
                case "row": {
                    var g = go.AddComponent<HorizontalLayoutGroup>();
                    g.spacing = spacing; g.padding = Padding(n);
                    g.childControlWidth = g.childControlHeight = true;
                    g.childForceExpandWidth = n.GetBool("expand", true); g.childForceExpandHeight = false;
                    g.childAlignment = Align(n.GetString("align"));
                    break;
                }
                case "column": {
                    var g = go.AddComponent<VerticalLayoutGroup>();
                    g.spacing = spacing; g.padding = Padding(n);
                    g.childControlWidth = g.childControlHeight = true;
                    g.childForceExpandWidth = true; g.childForceExpandHeight = false;
                    break;
                }
                case "grid": {
                    var g = go.AddComponent<GridLayoutGroup>();
                    g.spacing = new Vector2(spacing, spacing); g.padding = Padding(n);
                    g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    g.constraintCount = (int)Math.Max(1, n.GetNumber("columns") ?? 2);
                    var cs = n.Get("cell_size");
                    g.cellSize = cs != null && cs.Kind == TomlKind.Array && cs.Items.Count == 2 ? new Vector2(cs.Items[0].Integer, cs.Items[1].Integer) : new Vector2(160f, 40f);
                    break;
                }
                case "scroll": {
                    if (le.preferredHeight <= 0) le.preferredHeight = 200f;
                    var (_, content, _) = O5Factory.ScrollView(_ctx, go.transform, spacing: spacing);
                    childParent = content;
                    break;
                }
            }
            AddSlot(n, go, null, null);
            foreach (var c in n.Children) BuildNode(c, childParent);
        }

        private void BuildWidget(EmuiNode n, Transform parent) {
            int slot = n.IdSlot;
            // 바인딩 대상: 창(생성된 바인딩) 또는 virtual_list 셀(목록 항목). 람다가 나중에 실행되므로 지금 값을 잡아 둡니다.
            var b = _target;
            var cellCtx = _cell;
            var un = cellCtx == null ? n : null; // undo는 창 값만 기록
#if !EMUI_EMBEDDED || EMUI_USE_CARD
            if (n.Type == "card") {
                bool toggleable = n.GetBool("toggleable");
                bool active = true;
                if (toggleable) Guard("Get", () => active = b.GetBool(n));
                var (cardRect, contentRect) = O5Factory.Card(_ctx, parent, Text(n.GetString("title")), active,
                    toggleable ? v => Commit("SetBool", un, cellCtx, () => b.SetBool(n, v)) : (Action<bool>?)null, null,
                    showDeleteButton: false, showActiveToggle: toggleable);
                AddSlot(n, cardRect.gameObject, null, null);
                foreach (var c in n.Children) BuildNode(c, contentRect);
                ConfigureFoldout(cardRect, n.GetBool("collapsible"), n.GetBool("default_open", true));
                return;
            }
#endif
            // segmented·color_picker는 자체 LayoutElement로 크기를 정하므로 레이아웃 그룹 부모에 직접 만듭니다
            // (Row 안에 넣으면 부모가 크기를 잡아 주지 않아 기본 정사각형으로 찌그러짐). 나머지는 Row 셀 안에 만듭니다.
            bool selfLayout = n.Type == "segmented" || n.Type == "color_picker";
            var cell = selfLayout ? (RectTransform)parent : O5Factory.Row(_ctx, parent);
            if (!selfLayout) cell.gameObject.name = $"{n.Type}:{n.Id}";
            if (!selfLayout && n.GetNumber("height") is double ch) cell.GetComponent<LayoutElement>().preferredHeight = (float)ch;
            O5Object? control = null;
            Action? push = null;
            var label = Text(n.GetString("label"));

            switch (n.Type) {
                case "label": {
                    var style = n.GetString("style") ?? "body";
                    var tmp = style == "h1" ? O5Factory.ControlTextH1(_ctx, cell) : O5Factory.ControlText(_ctx, cell, style == "h2" ? _ctx.Theme.FontSizeBody * 1.25f : style == "caption" ? _ctx.Theme.FontSizeBody * 0.85f : _ctx.Theme.FontSizeBody);
                    var fixedText = Text(n.GetString("text"));
                    tmp.text = fixedText;
                    tmp.alignment = n.GetString("align") == "center" ? TextAlignmentOptions.Center : n.GetString("align") == "right" ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                    if (ThemeColors.TryGet(_ctx.Theme, n.GetString("color"), out var c)) tmp.color = c;
                    // 바인딩된 label은 C# 값을 표시 (바인딩 안 됐으면 생성 필드의 빈 값 대신 고정 텍스트)
                    push = () => { var v = b.GetString(n); tmp.text = string.IsNullOrEmpty(v) ? fixedText : v; };
                    break;
                }
                case "button":
                    control = O5Factory.Button(_ctx, cell, n.Id, o => { o.Text = label; o.OnClick = () => Commit("Invoke", null, cellCtx, () => { b.Invoke(n); return true; }); });
                    break;
                case "toggle": {
                    var t = O5Factory.Toggle(_ctx, cell, n.Id, o => {
                        o.Text = label;
                        o.DefaultValue = n.GetBool("default");
                        o.OnChanged = v => Commit("SetBool", un, cellCtx, () => b.SetBool(n, v));
                    });
                    control = t;
                    push = () => t.Set(b.GetBool(n), false);
                    break;
                }
#if !EMUI_EMBEDDED || EMUI_USE_SLIDER
                case "slider": {
                    double min = n.GetNumber("min") ?? 0, max = n.GetNumber("max") ?? 1;
                    var s = O5Factory.Slider(_ctx, cell, n.Id, o => {
                        o.Label = label; o.Min = min; o.Max = max;
                        o.DefaultValue = n.GetNumber("default");
                        if (n.GetString("format") is string f) o.Format = f;
                        if (n.GetNumber("step") is double st && st > 0) o.DragStep = st;
                        if (n.GetString("scale") == "log") o.Scale = O5ValueScale.Log;
                        o.OnComplete = v => Commit("SetNumber", un, cellCtx, () => b.SetNumber(n, v));
                    });
                    control = s;
                    push = () => s.Set(b.GetNumber(n), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_INPUT_FIELD
                case "input_field": {
                    bool numeric = n.ValueType == Format.ValueType.Number;
                    bool mathEval = numeric && n.GetBool("math_eval");
                    var inp = O5Factory.Input(_ctx, cell, n.Id, o => {
                        o.Placeholder = Text(n.GetString("placeholder"));
                        o.Multiline = n.GetBool("multiline");
                        o.Monospace = n.GetBool("monospace");
                        o.OnEndEdit = text => Commit(numeric ? "SetNumber" : "SetString", un, cellCtx, () => {
                            if (!numeric) return b.SetString(n, text ?? "");
#if !EMUI_EMBEDDED || EMUI_USE_MATH_EVAL
                            if (mathEval) {
                                // math_eval: "1+2*PI" 같은 수식 (O5Kit Evaluator). 해석 실패면 롤백.
                                var (r, st) = Evaluator<double>.Evaluate(text ?? "", b.GetNumber(n));
                                return st != EvalState.Error && st != EvalState.Same && b.SetNumber(n, r);
                            }
#endif
                            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && b.SetNumber(n, d);
                        });
                    });
                    control = inp;
                    push = numeric
                        ? (Action)(() => inp.Set(b.GetNumber(n).ToString("R", CultureInfo.InvariantCulture), false))
                        : () => inp.Set(b.GetString(n), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_DROPDOWN
                case "dropdown": {
                    var opts = n.Options.Select(Text).ToList();
                    var d = O5Factory.DropDown<int>(_ctx, cell, n.Id, o => {
                        o.Values = Enumerable.Range(0, opts.Count).ToList();
                        o.Display = i => i >= 0 && i < opts.Count ? opts[i] : "?";
                        o.DefaultValue = (int)(n.GetNumber("default") ?? 0);
                        o.OnChanged = i => Commit("SetIndex", un, cellCtx, () => b.SetIndex(n, i));
                    });
                    control = d;
                    push = () => d.Set(b.GetIndex(n), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_SEGMENTED
                case "segmented": {
                    var opts = n.Options.Select(Text).ToList();
                    var sg = O5Factory.Segmented<int>(_ctx, cell, n.Id, o => {
                        o.Values = Enumerable.Range(0, opts.Count).ToList();
                        o.Display = i => i >= 0 && i < opts.Count ? opts[i] : "?";
                        o.DefaultValue = (int)(n.GetNumber("default") ?? 0);
                        o.OnChanged = i => Commit("SetIndex", un, cellCtx, () => b.SetIndex(n, i));
                    });
                    control = sg;
                    push = () => sg.Set(b.GetIndex(n), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_MULTI_DROPDOWN
                case "multi_dropdown": {
                    var opts = n.Options.Select(Text).ToList();
                    var bits = Enumerable.Range(0, Math.Min(32, opts.Count)).Select(i => (EmuiBits)(1u << i)).ToList();
                    var md = O5Factory.MultiDropDown<EmuiBits>(_ctx, cell, n.Id, o => {
                        o.Values = bits;
                        o.Display = b => { int i = bits.IndexOf(b); return i >= 0 ? opts[i] : b.ToString(); };
                        o.DefaultValue = (EmuiBits)(uint)(n.GetNumber("default") ?? 0);
                        o.OnChanged = v => Commit("SetIndex", un, cellCtx, () => b.SetIndex(n, unchecked((int)(uint)v)));
                    });
                    control = md;
                    push = () => md.Set((EmuiBits)unchecked((uint)b.GetIndex(n)), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_COLOR_PICKER
                case "color_picker": {
                    var cp = O5Factory.ColorPicker(_ctx, cell, n.Id, o => {
                        o.Label = label;
                        o.CanvasRect = _popups; // O5Kit 필수 옵션 (없으면 예외): 창은 내용을 잘라 내므로 팝업은 창 밖 팝업 레이어에 띄움
                        o.OnComplete = c => Commit("SetColor", un, cellCtx, () => b.SetColor(n, ThemeColors.ToRgba(c)));
                    });
                    control = cp;
                    push = () => cp.Set(ThemeColors.FromRgba(b.GetColor(n)), false);
                    break;
                }
#endif
                case "separator": {
                    var le = cell.GetComponent<LayoutElement>();
                    le.preferredHeight = (float)(n.GetNumber("thickness") ?? 1) + 8f;
                    var line = new GameObject("line", typeof(RectTransform), typeof(Image));
                    line.transform.SetParent(cell, false);
                    var rt = (RectTransform)line.transform;
                    rt.anchorMin = new Vector2(0f, 0.5f); rt.anchorMax = new Vector2(1f, 0.5f);
                    rt.sizeDelta = new Vector2(0f, (float)(n.GetNumber("thickness") ?? 1));
                    var img = line.GetComponent<Image>();
                    img.color = ThemeColors.TryGet(_ctx.Theme, n.GetString("color"), out var sc) ? sc : _ctx.Theme.Outline;
                    img.raycastTarget = false;
                    break;
                }
                case "virtual_list": {
#if !EMUI_EMBEDDED || EMUI_USE_VIRTUAL_LIST
                    if (cellCtx != null) break; // 셀 안의 목록은 지원하지 않음
                    cell.GetComponent<LayoutElement>().preferredHeight = (float)(n.GetNumber("height") ?? 240);
                    var tplId = n.GetString("template");
                    var tpl = tplId != null ? _doc.Find(tplId) : null;
                    var view = new VirtualListView(this, cell, n, tpl, Math.Max((float)(n.GetNumber("item_height") ?? 0), _ctx.Theme.ControlHeightFor(_ctx.Theme.FontSizeBody) + 4f));
                    _lists.Add(view);
                    push = () => { object? src = null; if (Guard("GetObject", () => src = _w.GetObject(slot))) view.SetSource(src); };
#endif
                    break;
                }
            }
            if (control != null) Controls.Add(control);
            var root = selfLayout && control != null ? control.Rect : cell;
            if (selfLayout && control != null) root.gameObject.name = $"{n.Type}:{n.Id}";
            AddTooltip(n, root);
            AddSlot(n, root.gameObject, control, push);
        }

        // ------------------------------------------------------------------ 바인딩 대상

        /// <summary>위젯 값의 출처: 창(슬롯) 또는 목록 항목(템플릿 위젯 ID).</summary>
        private interface IBind {
            bool GetBool(EmuiNode n); bool SetBool(EmuiNode n, bool v);
            double GetNumber(EmuiNode n); bool SetNumber(EmuiNode n, double v);
            string GetString(EmuiNode n); bool SetString(EmuiNode n, string v);
            int GetIndex(EmuiNode n); bool SetIndex(EmuiNode n, int v);
            uint GetColor(EmuiNode n); bool SetColor(EmuiNode n, uint v);
            void Invoke(EmuiNode n);
        }

        private sealed class WindowBind : IBind {
            private readonly IEmuiGeneratedWindow _w;
            public WindowBind(IEmuiGeneratedWindow w) { _w = w; }
            public bool GetBool(EmuiNode n) => _w.GetBool(n.IdSlot);
            public bool SetBool(EmuiNode n, bool v) => _w.SetBool(n.IdSlot, v);
            public double GetNumber(EmuiNode n) => _w.GetNumber(n.IdSlot);
            public bool SetNumber(EmuiNode n, double v) => _w.SetNumber(n.IdSlot, v);
            public string GetString(EmuiNode n) => _w.GetString(n.IdSlot);
            public bool SetString(EmuiNode n, string v) => _w.SetString(n.IdSlot, v);
            public int GetIndex(EmuiNode n) => _w.GetIndex(n.IdSlot);
            public bool SetIndex(EmuiNode n, int v) => _w.SetIndex(n.IdSlot, v);
            public uint GetColor(EmuiNode n) => _w.GetColor(n.IdSlot);
            public bool SetColor(EmuiNode n, uint v) => _w.SetColor(n.IdSlot, v);
            public void Invoke(EmuiNode n) => _w.Invoke(n.IdSlot);
        }

        /// <summary>목록 항목 값 (IEmuiListItem). 항목이 이를 구현하지 않으면 첫 label에 ToString()만 표시합니다.</summary>
        private sealed class ItemBind : IBind {
            private readonly string? _fallbackLabel;
            public object? Item;
            public ItemBind(string? fallbackLabel) { _fallbackLabel = fallbackLabel; }

            private object? Get(EmuiNode n) => ItemAccess.Get(Item, n.Id);
            private static bool Numeric(object? v) => v is IConvertible && !(v is string) && !(v is bool) && !(v is char);

            public bool GetBool(EmuiNode n) => Get(n) is bool b && b;
            public double GetNumber(EmuiNode n) { var v = Get(n); return Numeric(v) ? ((IConvertible)v!).ToDouble(CultureInfo.InvariantCulture) : 0d; }
            public string GetString(EmuiNode n) {
                if (!ItemAccess.IsItem(Item)) return n.Id == _fallbackLabel ? Item?.ToString() ?? "" : "";
                return Get(n)?.ToString() ?? "";
            }
            public int GetIndex(EmuiNode n) { var v = Get(n); return Numeric(v) ? unchecked((int)((IConvertible)v!).ToInt64(CultureInfo.InvariantCulture)) : 0; }
            public uint GetColor(EmuiNode n) { var v = Get(n); return v is uint u ? u : Numeric(v) ? unchecked((uint)((IConvertible)v!).ToInt64(CultureInfo.InvariantCulture)) : 0xFFFFFFFFu; }
            public bool SetBool(EmuiNode n, bool v) => ItemAccess.Set(Item, n.Id, v);
            public bool SetNumber(EmuiNode n, double v) => ItemAccess.Set(Item, n.Id, v);
            public bool SetString(EmuiNode n, string v) => ItemAccess.Set(Item, n.Id, v);
            public bool SetIndex(EmuiNode n, int v) => ItemAccess.Set(Item, n.Id, v);
            public bool SetColor(EmuiNode n, uint v) => ItemAccess.Set(Item, n.Id, v);
            public void Invoke(EmuiNode n) => ItemAccess.Invoke(Item, n.Id);
        }

        /// <summary>virtual_list 셀 하나 (풀에서 재사용).</summary>
        private sealed class CellCtx {
            public RectTransform Root = null!;
            public ItemBind Bind = null!;
            public readonly List<Slot> Slots = new List<Slot>();
            public int Index = -1;
        }

        private void RefreshCell(CellCtx cell) {
            bool was = _pushing;
            _pushing = true;
            try { foreach (var s in cell.Slots) if (s.Push != null && !Guard("Get", s.Push)) return; }
            finally { _pushing = was; }
        }

#if !EMUI_EMBEDDED || EMUI_USE_VIRTUAL_LIST
        /// <summary>템플릿 레이아웃으로 셀 하나를 만듭니다 (위젯은 항목에 바인딩).</summary>
        private CellCtx BuildCell(EmuiNode template, RectTransform parent, float height, string? fallbackLabel) {
            var go = new GameObject("cell", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, height);
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = v.childForceExpandHeight = true;
            var cell = new CellCtx { Root = rt, Bind = new ItemBind(fallbackLabel) };
            var (prevTarget, prevCell) = (_target, _cell);
            _target = cell.Bind; _cell = cell;
            try { BuildLayout(template, rt); }
            finally { _target = prevTarget; _cell = prevCell; }
            return cell;
        }

        /// <summary>
        /// virtual_list: 보이는 만큼의 셀만 만들어 스크롤 위치에 맞춰 재사용합니다 (셀 풀링). 항목 수가 늘어도 GameObject 수는 그대로입니다.
        /// 데이터는 IEmuiListSource(Count, this[i], Changed). 원본이 바뀌거나 스크롤하면 다음 LateUpdate에서 다시 맞춥니다.
        /// </summary>
        private sealed class VirtualListView {
            private readonly DocWindow _owner;
            private readonly EmuiNode _tpl;
            private readonly float _itemH;
            private readonly RectTransform _viewport, _content;
            private readonly List<CellCtx> _pool = new List<CellCtx>();
            private readonly string? _fallbackLabel;
            private ListAccess? _src;
            private int _count = -1, _first = -1;
            private bool _dirty = true;
            private readonly Action _onChanged;
            private readonly GameObject? _empty;

            public VirtualListView(DocWindow owner, RectTransform cell, EmuiNode list, EmuiNode? tpl, float itemH) {
                _owner = owner; _tpl = tpl!; _itemH = itemH;
                _onChanged = () => _dirty = true;
                var (viewport, content, _) = O5Factory.ScrollView(owner._ctx, cell, spacing: 0f);
                _viewport = viewport; _content = content;
                // 셀을 직접 배치하므로 레이아웃 그룹·크기 맞춤을 뗍니다.
                UnityEngine.Object.DestroyImmediate(content.GetComponent<ContentSizeFitter>());
                UnityEngine.Object.DestroyImmediate(content.GetComponent<VerticalLayoutGroup>());
                content.gameObject.AddComponent<VirtualListDriver>().OnLate = Sync;
                if (tpl == null) {
                    var t = O5Factory.ControlText(owner._ctx, viewport, owner._ctx.Theme.FontSizeBody);
                    t.text = $"virtual_list '{list.Id}': template 없음";
                    _empty = t.gameObject;
                    return;
                }
                foreach (var n in Descendants(tpl)) if (n.Type == "label") { _fallbackLabel = n.Id; break; }
            }

            private static IEnumerable<EmuiNode> Descendants(EmuiNode n) {
                foreach (var c in n.Children) { yield return c; foreach (var d in Descendants(c)) yield return d; }
            }

            public int PoolSize => _pool.Count;
            public int ItemCount => _count;

            public void SetSource(object? src) {
                if (_src != null && ReferenceEquals(_src.Target, src)) { _dirty = true; return; }
                _src?.Unsubscribe(_onChanged);
                _src = ListAccess.For(src);
                _src?.Subscribe(_onChanged);
                _dirty = true;
            }

            /// <summary>매 LateUpdate: 스크롤 위치·항목 수가 바뀌었을 때만 셀을 다시 묶습니다 (할당 없음).</summary>
            private void Sync() {
                if (_tpl == null) return;
                // 항목 수는 원본이 바뀌었다고 알릴 때(Changed)와 처음에만 읽습니다 (매 프레임 모드 코드 호출 없음).
                if (_dirty) {
                    int c = 0;
                    var src0 = _src;
                    if (src0 != null && !_owner.Guard("list Count", () => c = src0.Count)) { _src = null; return; }
                    if (c != _count) {
                        _count = c;
                        _content.sizeDelta = new Vector2(_content.sizeDelta.x, c * _itemH);
                    }
                }
                int count = Math.Max(0, _count);
                float offset = Math.Max(0f, _content.anchoredPosition.y);
                int first = Math.Max(0, (int)(offset / _itemH));
                int need = Math.Min(count, (int)Math.Ceiling(Math.Max(_itemH, _viewport.rect.height) / _itemH) + 1);
                while (_pool.Count < need) { _pool.Add(_owner.BuildCell(_tpl, _content, _itemH, _fallbackLabel)); _dirty = true; }
                if (!_dirty && first == _first) return;
                _first = first;
                for (int i = 0; i < _pool.Count; i++) {
                    var cell = _pool[i];
                    int index = first + i;
                    bool show = index < count;
                    if (cell.Root.gameObject.activeSelf != show) cell.Root.gameObject.SetActive(show);
                    if (!show) { cell.Index = -1; continue; }
                    if (cell.Index == index && !_dirty) continue;
                    cell.Index = index;
                    cell.Root.anchoredPosition = new Vector2(0f, -index * _itemH);
                    object? item = null;
                    var src = _src;
                    if (src != null && !_owner.Guard("list item", () => item = src.Item(index))) return;
                    cell.Bind.Item = item;
                    _owner.RefreshCell(cell);
                }
                _dirty = false;
            }

            public void Dispose() { _src?.Unsubscribe(_onChanged); _src = null; }
        }
#endif

        /// <summary>
        /// O5Kit 카드는 제목을 누르면 항상 접히므로, collapsible = false면 제목 클릭과 접기 아이콘을 끄고,
        /// default_open = false면 처음에 한 번 접어 둡니다 (spec/EMUI_FORMAT.md §2: 기본값 collapsible=false, default_open=true).
        /// </summary>
        private static void ConfigureFoldout(RectTransform card, bool collapsible, bool defaultOpen) {
            var trigger = card.Find("Header/TitleTrigger");
            if (trigger == null) return;
            if (!collapsible) {
                var g = trigger.GetComponent<Graphic>();
                if (g != null) g.raycastTarget = false;
                foreach (Transform child in trigger) if (child.name != "TitleText") child.gameObject.SetActive(false);
                return;
            }
            if (!defaultOpen) trigger.GetComponent<OventHandler>()?.OnClick?.Invoke(UnityEngine.EventSystems.PointerEventData.InputButton.Left);
        }

        private void AddTooltip(EmuiNode n, Transform cell) {
            var raw = n.GetString("tooltip");
            int slot = n.IdSlot;
            bool dynamic = _bind.TryGetTooltip(slot, out _);
            if (raw == null && !dynamic) return;
            var fixedText = Text(raw);
            cell.AddToolTip(_ctx, () => _bind.TryGetTooltip(slot, out var f) && f != null ? SafeTip(f) : fixedText);
        }

        private string SafeTip(Func<string> f) {
            try { return f() ?? ""; }
            catch (Exception e) { _fault("tooltip", e); return ""; }
        }

        private void AddSlot(EmuiNode n, GameObject root, O5Object? control, Action? push) =>
            (_cell?.Slots ?? _slots).Add(new Slot { Node = n, Root = root, Control = control, Push = push });

        private static RectOffset Padding(EmuiNode n) {
            var p = n.Get("padding");
            if (p == null || p.Kind != TomlKind.Array || p.Items.Count != 4) return new RectOffset(0, 0, 0, 0);
            return new RectOffset((int)p.Items[0].Integer, (int)p.Items[2].Integer, (int)p.Items[1].Integer, (int)p.Items[3].Integer);
        }

        private static TextAnchor Align(string? a) =>
            a == "center" ? TextAnchor.MiddleCenter : a == "end" ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
    }

    /// <summary>virtual_list가 스크롤 위치를 확인하는 훅 (셀이 붙은 콘텐츠가 활성일 때만 LateUpdate가 돕니다).</summary>
    internal sealed class VirtualListDriver : MonoBehaviour {
        public Action? OnLate;
        private void LateUpdate() { OnLate?.Invoke(); }
    }

    /// <summary>
    /// IEmuiListSource 접근. 같은 Bridge 형식이면 바로 쓰고, source-embedded 모드가 Host에 합류한 경우처럼
    /// 모드 안 사본 형식이면 이름(EMUI.Bridge.IEmuiListSource)으로 찾은 멤버를 씁니다.
    /// </summary>
    internal sealed class ListAccess {
        private readonly IEmuiListSource? _fast;
        private readonly System.Reflection.MethodInfo? _count, _item;
        private readonly System.Reflection.EventInfo? _changed;
        public object Target { get; }

        private ListAccess(object target, IEmuiListSource? fast, System.Reflection.MethodInfo? count, System.Reflection.MethodInfo? item, System.Reflection.EventInfo? changed) {
            Target = target; _fast = fast; _count = count; _item = item; _changed = changed;
        }

        public static ListAccess? For(object? src) {
            if (src == null) return null;
            System.Reflection.MethodInfo? count = null, item = null;
            System.Reflection.EventInfo? changed = null;
            foreach (var i in src.GetType().GetInterfaces()) {
                if (i.FullName == "EMUI.Bridge.IEmuiListSource") { count = i.GetProperty("Count")?.GetGetMethod(); changed = i.GetEvent("Changed"); }
                else if (i.IsGenericType && i.GetGenericTypeDefinition().FullName == "EMUI.Bridge.IEmuiListSource`1") item = i.GetMethod("get_Item");
            }
            if (count == null || item == null) return null;
            return new ListAccess(src, src as IEmuiListSource, count, item, changed);
        }

        public int Count => _fast != null ? _fast.Count : (int)_count!.Invoke(Target, null)!;
        public object? Item(int index) => _item!.Invoke(Target, new object[] { index });

        public void Subscribe(Action a) {
            if (_fast != null) _fast.Changed += a;
            else _changed?.AddEventHandler(Target, a);
        }

        public void Unsubscribe(Action a) {
            try {
                if (_fast != null) _fast.Changed -= a;
                else _changed?.RemoveEventHandler(Target, a);
            } catch { /* 모드가 내려간 경우 */ }
        }
    }

    /// <summary>IEmuiListItem 접근 (ListAccess와 같은 이유로 이름 기반 대체 경로가 있음).</summary>
    internal static class ItemAccess {
        private sealed class Members { public System.Reflection.MethodInfo? Get, Set, Invoke; }
        private static readonly Dictionary<Type, Members?> Cache = new Dictionary<Type, Members?>();

        private static Members? For(object? o) {
            if (o == null) return null;
            var t = o.GetType();
            if (Cache.TryGetValue(t, out var m)) return m;
            m = null;
            foreach (var i in t.GetInterfaces())
                if (i.FullName == "EMUI.Bridge.IEmuiListItem") { m = new Members { Get = i.GetMethod("Get"), Set = i.GetMethod("Set"), Invoke = i.GetMethod("Invoke") }; break; }
            Cache[t] = m;
            return m;
        }

        public static bool IsItem(object? o) => o is IEmuiListItem || For(o) != null;

        public static object? Get(object? o, string id) {
            if (o is IEmuiListItem li) return li.Get(id);
            var m = For(o);
            return m?.Get?.Invoke(o, new object[] { id });
        }

        public static bool Set(object? o, string id, object? value) {
            if (o is IEmuiListItem li) return li.Set(id, value);
            var m = For(o);
            return m?.Set != null && m.Set.Invoke(o, new object?[] { id, value }) is bool ok && ok;
        }

        public static void Invoke(object? o, string id) {
            if (o is IEmuiListItem li) { li.Invoke(id); return; }
            For(o)?.Invoke?.Invoke(o, new object[] { id });
        }
    }

    /// <summary>@color.* 토큰 → O5Theme 색 (spec/EMUI_FORMAT.md §4.1).</summary>
    internal static class ThemeColors {
        public static bool TryGet(O5Theme t, string? value, out Color color) {
            color = default;
            if (string.IsNullOrEmpty(value)) return false;
            if (value!.StartsWith("#", StringComparison.Ordinal)) {
                var h = value.Substring(1);
                if (h.Length == 6) h += "FF";
                if (h.Length == 8 && uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba)) { color = FromRgba(rgba); return true; }
                return false;
            }
            switch (value) {
                case "@color.window_bg": color = t.PanelBG; return true;
                case "@color.topbar_bg": color = t.TopBar; return true;
                case "@color.surface": color = t.CardPanel; return true;
                case "@color.surface_alt": color = t.MenuBG; return true;
                case "@color.control_bg": color = t.ObjectBG; return true;
                case "@color.control_hover": color = t.ButtonHover; return true;
                case "@color.text": color = t.Text; return true;
                case "@color.text_muted": color = t.TextDim; return true;
                case "@color.text_disabled": color = t.TextFaint; return true;
                case "@color.accent": color = t.ObjectActive; return true;
                case "@color.accent_hover": color = t.ObjectActiveBright; return true;
                case "@color.border": color = t.Outline; return true;
                case "@color.success": color = t.MathOk; return true;
                case "@color.warning": color = t.MathWarn; return true;
                case "@color.danger": color = t.SoftRed; return true;
            }
            return false;
        }

        public static Color FromRgba(uint v) =>
            new Color(((v >> 24) & 0xFF) / 255f, ((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f);

        public static uint ToRgba(Color c) {
            uint B(float x) => (uint)Mathf.Clamp(Mathf.RoundToInt(x * 255f), 0, 255);
            return (B(c.r) << 24) | (B(c.g) << 16) | (B(c.b) << 8) | B(c.a);
        }
    }
}
