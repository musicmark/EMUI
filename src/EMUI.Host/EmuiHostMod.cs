// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Host;
using EMUI.Host.Logic;
using EMUI.Host.Runtime;
using MelonLoader;
using MelonLoader.Utils;
using EMUI.O5Kit.Core;
using EMUI.O5Kit.Factory;
using EMUI.O5Kit.Input;
using UnityEngine;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(EmuiHostMod), "EMUI.Host", EmuiHostMod.HostVersion, "musicmark; O5Kit authors (modlist-org)")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Host {
    /// <summary>
    /// 프로세스당 단일 Host: 런처 바, 창 관리(배치·포커스·ESC·일괄 정렬), .emui 런타임 창 구성,
    /// 창별 예외 격리, 전역 설정, 개발자 모드(프로파일러·핫리로드), modded 로그 표기.
    /// </summary>
    public sealed class EmuiHostMod : MelonMod, IEmuiHostSink {
        public const string HostVersion = "0.2.0";

        private sealed class ModEntry {
            public ModEntry(IEmuiWindowProvider provider) { Provider = provider; }
            public IEmuiWindowProvider Provider { get; }
            public EmuiModDescriptor D => Provider.Descriptor;
            public IEmuiGeneratedWindow? Generated => (Provider as GeneratedWindowProvider)?.Window;
            public bool Compatible => EmuiContract.Satisfies(D.RequiredContract);
            public O5Window? Window;
            public DocWindow? Doc;
            public EmuiDocument? ParsedDoc;
            public string? SourceOverride;           // 핫리로드된 .emui
            public readonly List<O5Object> Controls = new List<O5Object>();
            public string? Fault;                     // 에러 카드 표시 중이면 메시지
        }

        private readonly List<ModEntry> _mods = new List<ModEntry>();
        private readonly List<O5Object> _launcherControls = new List<O5Object>();
        private readonly List<GameObject> _launcherRows = new List<GameObject>();
        private readonly HashSet<string> _activeModules = new HashSet<string>(StringComparer.Ordinal);

        private HostSettings _settings = new HostSettings();
        private string _settingsPath = "";
        private KeyCode _toggleKey = KeyCode.F10;
        private KeyCombo _toggleCombo = null!;

        private O5Context? _ctx;
        private O5WindowManager? _windows;
        private GameObject? _root;
        private O5Window? _launcher, _settingsWin, _profilerWin;
        private readonly List<O5Object> _settingsControls = new List<O5Object>();
        private RectTransform? _listContent;
        private string _search = "";
        private bool _launcherDirty;
        private O5Window? _focused;
        private TMPro.TextMeshProUGUI? _profilerText;

        // 성능 측정
        private bool _perf;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _msSum;
        private int _frames, _skippedTicks;
        private float _nextReport, _openAllAt = -1f;
        private bool _themeTest;

        // 핫리로드
        private FileSystemWatcher? _watcher;
        private readonly ConcurrentQueue<string> _hotQueue = new ConcurrentQueue<string>();
        private float _hotDue = -1f;

        // ================================================================== lifecycle

        public override void OnInitializeMelon() {
            ModdedLogFlag.Emit("EMUI Host", HostVersion);
            var args = Environment.GetCommandLineArgs();
            _perf = args.Any(a => string.Equals(a, "--emui-perf", StringComparison.OrdinalIgnoreCase));
            if (args.Any(a => string.Equals(a, "--emui-open-all", StringComparison.OrdinalIgnoreCase))) _openAllAt = 5f;
            _themeTest = args.Any(a => string.Equals(a, "--emui-theme-test", StringComparison.OrdinalIgnoreCase));

            _settingsPath = Path.Combine(Path.Combine(MelonEnvironment.UserDataDirectory, "EMUI"), "host.json");
            try { _settings = HostSettings.FromJson(File.Exists(_settingsPath) ? File.ReadAllText(_settingsPath) : null); }
            catch (Exception e) { MelonLogger.Warning($"[EMUI] host.json 읽기 실패, 기본값 사용: {e.Message}"); }
            ApplyToggleKey();

            _ctx = new O5Context(config: new O5Config { UIScale = _settings.UiScale }, theme: ThemeFor(_settings.Theme));
            _root = new GameObject("EMUI.Host");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _windows = O5WindowManager.Create(_ctx, _root.transform, "EMUI.Windows");
            CreateLauncher();

            if (!EmuiRegistry.AttachHost(this, HostVersion)) {
                MelonLogger.Error($"[EMUI] Another EMUI Host ({EmuiRegistry.HostVersion}) is already attached. This copy stays idle.");
                return;
            }
            if (_settings.DeveloperMode) SetDeveloperMode(true);
            MelonLogger.Msg($"[EMUI] Host {HostVersion} ready (Bridge contract {EmuiContract.Version}). Toggle: {_toggleCombo}");
        }

        public override void OnDeinitializeMelon() {
            EmuiRegistry.DetachHost(this);
            StopWatcher();
            // 게임 종료 중에는 Unity 오브젝트가 먼저 파괴될 수 있어 단계별로 격리합니다 (Phase 0에서 확인).
            foreach (var m in _mods) SafeCleanup(() => CloseWindow(m));
            foreach (var c in _launcherControls.Concat(_settingsControls)) SafeCleanup(c.Dispose);
            SafeCleanup(() => _windows?.Dispose());
            SafeCleanup(() => _ctx?.Dispose());
            SafeCleanup(() => { if (_root) UnityEngine.Object.Destroy(_root); });
        }

        private static void SafeCleanup(Action step) {
            try { step(); }
            catch (Exception e) { MelonLogger.Msg($"[EMUI] cleanup skipped ({e.GetType().Name}); objects already destroyed by shutdown."); }
        }

        // ================================================================== registry

        public void OnRegistered(IEmuiWindowProvider provider) {
            var e = new ModEntry(provider);
            _mods.Add(e);
            _launcherDirty = true;
            var d = provider.Descriptor;
            if (!e.Compatible) {
                MelonLogger.Warning($"[EMUI] '{d.ModId}' requires EMUI contract {d.RequiredContract}, installed {EmuiContract.Version}. EMUI update needed.");
                return;
            }
            // 지연 모듈 활성화: 처음 선언한 모드가 등록될 때만 켭니다 (hub-linked).
            var newly = d.Features.Where(f => _activeModules.Add(f)).ToList();
            MelonLogger.Msg($"[EMUI] Registered '{d.ModId}' ({d.DisplayName}){(e.Generated != null ? " [.emui]" : "")}" +
                            (newly.Count > 0 ? $"; modules activated: {string.Join(", ", newly)}" : ""));
        }

        public void OnUnregistered(IEmuiWindowProvider provider) {
            int i = _mods.FindIndex(m => ReferenceEquals(m.Provider, provider));
            if (i < 0) return;
            CloseWindow(_mods[i]);
            _mods.RemoveAt(i);
            _launcherDirty = true;
            MelonLogger.Msg($"[EMUI] Unregistered '{provider.Descriptor.ModId}'");
        }

        // ================================================================== frame loop

        public override void OnUpdate() {
            if (_ctx == null || _windows == null) return;
            if (_perf || _settings.DeveloperMode) _sw.Restart();

            if (IsTogglePressed()) ToggleLauncher();
            if (O5Input.GetKeyDown(KeyCode.Escape) && _focused != null && !_focused.IsDisposed && _focused.Rect.gameObject.activeInHierarchy) CloseFocused();
            if (O5Input.GetMouseButtonDown(0) || O5Input.GetMouseButtonDown(1)) FocusUnderPointer();
            if (_openAllAt >= 0f && Time.unscaledTime >= _openAllAt) OpenAllForTest();
            if (_hotDue >= 0f && Time.unscaledTime >= _hotDue) ProcessHotReload();
            if (_launcherDirty) RebuildLauncherList();

            // 이벤트 기반: 열린 EMUI 창이 하나도 없으면 컨트롤 틱을 건너뜁니다 (Host 전역 옵션).
            if (!_settings.EventDrivenTick || AnyWindowOpen()) {
                O5Object.TickAll();
                _ctx.Shapes.Tick(_windows.Canvas.Canvas.scaleFactor);
                _ctx.Tooltip.Tick();
            } else {
                _skippedTicks++;
            }

            if (_perf || _settings.DeveloperMode) {
                _sw.Stop();
                _msSum += _sw.Elapsed.TotalMilliseconds;
                _frames++;
                if (Time.unscaledTime >= _nextReport) Report();
            }
        }

        private bool AnyWindowOpen() =>
            (_launcher != null && _launcher.Rect.gameObject.activeSelf)
            || (_settingsWin != null && !_settingsWin.IsDisposed)
            || (_profilerWin != null && !_profilerWin.IsDisposed)
            || _mods.Any(m => m.Window != null);

        private int OpenWindowCount() =>
            (_launcher != null && _launcher.Rect.gameObject.activeSelf ? 1 : 0)
            + (_settingsWin != null && !_settingsWin.IsDisposed ? 1 : 0)
            + (_profilerWin != null && !_profilerWin.IsDisposed ? 1 : 0)
            + _mods.Count(m => m.Window != null);

        private void Report() {
            double avg = _msSum / Math.Max(1, _frames);
            int open = OpenWindowCount();
            if (_perf)
                MelonLogger.Msg($"[EMUI][perf] windows={open} frames={_frames} avgUpdateMs={avg:F4} skippedTicks={_skippedTicks}");
            if (_profilerText != null) {
                var sb = new StringBuilder();
                sb.AppendLine($"열린 창: {open}   프레임당 EMUI 시간: {avg:F4} ms   틱 생략 프레임: {_skippedTicks}/{_frames}");
                sb.AppendLine($"활성 모듈: {(_activeModules.Count == 0 ? "-" : string.Join(", ", _activeModules.OrderBy(x => x)))}");
                foreach (var m in _mods.Where(m => m.Window != null))
                    sb.AppendLine($"· {m.D.DisplayName}: GameObject {m.Window!.Rect.GetComponentsInChildren<Transform>(true).Length}개, 컨트롤 {m.Controls.Count + (m.Doc?.Controls.Count ?? 0)}개{(m.Fault != null ? " (오류)" : "")}");
                _profilerText.text = sb.ToString();
            }
            _msSum = 0; _frames = 0; _skippedTicks = 0;
            _nextReport = Time.unscaledTime + (_perf ? 10f : 1f);
        }

        // ================================================================== input

        private void ApplyToggleKey() {
            if (!KeyCombo.TryParse(_settings.ToggleKey, out var combo) || !Enum.TryParse(combo.Key, true, out KeyCode key)) {
                KeyCombo.TryParse("Ctrl+Shift+F10", out combo);
                key = KeyCode.F10;
                _settings.ToggleKey = combo.ToString();
            }
            _toggleCombo = combo;
            _toggleKey = key;
        }

        private bool IsTogglePressed() {
            if (!O5Input.GetKeyDown(_toggleKey)) return false;
            bool ctrl = O5Input.GetKey(KeyCode.LeftControl) || O5Input.GetKey(KeyCode.RightControl);
            bool shift = O5Input.GetKey(KeyCode.LeftShift) || O5Input.GetKey(KeyCode.RightShift);
            bool alt = O5Input.GetKey(KeyCode.LeftAlt) || O5Input.GetKey(KeyCode.RightAlt);
            return ctrl == _toggleCombo.Ctrl && shift == _toggleCombo.Shift && alt == _toggleCombo.Alt;
        }

        /// <summary>
        /// 클릭한 위치의 맨 위 EMUI 창을 앞으로 가져오고 ESC 대상으로 지정합니다.
        /// O5Kit의 Focused 이벤트는 창 배경을 눌렀을 때만 오므로(컨트롤·제목줄 클릭은 컨트롤이 소비),
        /// 형제 순서와 화면 좌표로 직접 판정합니다. 창 밖을 누르면 포커스를 해제합니다.
        /// </summary>
        private void FocusUnderPointer() {
            var p = O5Input.MousePosition;
            O5Window? top = null;
            int topIndex = -1;
            foreach (var w in AllWindows()) {
                if (!w.Rect.gameObject.activeInHierarchy || !RectTransformUtility.RectangleContainsScreenPoint(w.Rect, p, null)) continue;
                int idx = w.Rect.GetSiblingIndex();
                if (idx > topIndex) { topIndex = idx; top = w; }
            }
            _focused = top;
            if (top != null && topIndex < top.Rect.parent.childCount - 1) top.BringToFront();
        }

        private IEnumerable<O5Window> AllWindows() {
            if (_launcher != null && !_launcher.IsDisposed) yield return _launcher;
            if (_settingsWin != null && !_settingsWin.IsDisposed) yield return _settingsWin;
            if (_profilerWin != null && !_profilerWin.IsDisposed) yield return _profilerWin;
            foreach (var m in _mods) if (m.Window != null) yield return m.Window;
        }

        private void CloseFocused() {
            var f = _focused!;
            _focused = null;
            if (f == _launcher) { f.Rect.gameObject.SetActive(false); return; }
            if (f == _settingsWin) { CloseSettings(); return; }
            if (f == _profilerWin) { SetDeveloperMode(false); return; }
            var m = _mods.FirstOrDefault(x => x.Window == f);
            if (m != null) CloseWindow(m);
        }

        // ================================================================== windows

        private Vector2 CanvasSize() => ((RectTransform)_windows!.Canvas.Root.transform).rect.size;

        private O5Window CreateWindow(string id, string title, Vector2 size, Vector2 minSize, bool subCanvas, Color? panel = null) {
            var cs = CanvasSize();
            var existing = AllWindows().Where(w => w.Rect.gameObject.activeSelf)
                .Select(w => new WinRect(w.Rect.anchoredPosition.x, w.Rect.anchoredPosition.y, w.Rect.rect.width, w.Rect.rect.height)).ToList();
            var place = WindowPlacement.PlaceNew(size.x, size.y, existing, cs.x, cs.y);
            var win = _windows!.Create(new O5WindowOptions {
                Id = id, Title = title, Size = size, MinSize = minSize, Resizable = true,
                Position = new Vector2(place.X, place.Y), PanelColor = panel,
            });
            // 창별 중첩 Canvas(subCanvas 힌트)는 적용하지 않습니다: 정렬 재정의 없이 창마다 GraphicRaycaster를 두면
            // 창 사이의 클릭 판정 순서가 깨져 뒤 창이 클릭을 받습니다 (Phase 2 수동 테스트에서 확인).
            // 정렬 순서를 직접 관리하는 방식은 툴팁·드롭다운 목록 위치 검증과 함께 Phase 3에서 다시 도입합니다.
            _ = subCanvas;
            win.Focused += w => _focused = w;
            _focused = win;
            win.BringToFront();
            return win;
        }

        private void ToggleWindow(ModEntry e) {
            if (e.Window != null) { CloseWindow(e); return; }
            if (!e.Compatible || _ctx == null) return;
            var d = e.D;
            Color? panel = null;
            if (e.Generated != null) {
                var bag = new DiagnosticBag(d.ModId + ".emui");
                e.ParsedDoc = EmuiDocument.Load(e.SourceOverride ?? e.Generated.Source, d.ModId + ".emui", bag);
                if (bag.HasErrors) {
                    e.Fault = ".emui 오류:\n" + string.Join("\n", bag.Items.Where(x => x.Severity == EmuiSeverity.Error).Take(5));
                } else if (e.ParsedDoc.Window.TryGetValue("bg", out var bg) && ThemeColors.TryGet(_ctx.Theme, bg.Value.String, out var c)) {
                    panel = c;
                }
            }
            var title = e.ParsedDoc != null && e.ParsedDoc.Window.TryGetValue("title", out var te) ? new DocTitle(e.ParsedDoc, _settings.Language).Get(te.Value.String) : d.DisplayName;
            e.Window = CreateWindow("emui.mod." + d.ModId, title, new Vector2(d.Width, d.Height), new Vector2(240f, 160f), d.Hints.SubCanvasPerWindow, panel);
            e.Window.CloseRequested += _ => CloseWindow(e);
            BuildContent(e);
            _launcherDirty = true;
        }

        private void BuildContent(ModEntry e) {
            var (_, content, _) = O5Factory.ScrollView(_ctx!, e.Window!.Content, spacing: 6f);
            if (e.Fault != null) { BuildErrorCard(e, content); return; }
            try {
                if (e.Generated != null) {
                    e.Doc = new DocWindow(_ctx!, e.ParsedDoc!, e.Generated, _settings.Language, (what, ex) => OnFault(e, what, ex));
                    e.Doc.Build(content);
                } else {
                    e.Provider.Build(new O5WindowBuilder(_ctx!, content, e.D.ModId, e.Controls, (what, ex) => OnFault(e, what, ex)));
                }
            } catch (Exception ex) {
                OnFault(e, "Build", ex);
            }
        }

        /// <summary>모드 예외: 해당 창만 에러 카드로 바꾸고 Host·다른 창은 그대로 둡니다.</summary>
        private void OnFault(ModEntry e, string what, Exception ex) {
            MelonLogger.Error($"[EMUI] '{e.D.ModId}' {what} threw: {ex}");
            if (e.Fault != null) return;
            e.Fault = $"{what}: {ex.GetType().Name}: {ex.Message}";
            // 콜백 스택 안에서 컨트롤을 파괴하지 않도록 다음 프레임에 재구성합니다.
            MelonCoroutines.Start(RebuildNextFrame(e));
        }

        private System.Collections.IEnumerator RebuildNextFrame(ModEntry e) {
            yield return null;
            if (e.Window == null) yield break;
            var pos = e.Window.Rect.anchoredPosition;
            var size = e.Window.Rect.sizeDelta;
            DisposeContent(e);
            foreach (Transform child in e.Window.Content) UnityEngine.Object.Destroy(child.gameObject);
            BuildContent(e);
            e.Window.Rect.anchoredPosition = pos;
            e.Window.Rect.sizeDelta = size;
            _launcherDirty = true;
        }

        private void BuildErrorCard(ModEntry e, Transform content) {
            var row = O5Factory.Row(_ctx!, content, 120f);
            var text = O5Factory.ControlText(_ctx!, row, _ctx!.Theme.FontSizeBody);
            text.text = $"⚠ 이 창에서 오류가 발생했습니다.\n{e.Fault}\n(전체 스택은 MelonLoader 로그 참조)";
            text.color = _ctx.Theme.SoftRed;
            e.Controls.Add(O5Factory.Button(_ctx, O5Factory.Row(_ctx, content), "emui_retry", o => {
                o.Text = "다시 시도";
                o.OnClick = () => { e.Fault = null; MelonCoroutines.Start(RebuildNextFrame(e)); };
            }));
            e.Controls.Add(O5Factory.Button(_ctx, O5Factory.Row(_ctx, content), "emui_copy", o => {
                o.Text = "오류 복사";
                o.OnClick = () => GUIUtility.systemCopyBuffer = $"[EMUI] {e.D.ModId}: {e.Fault}";
            }));
        }

        private void DisposeContent(ModEntry e) {
            e.Doc?.Dispose();
            e.Doc = null;
            foreach (var c in e.Controls) { try { c.Dispose(); } catch { /* ignore */ } }
            e.Controls.Clear();
        }

        /// <param name="notify">false면 모드의 OnClosed를 부르지 않습니다 (테마 변경처럼 Host가 창을 다시 만들 때).</param>
        private void CloseWindow(ModEntry e, bool notify = true) {
            if (e.Window == null) return;
            var win = e.Window;
            e.Window = null;
            if (_focused == win) _focused = null;
            DisposeContent(e);
            _windows?.Destroy(win);
            if (notify) {
                try { e.Provider.OnClosed(); }
                catch (Exception ex) { MelonLogger.Error($"[EMUI] '{e.D.ModId}' OnClosed threw: {ex}"); }
            }
            e.Fault = null;
            _launcherDirty = true;
        }

        private void OpenAllForTest() {
            _openAllAt = -1f;
            if (_launcher != null && !_launcher.Rect.gameObject.activeSelf) ToggleLauncher();
            foreach (var m in _mods.ToArray()) if (m.Compatible && m.Window == null) ToggleWindow(m);
            MelonLogger.Msg($"[EMUI] --emui-open-all: opened launcher + {_mods.Count(m => m.Window != null)} mod windows");
            if (_themeTest) { OpenSettings(); MelonCoroutines.Start(ThemeTest()); }
        }

        // ================================================================== launcher

        private void CreateLauncher() {
            var ctx = _ctx!;
            _launcher = _windows!.Create(new O5WindowOptions {
                Id = "emui.launcher", Title = "EMUI", Size = new Vector2(360f, 440f), MinSize = new Vector2(280f, 240f), Resizable = true,
            });
            _launcher.CloseRequested += w => w.Rect.gameObject.SetActive(false);
            _launcher.Focused += w => _focused = w;
            _launcher.Rect.gameObject.SetActive(false);

            var (_, content, _) = O5Factory.ScrollView(ctx, _launcher.Content, spacing: 6f);
            _launcherControls.Add(O5Factory.Input(ctx, O5Factory.Row(ctx, content), "emui_search", o => {
                o.Placeholder = "모드 검색"; o.Value = _search;
                o.OnChanged = s => { _search = s ?? ""; _launcherDirty = true; };
            }));
            var batch = HRow(content);
            AddSmallButton(batch, "모두 닫기", () => { foreach (var m in _mods.ToArray()) CloseWindow(m); });
            AddSmallButton(batch, "계단식", ArrangeCascade);
            AddSmallButton(batch, "바둑판", ArrangeTile);
            var batch2 = HRow(content);
            AddSmallButton(batch2, "위치 초기화", ResetPositions);
            AddSmallButton(batch2, "설정", OpenSettings);

            var listHolder = new GameObject("list", typeof(RectTransform));
            listHolder.transform.SetParent(content, false);
            var v = listHolder.AddComponent<VerticalLayoutGroup>();
            v.spacing = 4f; v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            listHolder.AddComponent<LayoutElement>().flexibleWidth = 1f;
            _listContent = (RectTransform)listHolder.transform;
        }

        private RectTransform HRow(Transform parent) {
            var row = O5Factory.Row(_ctx!, parent);
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 4f; h.childControlWidth = h.childControlHeight = true; h.childForceExpandWidth = true; h.childForceExpandHeight = true;
            return row;
        }

        private EMUI.O5Kit.Control.O5Button AddSmallButton(Transform row, string text, Action onClick, float? width = null) {
            var b = O5Factory.Button(_ctx!, row, "emui_btn_" + text, o => { o.Text = text; o.OnClick = onClick; });
            var le = b.Rect.GetComponent<LayoutElement>() ?? b.Rect.gameObject.AddComponent<LayoutElement>();
            if (width is float w) { le.preferredWidth = w; le.flexibleWidth = 0f; } else le.flexibleWidth = 1f;
            _launcherControls.Add(b);
            return b;
        }

        private void ToggleLauncher() {
            if (_launcher == null) return;
            var go = _launcher.Rect.gameObject;
            go.SetActive(!go.activeSelf);
            if (go.activeSelf) { _launcher.BringToFront(); _focused = _launcher; }
        }

        private void RebuildLauncherList() {
            _launcherDirty = false;
            if (_ctx == null || _listContent == null) return;
            foreach (var r in _launcherRows) if (r) UnityEngine.Object.Destroy(r);
            _launcherRows.Clear();
            var visible = _mods
                .Where(m => _search.Length == 0 || m.D.DisplayName.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0 || m.D.ModId.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(m => _settings.Pinned.Contains(m.D.ModId))
                .ThenBy(m => m.D.DisplayName, StringComparer.CurrentCultureIgnoreCase);
            foreach (var entry in visible) {
                var e = entry;
                var row = HRow(_listContent);
                _launcherRows.Add(row.gameObject);
                bool pinned = _settings.Pinned.Contains(e.D.ModId);
                AddSmallButton(row, pinned ? "★" : "☆", () => TogglePin(e.D.ModId), 40f);
                string badge = !e.Compatible ? $"  (EMUI 업데이트 필요: {e.D.RequiredContract})" : e.Fault != null ? "  ⚠" : e.Window != null ? "  ●" : "";
                AddSmallButton(row, e.D.DisplayName + badge, () => { if (e.Compatible) ToggleWindow(e); });
            }
        }

        private void TogglePin(string modId) {
            if (!_settings.Pinned.Remove(modId)) _settings.Pinned.Add(modId);
            SaveSettings();
            _launcherDirty = true;
        }

        private List<O5Window> ArrangeTargets() => AllWindows().Where(w => w.Rect.gameObject.activeSelf).ToList();

        private void ArrangeCascade() {
            var wins = ArrangeTargets();
            var cs = CanvasSize();
            var rects = WindowPlacement.Cascade(wins.Select(ToRect).ToList(), cs.x, cs.y);
            for (int i = 0; i < wins.Count; i++) { Apply(wins[i], rects[i]); wins[i].BringToFront(); }
        }

        private void ArrangeTile() {
            var wins = ArrangeTargets();
            var cs = CanvasSize();
            var rects = WindowPlacement.Tile(wins.Select(ToRect).ToList(), wins.Select(w => (w.Options.MinSize.x, w.Options.MinSize.y)).ToList(), cs.x, cs.y);
            for (int i = 0; i < wins.Count; i++) Apply(wins[i], rects[i]);
        }

        private void ResetPositions() {
            var cs = CanvasSize();
            var placed = new List<WinRect>();
            foreach (var w in ArrangeTargets()) {
                var r = WindowPlacement.PlaceNew(w.Options.Size.x, w.Options.Size.y, placed, cs.x, cs.y);
                Apply(w, r);
                placed.Add(r);
            }
        }

        private static WinRect ToRect(O5Window w) => new WinRect(w.Rect.anchoredPosition.x, w.Rect.anchoredPosition.y, w.Rect.rect.width, w.Rect.rect.height);
        private static void Apply(O5Window w, WinRect r) { w.Rect.sizeDelta = new Vector2(r.W, r.H); w.Rect.anchoredPosition = new Vector2(r.X, r.Y); }

        // ================================================================== settings

        private void OpenSettings() {
            if (_settingsWin != null && !_settingsWin.IsDisposed) { _settingsWin.BringToFront(); return; }
            var ctx = _ctx!;
            _settingsWin = CreateWindow("emui.settings", "EMUI 설정", new Vector2(420f, 460f), new Vector2(320f, 300f), true);
            _settingsWin.CloseRequested += _ => CloseSettings();
            var (_, c, _) = O5Factory.ScrollView(ctx, _settingsWin.Content, spacing: 6f);

            _settingsControls.Add(O5Factory.Slider(ctx, O5Factory.Row(ctx, c), "emui_scale", o => {
                o.Label = "UI 배율"; o.Min = HostSettings.MinScale; o.Max = HostSettings.MaxScale; o.Value = _settings.UiScale; o.DefaultValue = 1.0; o.Format = "F2"; o.DragStep = 0.05;
                o.OnComplete = v => { _settings.UiScale = (float)v; _windows!.Canvas.ApplyScale(_settings.UiScale); SaveSettings(); };
            }));
            // Segmented는 자체 LayoutElement로 크기를 정하므로 레이아웃 그룹(c)에 직접 넣습니다 (Row 안에 넣으면 기본 정사각형 크기로 찌그러짐).
            _settingsControls.Add(O5Factory.Segmented<string>(ctx, c, "emui_theme", o => {
                o.Values = HostSettings.Themes; o.Value = _settings.Theme; o.DefaultValue = "dark";
                o.Display = t => t == "dark" ? "다크" : t == "light" ? "라이트" : "Overlayer";
                o.OnChanged = t => {
                    _settings.Theme = t; ctx.SetTheme(ThemeFor(t)); SaveSettings();
                    // 컨트롤 콜백 안에서 이 Segmented를 파괴하지 않도록 다음 프레임에 창을 다시 만듭니다.
                    MelonCoroutines.Start(RethemeNextFrame());
                };
            }));
            var langs = new List<string> { "auto" };
            foreach (var m in _mods) if (m.ParsedDoc != null) foreach (var l in m.ParsedDoc.Languages) if (!langs.Contains(l)) langs.Add(l);
            foreach (var l in new[] { "en", "ko" }) if (!langs.Contains(l)) langs.Add(l);
            if (!langs.Contains(_settings.Language)) langs.Add(_settings.Language);
            _settingsControls.Add(O5Factory.DropDown<string>(ctx, O5Factory.Row(ctx, c), "emui_lang", o => {
                o.Values = langs; o.Value = _settings.Language; o.DefaultValue = "auto";
                o.Display = l => l == "auto" ? "언어: 자동 (문서 기본값)" : "언어: " + l;
                o.OnChanged = l => { _settings.Language = l; SaveSettings(); ReopenDocWindows(); };
            }));
            _settingsControls.Add(O5Factory.Input(ctx, O5Factory.Row(ctx, c), "emui_hotkey", o => {
                o.Value = _settings.ToggleKey; o.Placeholder = "런처 단축키 (예: Ctrl+Shift+F10)";
                o.OnEndEdit = s => {
                    if (KeyCombo.TryParse(s ?? "", out var kc) && Enum.TryParse(kc.Key, true, out KeyCode _)) { _settings.ToggleKey = kc.ToString(); ApplyToggleKey(); SaveSettings(); }
                    else MelonLogger.Warning($"[EMUI] 단축키 '{s}'를 해석할 수 없습니다. 예: Ctrl+Shift+F10");
                };
            }));
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, c), "emui_tick", o => {
                o.Text = "유휴 시 틱 생략 (열린 창이 없을 때)"; o.Value = _settings.EventDrivenTick; o.DefaultValue = true;
                o.OnChanged = v => { _settings.EventDrivenTick = v; SaveSettings(); };
            }));
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, c), "emui_dev", o => {
                o.Text = "개발자 모드 (프로파일러 · 핫리로드)"; o.Value = _settings.DeveloperMode; o.DefaultValue = false;
                o.OnChanged = SetDeveloperMode;
            }));
        }

        private void CloseSettings() {
            foreach (var s in _settingsControls) { try { s.Dispose(); } catch { /* ignore */ } }
            _settingsControls.Clear();
            if (_settingsWin != null && !_settingsWin.IsDisposed) _windows?.Destroy(_settingsWin);
            _settingsWin = null;
        }

        private void SaveSettings() {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
                File.WriteAllText(_settingsPath, _settings.ToJson());
            } catch (Exception e) {
                MelonLogger.Warning($"[EMUI] host.json 저장 실패: {e.Message}");
            }
        }

        private void ReopenDocWindows() {
            foreach (var m in _mods.Where(m => m.Window != null && m.Generated != null).ToList()) {
                var pos = m.Window!.Rect.anchoredPosition;
                CloseWindow(m);
                ToggleWindow(m);
                if (m.Window != null) m.Window.Rect.anchoredPosition = pos;
            }
        }

        /// <summary>
        /// O5Kit의 SetTheme은 버튼·슬라이더 같은 컨트롤만 다시 칠하고, 창 배경·제목줄·텍스트·카드·구분선은 만들 때의 색을 유지합니다.
        /// 그래서 테마를 바꾸면 열린 EMUI 창을 모두 같은 위치·크기·쌓임 순서로 다시 만듭니다.
        /// </summary>
        private System.Collections.IEnumerator RethemeNextFrame() {
            yield return null;
            if (_ctx == null || _windows == null) yield break;
            var stack = AllWindows().Where(w => w.Rect.gameObject.activeSelf)
                .OrderBy(w => w.Rect.GetSiblingIndex()).Select(KeyOf).Where(k => k != null).ToList();
            var focusKey = _focused != null && !_focused.IsDisposed ? KeyOf(_focused) : null;

            foreach (var m in _mods.Where(m => m.Window != null).ToList()) {
                var (pos, size) = (m.Window!.Rect.anchoredPosition, m.Window.Rect.sizeDelta);
                var fault = m.Fault;
                CloseWindow(m, notify: false);
                m.Fault = fault;
                ToggleWindow(m);
                Restore(m.Window, pos, size);
            }
            if (_launcher != null) {
                bool active = !_launcher.IsDisposed && _launcher.Rect.gameObject.activeSelf;
                var (pos, size) = (_launcher.Rect.anchoredPosition, _launcher.Rect.sizeDelta);
                foreach (var c in _launcherControls) SafeCleanup(c.Dispose);
                _launcherControls.Clear();
                _launcherRows.Clear();
                if (!_launcher.IsDisposed) _windows.Destroy(_launcher);
                CreateLauncher();
                Restore(_launcher, pos, size);
                _launcher!.Rect.gameObject.SetActive(active);
                _launcherDirty = true;
            }
            if (_settingsWin != null && !_settingsWin.IsDisposed) {
                var (pos, size) = (_settingsWin.Rect.anchoredPosition, _settingsWin.Rect.sizeDelta);
                CloseSettings();
                OpenSettings();
                Restore(_settingsWin, pos, size);
            }
            if (_profilerWin != null && !_profilerWin.IsDisposed) {
                var (pos, size) = (_profilerWin.Rect.anchoredPosition, _profilerWin.Rect.sizeDelta);
                _windows.Destroy(_profilerWin);
                CreateProfilerWindow();
                Restore(_profilerWin, pos, size);
            }

            foreach (var k in stack) WindowOf(k!)?.BringToFront();
            _focused = focusKey != null ? WindowOf(focusKey) : null;
        }

        /// <summary>--emui-theme-test: 창을 연 채로 테마를 바꿔 창 배경색이 새 테마를 따르는지 로그로 확인합니다 (설정은 저장하지 않음).</summary>
        private System.Collections.IEnumerator ThemeTest() {
            var original = _settings.Theme;
            foreach (var t in new[] { "light", "overlayer", original }) {
                float until = Time.unscaledTime + 2f;
                while (Time.unscaledTime < until) yield return null;
                _ctx!.SetTheme(ThemeFor(t));
                MelonCoroutines.Start(RethemeNextFrame());
                yield return null; yield return null;
                var expected = _ctx.Theme.PanelBG;
                var wins = AllWindows().Where(w => w.Rect.gameObject.activeSelf).ToList();
                int ok = wins.Count(w => w.Rect.GetComponent<Image>() is Image img && (img.color == expected || w.Options.PanelColor != null));
                MelonLogger.Msg($"[EMUI][theme-test] {t}: windows={wins.Count} panelMatches={ok} focused={(_focused != null ? KeyOf(_focused) : "none")}");
            }
        }

        private static void Restore(O5Window? w, Vector2 pos, Vector2 size) {
            if (w == null) return;
            w.Rect.anchoredPosition = pos;
            w.Rect.sizeDelta = size;
        }

        private string? KeyOf(O5Window w) =>
            w == _launcher ? "launcher" : w == _settingsWin ? "settings" : w == _profilerWin ? "profiler"
            : _mods.FirstOrDefault(m => m.Window == w) is ModEntry e ? "mod:" + e.D.ModId : null;

        private O5Window? WindowOf(string key) =>
            key == "launcher" ? _launcher : key == "settings" ? _settingsWin : key == "profiler" ? _profilerWin
            : _mods.FirstOrDefault(m => "mod:" + m.D.ModId == key)?.Window;

        private static O5Theme ThemeFor(string name) => name == "light" ? O5Theme.Light : name == "overlayer" ? O5Theme.Overlayer : O5Theme.Dark;

        // ================================================================== developer mode

        private void SetDeveloperMode(bool on) {
            _settings.DeveloperMode = on;
            SaveSettings();
            if (on) {
                if (_profilerWin == null || _profilerWin.IsDisposed) CreateProfilerWindow();
                StartWatcher();
            } else {
                _profilerText = null;
                if (_profilerWin != null && !_profilerWin.IsDisposed) _windows?.Destroy(_profilerWin);
                _profilerWin = null;
                StopWatcher();
            }
        }

        private void CreateProfilerWindow() {
            _profilerWin = CreateWindow("emui.profiler", "EMUI 프로파일러", new Vector2(460f, 220f), new Vector2(300f, 140f), true);
            _profilerWin.CloseRequested += _ => SetDeveloperMode(false);
            var row = O5Factory.Row(_ctx!, _profilerWin.Content, 180f);
            _profilerText = O5Factory.ControlText(_ctx!, row, _ctx!.Theme.FontSizeBody * 0.9f);
            _profilerText.text = "측정 중...";
        }

        private string HotReloadDir => Path.Combine(Path.Combine(MelonEnvironment.UserDataDirectory, "EMUI"), "HotReload");

        private void StartWatcher() {
            if (_watcher != null) return;
            try {
                Directory.CreateDirectory(HotReloadDir);
                _watcher = new FileSystemWatcher(HotReloadDir, "*.emui") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                FileSystemEventHandler h = (_, e) => _hotQueue.Enqueue(e.FullPath);
                _watcher.Changed += h;
                _watcher.Created += h;
                _watcher.Renamed += (_, e) => _hotQueue.Enqueue(e.FullPath);
                _watcher.EnableRaisingEvents = true;
                MelonLogger.Msg($"[EMUI] Hot reload: {HotReloadDir}/<ModId>.emui 파일을 감시합니다.");
            } catch (Exception e) {
                MelonLogger.Warning($"[EMUI] Hot reload 감시 시작 실패: {e.Message}");
                _watcher = null;
            }
        }

        private void StopWatcher() {
            if (_watcher == null) return;
            try { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); } catch { /* ignore */ }
            _watcher = null;
        }

        public override void OnLateUpdate() {
            // 파일 이벤트는 저장 중 여러 번 오므로 0.3초 디바운스 후 메인 스레드에서 처리합니다.
            if (!_hotQueue.IsEmpty && _hotDue < 0f) _hotDue = Time.unscaledTime + 0.3f;
        }

        private void ProcessHotReload() {
            _hotDue = -1f;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (_hotQueue.TryDequeue(out var p)) paths.Add(p);
            foreach (var path in paths) {
                var modId = Path.GetFileNameWithoutExtension(path);
                var e = _mods.FirstOrDefault(m => m.D.ModId == modId && m.Generated != null);
                if (e == null) { MelonLogger.Warning($"[EMUI] Hot reload: '{modId}'에 해당하는 .emui 창이 없습니다."); continue; }
                string text;
                try { text = File.ReadAllText(path, Encoding.UTF8); } catch (Exception ex) { MelonLogger.Warning($"[EMUI] Hot reload 읽기 실패: {ex.Message}"); continue; }
                var bag = new DiagnosticBag(path);
                var next = EmuiDocument.Load(text, path, bag);
                foreach (var d in bag.Items.Where(d => d.Severity != EmuiSeverity.Info)) MelonLogger.Warning("[EMUI] " + d);
                if (bag.HasErrors) continue;
                var current = EmuiDocument.Load(e.SourceOverride ?? e.Generated!.Source, null, new DiagnosticBag(null));
                var reason = HotReloadCompat.Check(current, next);
                if (reason != null) { MelonLogger.Warning($"[EMUI] Hot reload 거부 ('{modId}'): {reason} → 리빌드 필요"); continue; }
                e.SourceOverride = text;
                if (e.Window != null) {
                    var pos = e.Window.Rect.anchoredPosition;
                    CloseWindow(e);
                    ToggleWindow(e);
                    if (e.Window != null) e.Window.Rect.anchoredPosition = pos;
                }
                MelonLogger.Msg($"[EMUI] Hot reloaded '{modId}'.");
            }
        }

        // ------------------------------------------------------------------

        private readonly struct DocTitle {
            private readonly EmuiDocument _doc;
            private readonly string _lang;
            public DocTitle(EmuiDocument doc, string lang) { _doc = doc; _lang = lang; }
            public string Get(string raw) => TextResolver.Resolve(_doc, raw, _lang);
        }
    }
}
