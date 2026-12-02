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
        private bool _pushing;

        public List<O5Object> Controls { get; } = new List<O5Object>();

        /// <param name="committed">사용자가 값을 확정해 받아들여졌을 때 (auto_persist 저장 예약용).</param>
        /// <param name="popups">색 선택 팝업을 띄울 팝업 레이어 (모든 창 위, 창 바깥까지 표시).</param>
        public DocWindow(O5Context ctx, RectTransform popups, EmuiDocument doc, IEmuiGeneratedWindow w, string language, Action<string, Exception> fault, Action? committed = null) {
            _ctx = ctx; _popups = popups; _doc = doc; _w = w; _lang = language; _fault = fault; _committed = committed;
        }

        public string Text(string? raw) => TextResolver.Resolve(_doc, raw, _lang);

        public void Build(Transform content) {
            if (!Guard("OnDynamicBind", () => _w.DynamicBind(_bind))) return;
            foreach (var n in _doc.Roots) BuildNode(n, content);
            RefreshAll();
        }

        public void Dispose() {
            foreach (var c in Controls) { try { c.Dispose(); } catch { /* 종료 중 파괴된 오브젝트 */ } }
            Controls.Clear();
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

        private void Commit(string what, Func<bool> set) {
            if (_pushing) return;
            bool accepted = false;
            if (!Guard(what, () => accepted = set())) return;
            if (accepted) _committed?.Invoke();
            RefreshAll(); // 거부(롤백)되었으면 이전 값이 다시 표시되고, 받아들였으면 조건이 갱신됩니다.
        }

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
#if !EMUI_EMBEDDED || EMUI_USE_CARD
            if (n.Type == "card") {
                bool toggleable = n.GetBool("toggleable");
                bool active = true;
                if (toggleable) Guard("Get", () => active = _w.GetBool(slot));
                var (cardRect, contentRect) = O5Factory.Card(_ctx, parent, Text(n.GetString("title")), active,
                    toggleable ? v => Commit("SetBool", () => _w.SetBool(slot, v)) : (Action<bool>?)null, null,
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
                    push = () => { var v = _w.GetString(slot); tmp.text = string.IsNullOrEmpty(v) ? fixedText : v; };
                    break;
                }
                case "button":
                    control = O5Factory.Button(_ctx, cell, n.Id, o => { o.Text = label; o.OnClick = () => Commit("Invoke", () => { _w.Invoke(slot); return true; }); });
                    break;
                case "toggle": {
                    var t = O5Factory.Toggle(_ctx, cell, n.Id, o => {
                        o.Text = label;
                        o.DefaultValue = n.GetBool("default");
                        o.OnChanged = v => Commit("SetBool", () => _w.SetBool(slot, v));
                    });
                    control = t;
                    push = () => t.Set(_w.GetBool(slot), false);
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
                        o.OnComplete = v => Commit("SetNumber", () => _w.SetNumber(slot, v));
                    });
                    control = s;
                    push = () => s.Set(_w.GetNumber(slot), false);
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
                        o.OnEndEdit = text => Commit(numeric ? "SetNumber" : "SetString", () => {
                            if (!numeric) return _w.SetString(slot, text ?? "");
#if !EMUI_EMBEDDED || EMUI_USE_MATH_EVAL
                            if (mathEval) {
                                // math_eval: "1+2*PI" 같은 수식 (O5Kit Evaluator). 해석 실패면 롤백.
                                var (r, st) = Evaluator<double>.Evaluate(text ?? "", _w.GetNumber(slot));
                                return st != EvalState.Error && st != EvalState.Same && _w.SetNumber(slot, r);
                            }
#endif
                            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && _w.SetNumber(slot, d);
                        });
                    });
                    control = inp;
                    push = numeric
                        ? (Action)(() => inp.Set(_w.GetNumber(slot).ToString("R", CultureInfo.InvariantCulture), false))
                        : () => inp.Set(_w.GetString(slot), false);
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
                        o.OnChanged = i => Commit("SetIndex", () => _w.SetIndex(slot, i));
                    });
                    control = d;
                    push = () => d.Set(_w.GetIndex(slot), false);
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
                        o.OnChanged = i => Commit("SetIndex", () => _w.SetIndex(slot, i));
                    });
                    control = sg;
                    push = () => sg.Set(_w.GetIndex(slot), false);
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
                        o.OnChanged = v => Commit("SetIndex", () => _w.SetIndex(slot, unchecked((int)(uint)v)));
                    });
                    control = md;
                    push = () => md.Set((EmuiBits)unchecked((uint)_w.GetIndex(slot)), false);
                    break;
                }
#endif
#if !EMUI_EMBEDDED || EMUI_USE_COLOR_PICKER
                case "color_picker": {
                    var cp = O5Factory.ColorPicker(_ctx, cell, n.Id, o => {
                        o.Label = label;
                        o.CanvasRect = _popups; // O5Kit 필수 옵션 (없으면 예외): 창은 내용을 잘라 내므로 팝업은 창 밖 팝업 레이어에 띄움
                        o.OnComplete = c => Commit("SetColor", () => _w.SetColor(slot, ThemeColors.ToRgba(c)));
                    });
                    control = cp;
                    push = () => cp.Set(ThemeColors.FromRgba(_w.GetColor(slot)), false);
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
                    var tmp = O5Factory.ControlText(_ctx, cell, _ctx.Theme.FontSizeBody);
                    tmp.text = $"(virtual_list '{n.Id}'는 Phase 3에서 지원)";
                    break;
                }
            }
            if (control != null) Controls.Add(control);
            var root = selfLayout && control != null ? control.Rect : cell;
            if (selfLayout && control != null) root.gameObject.name = $"{n.Type}:{n.Id}";
            AddTooltip(n, root);
            AddSlot(n, root.gameObject, control, push);
        }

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
            _slots.Add(new Slot { Node = n, Root = root, Control = control, Push = push });

        private static RectOffset Padding(EmuiNode n) {
            var p = n.Get("padding");
            if (p == null || p.Kind != TomlKind.Array || p.Items.Count != 4) return new RectOffset(0, 0, 0, 0);
            return new RectOffset((int)p.Items[0].Integer, (int)p.Items[2].Integer, (int)p.Items[1].Integer, (int)p.Items[3].Integer);
        }

        private static TextAnchor Align(string? a) =>
            a == "center" ? TextAnchor.MiddleCenter : a == "end" ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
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
