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
using EMUI.Host.Systems;
using HarmonyLib;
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
        public const string HostVersion = "0.4.0";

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
            public bool Hidden;                       // 최소화 또는 unmount_on_close = false로 닫힘 (마운트 유지)
            public bool HiddenByLauncher;             // 런처를 닫으면서 함께 숨김 → 런처를 열면 복원
            public float SaveDue = -1f;               // auto_persist 저장 예정 시각
            public string? Author, Version;           // 모드 목록 표시용 (MelonInfo)
            public bool MetaResolved;
        }

        private readonly List<ModEntry> _mods = new List<ModEntry>();
        private readonly List<O5Object> _launcherControls = new List<O5Object>();
        private readonly List<GameObject> _launcherRows = new List<GameObject>();
        private readonly HashSet<string> _activeModules = new HashSet<string>(StringComparer.Ordinal);

        private HostSettings _settings = new HostSettings();
        private string _settingsPath = "";
        private KeyCode _toggleKey = KeyCode.G;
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
        private bool _settingsHiddenByLauncher, _profilerHiddenByLauncher;
        private readonly HashSet<string> _openSections = new HashSet<string>(StringComparer.Ordinal); // 설정 창에서 펼친 항목
        private static readonly Vector2 LauncherSize = new Vector2(1200f, 700f);
        private const float LauncherFooterHeight = 56f;

        // 성능 측정
        private bool _perf;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _msSum;
        private int _frames, _skippedTicks;
        private float _nextReport, _openAllAt = -1f;
        private bool _themeTest;

        // Phase 3 시스템
        private HotkeyService? _hotkeys;
        private WindowLayers? _layers;
        private bool _stackDirty = true;
        private bool _textFocused, _phase3Test, _extTest;
        private System.Reflection.FieldInfo? _gameLangField;
        private Func<int>? _gameLangRaw;     // 할당 없이 읽는 정수 값 (enum)
        private int _gameLangLast = int.MinValue;
        private string? _gameLangTag;
        private float _nextLangPoll;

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
            _phase3Test = args.Any(a => string.Equals(a, "--emui-phase3-test", StringComparison.OrdinalIgnoreCase));
            _extTest = args.Any(a => string.Equals(a, "--emui-ext-test", StringComparison.OrdinalIgnoreCase));

            _settingsPath = Path.Combine(Path.Combine(MelonEnvironment.UserDataDirectory, "EMUI"), "host.json");
            try { _settings = HostSettings.FromJson(File.Exists(_settingsPath) ? File.ReadAllText(_settingsPath) : null); }
            catch (Exception e) { MelonLogger.Warning($"[EMUI] host.json 읽기 실패, 기본값 사용: {e.Message}"); }
            ApplyToggleKey();

            _ctx = new O5Context(config: new O5Config { UIScale = _settings.UiScale, AnimationSpeed = _settings.Animations ? 1f : 0f }, theme: Themes.For(_settings.Theme));
            _root = new GameObject("EMUI.Host");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _windows = O5WindowManager.Create(_ctx, _root.transform, "EMUI.Windows");
            // 창별 중첩 Canvas 정렬 + 모든 창 위의 팝업 레이어(툴팁·색 선택 팝업)
            _layers = new WindowLayers(_windows.Canvas);
            _ctx.Tooltip.Initialize(_layers.Popups);
            // 휠 스크롤은 커서 아래 맨 앞 EMUI 창의 스크롤 뷰만 받습니다 (겹친 뒤 창이 함께 스크롤되지 않도록).
            EMUI.O5Kit.Behaviour.UIScrollController.WheelFilter = AllowWheel;
            CreateLauncher();

            // hotkey_manager: 입력칸 포커스 중 게임·다른 모드 키 차단 (Harmony) + 중앙 단축키 테이블
            // undo_redo 창 위에서 Ctrl을 누르고 있으면 그 키 입력을 게임이 받지 않게 합니다 (레벨 에디터의 Ctrl+Z와 겹치지 않도록).
            InputGate.ExtraBlock = () => CtrlHeld() && UndoTarget(pointerOnly: true) != null;
            try { InputGate.Install(_root.transform); }
            catch (Exception e) { MelonLogger.Error($"[EMUI] Input gate install failed: {e}"); }
            _hotkeys = new HotkeyService(_settings, () => _settings.ToggleKey);
            // i18n: ADOFAI 언어는 RDString.language(정적 필드)를 읽기만 합니다. 게임 업데이트로 없어지면 문서 기본 언어를 씁니다.
            _gameLangField = AccessTools.Field(AccessTools.TypeByName("RDString"), "language");
            _gameLangRaw = IntGetter(_gameLangField);
            _gameLangTag = ReadGameLanguage();

            if (!EmuiRegistry.AttachHost(this, HostVersion)) {
                MelonLogger.Error($"[EMUI] Another EMUI Host ({EmuiRegistry.HostVersion}) is already attached. This copy stays idle.");
                return;
            }
            if (_settings.DeveloperMode) SetDeveloperMode(true);
            if (_settings.OpenOnStart) SetLauncherVisible(true);
            MelonLogger.Msg($"[EMUI] Host {HostVersion} ready (Bridge contract {EmuiContract.Version}). Toggle: {_toggleCombo}");
            if (_perf) MelonCoroutines.Start(MemReport());
        }

        public override void OnDeinitializeMelon() {
            EmuiRegistry.DetachHost(this);
            EMUI.O5Kit.Behaviour.UIScrollController.WheelFilter = null;
            StopWatcher();
            // 게임 종료 중에는 Unity 오브젝트가 먼저 파괴될 수 있어 단계별로 격리합니다 (Phase 0에서 확인).
            foreach (var m in _mods) SafeCleanup(() => FlushPersist(m));
            foreach (var m in _mods) SafeCleanup(() => CloseWindow(m, notify: true, destroy: true));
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
            int restored = LoadPersist(e);
            MelonLogger.Msg($"[EMUI] Registered '{d.ModId}' ({d.DisplayName}){(e.Generated is IEmuiBinaryWindow bw && bw.Binary?.Length > 0 ? " [.emuib]" : e.Generated != null ? " [.emui]" : "")}" +
                            (newly.Count > 0 ? $"; modules activated: {string.Join(", ", newly)}" : "") +
                            (restored > 0 ? $"; restored {restored} saved values" : ""));
        }

        public void OnUnregistered(IEmuiWindowProvider provider) {
            int i = _mods.FindIndex(m => ReferenceEquals(m.Provider, provider));
            if (i < 0) return;
            FlushPersist(_mods[i]);
            CloseWindow(_mods[i], notify: true, destroy: true);
            EmuiHotkeys.UnregisterAll(provider.Descriptor.ModId);
            _mods.RemoveAt(i);
            _launcherDirty = true;
            MelonLogger.Msg($"[EMUI] Unregistered '{provider.Descriptor.ModId}'");
        }

        // ================================================================== frame loop

        public override void OnUpdate() {
            if (_ctx == null || _windows == null) return;
            bool measure = _perf || _settings.DeveloperMode;
            long mem0 = 0; int gc0 = 0;
            if (measure) { _sw.Restart(); gc0 = GC.CollectionCount(0); mem0 = GC.GetTotalMemory(false); }

            // 입력칸에 타이핑 중이면 EMUI 단축키(런처·ESC·모드 단축키)도 실행하지 않습니다.
            _textFocused = InputGate.TextFocused;
            EmuiHotkeys.HostSetTextInputFocused(_textFocused);
            if (!_textFocused) {
                if (IsTogglePressed()) ToggleLauncher();
                if (O5Input.GetKeyDown(KeyCode.Escape) && _focused != null && !_focused.IsDisposed && _focused.Rect.gameObject.activeInHierarchy) CloseFocused();
            }
            _hotkeys?.Update(_textFocused);
            if (!_textFocused && CtrlHeld() && (EmuiRawInput.GetKeyDown(KeyCode.Z) || EmuiRawInput.GetKeyDown(KeyCode.Y))) HandleUndoKey();
            if (Time.unscaledTime >= _nextLangPoll) PollGameLanguage();
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].SaveDue >= 0f && Time.unscaledTime >= _mods[i].SaveDue) FlushPersist(_mods[i]);
            if (O5Input.GetMouseButtonDown(0) || O5Input.GetMouseButtonDown(1)) FocusUnderPointer();
            if (_openAllAt >= 0f && Time.unscaledTime >= _openAllAt) OpenAllForTest();
            if (_hotDue >= 0f && Time.unscaledTime >= _hotDue) ProcessHotReload();
            if (_launcherDirty) RebuildLauncherList();

            // 이벤트 기반 틱 (Host 전역 옵션 event_driven_tick):
            // - 열린 EMUI 창이 없으면 아무것도 하지 않습니다.
            // - 창이 열려 있어도 입력(마우스 이동·버튼·휠·키·입력칸 포커스·화면 크기 변경)이 없으면 컨트롤 틱을 건너뜁니다.
            //   O5Kit 컨트롤의 Tick은 휠·호버·입력칸 커서·팝업 위치처럼 입력에 반응하는 일만 하고, 애니메이션은 트윈 펌프가 따로 돌립니다.
            //   입력이 끝난 뒤 0.5초는 계속 틱해 변경 표시(0.3초) 같은 마무리를 끝냅니다.
            bool open = AnyWindowOpen();
            if (!_settings.EventDrivenTick || open) {
                // 창 앞뒤가 바뀔 수 있을 때(클릭·창 생성/표시·정렬)만 정렬 순서를 다시 맞춥니다.
                if (_stackDirty || O5Input.GetMouseButtonDown(0) || O5Input.GetMouseButtonDown(1) || O5Input.GetMouseButtonUp(0)) {
                    _stackDirty = false;
                    _layers?.Restack(AllWindows());
                }
                float now = Time.unscaledTime;
                if (!_settings.EventDrivenTick || InputActivity()) _tickUntil = now + 0.5f;
                if (now <= _tickUntil) { O5Object.TickAll(); _ticks++; _ticksTotal++; }
                else { _skippedTicks++; if (open) { _idleOpenSkips++; _idleSkipsTotal++; } }
                _ctx.Shapes.Tick(_windows.Canvas.Canvas.scaleFactor);
                _ctx.Tooltip.Tick(); // 표시 중인 툴팁이 없으면 바로 끝납니다 (지연 표시 타이머 때문에 입력과 무관하게 부름).
            } else {
                _skippedTicks++;
            }

            if (measure) {
                _sw.Stop();
                // 이 프레임 사이에 GC가 돌지 않았을 때만 힙 증가량을 EMUI 할당으로 셉니다 (Unity Profiler 없이 쓰는 근사치).
                long mem1 = GC.GetTotalMemory(false);
                if (GC.CollectionCount(0) == gc0) { long d = Math.Max(0, mem1 - mem0); _allocBytes += d; _allocFrames++; _allocTotal += d; _allocFramesTotal++; }
                _msSum += _sw.Elapsed.TotalMilliseconds;
                _frames++;
                if (Time.unscaledTime >= _nextReport) Report();
            }
        }

        private Vector2 _lastMouse;
        private int _lastScreenW, _lastScreenH;
        private float _tickUntil;
        private int _ticks, _idleOpenSkips, _allocFrames, _ticksTotal, _idleSkipsTotal, _allocFramesTotal;
        private long _allocBytes, _allocTotal;
        private int _actMouse, _actKey, _actOther;

        /// <summary>이 프레임에 EMUI 컨트롤이 반응할 만한 입력이 있었는지 (할당 없음).</summary>
        private bool InputActivity() {
            var mouse = O5Input.MousePosition;
            // 게임 창에 포커스가 없을 때 커서가 지나가는 것은 EMUI 입력이 아닙니다 (Windows는 비포커스 창에도 커서 위치를 줍니다).
            bool moved = Application.isFocused && (mouse - _lastMouse).sqrMagnitude > 0.01f;
            _lastMouse = mouse;
            bool resized = Screen.width != _lastScreenW || Screen.height != _lastScreenH;
            _lastScreenW = Screen.width; _lastScreenH = Screen.height;
            if (moved) { _actMouse++; return true; }
            if (resized || _textFocused || _stackDirty) { _actOther++; return true; }
            if (O5Input.GetMouseButton(0) || O5Input.GetMouseButton(1) || O5Input.GetMouseButton(2)
                || O5Input.MouseScrollDelta.sqrMagnitude > 0f || UnityEngine.Input.anyKey) { _actKey++; return true; }
            return false;
        }

        private static bool Shown(O5Window? w) => w != null && !w.IsDisposed && w.Rect.gameObject.activeSelf;

        // 매 프레임 부르므로 LINQ(열거자 할당) 대신 반복문을 씁니다.
        private bool AnyWindowOpen() {
            if (Shown(_launcher) || Shown(_settingsWin) || Shown(_profilerWin)) return true;
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].Window != null && !_mods[i].Hidden) return true;
            return false;
        }

        private int OpenWindowCount() {
            int n = (Shown(_launcher) ? 1 : 0) + (Shown(_settingsWin) ? 1 : 0) + (Shown(_profilerWin) ? 1 : 0);
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].Window != null && !_mods[i].Hidden) n++;
            return n;
        }

        private void Report() {
            double avg = _msSum / Math.Max(1, _frames);
            int open = OpenWindowCount();
            double allocPerFrame = _allocFrames > 0 ? (double)_allocBytes / _allocFrames : 0;
            if (_perf)
                MelonLogger.Msg($"[EMUI][perf] windows={open} frames={_frames} avgUpdateMs={avg:F4} ticks={_ticks} skippedTicks={_skippedTicks} idleOpenSkips={_idleOpenSkips} allocBytes={_allocBytes} (over {_allocFrames} frames without GC, {allocPerFrame:F1} B/frame)");
            if (_profilerText != null) {
                var sb = new StringBuilder();
                sb.AppendLine($"열린 창: {open}   프레임당 EMUI 시간: {avg:F4} ms   틱: {_ticks}   틱 생략: {_skippedTicks}/{_frames}   할당: {allocPerFrame:F1} B/프레임");
                sb.AppendLine($"활성 모듈: {(_activeModules.Count == 0 ? "-" : string.Join(", ", _activeModules.OrderBy(x => x)))}");
                foreach (var m in _mods.Where(m => m.Window != null))
                    sb.AppendLine($"· {m.D.DisplayName}: GameObject {m.Window!.Rect.GetComponentsInChildren<Transform>(true).Length}개, 컨트롤 {m.Controls.Count + (m.Doc?.Controls.Count ?? 0)}개{(m.Fault != null ? " (오류)" : "")}");
                _profilerText.text = sb.ToString();
            }
            _msSum = 0; _frames = 0; _skippedTicks = 0; _ticks = 0; _idleOpenSkips = 0; _allocBytes = 0; _allocFrames = 0;
            _nextReport = Time.unscaledTime + (_perf ? 10f : 1f);
        }

        // ================================================================== input

        private static bool CtrlHeld() => EmuiRawInput.GetKey(KeyCode.LeftControl) || EmuiRawInput.GetKey(KeyCode.RightControl);

        /// <summary>undo_redo 대상: 커서 아래 창, 없으면 포커스된 창 (undo_redo를 켠 모드 창만).</summary>
        private ModEntry? UndoTarget(bool pointerOnly) {
            var top = TopWindowAt(O5Input.MousePosition);
            if (top == null && !pointerOnly) top = _focused;
            if (top == null) return null;
            for (int i = 0; i < _mods.Count; i++) {
                var m = _mods[i];
                if (m.Window == top) return m.Doc != null && m.Doc.UndoEnabled ? m : null;
            }
            return null;
        }

        /// <summary>Ctrl+Z 되돌리기, Ctrl+Y 또는 Ctrl+Shift+Z 다시 실행.</summary>
        private void HandleUndoKey() {
            var m = UndoTarget(pointerOnly: false);
            if (m?.Doc == null) return;
            bool shift = EmuiRawInput.GetKey(KeyCode.LeftShift) || EmuiRawInput.GetKey(KeyCode.RightShift);
            bool redo = EmuiRawInput.GetKeyDown(KeyCode.Y) || shift;
            bool changed = redo ? m.Doc.Redo() : m.Doc.Undo();
            if (changed) _tickUntil = Time.unscaledTime + 0.5f;
        }

        private void ApplyToggleKey() {
            if (!KeyCombo.TryParse(_settings.ToggleKey, out var combo) || !Enum.TryParse(combo.Key, true, out KeyCode key)) {
                KeyCombo.TryParse("Ctrl+G", out combo);
                key = KeyCode.G;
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
            var top = TopWindowAt(O5Input.MousePosition);
            _focused = top;
            if (top != null && top.Rect.GetSiblingIndex() < top.Rect.parent.childCount - 1) { top.BringToFront(); _stackDirty = true; }
        }

        /// <summary>화면 좌표에서 보이는 EMUI 창 중 맨 앞 창 (없으면 null).</summary>
        private O5Window? TopWindowAt(Vector2 p) {
            O5Window? top = null;
            int topIndex = -1;
            foreach (var w in AllWindows()) {
                if (!w.Rect.gameObject.activeInHierarchy || !RectTransformUtility.RectangleContainsScreenPoint(w.Rect, p, null)) continue;
                int idx = w.Rect.GetSiblingIndex();
                if (idx > topIndex) { topIndex = idx; top = w; }
            }
            return top;
        }

        private int _wheelFrame = -1;
        private O5Window? _wheelTop;

        /// <summary>UIScrollController 휠 필터: 커서 아래 맨 앞 창 안의 스크롤 뷰만 허용 (프레임당 1회 계산).</summary>
        private bool AllowWheel(EMUI.O5Kit.Behaviour.UIScrollController c) {
            if (_root == null || !c.transform.IsChildOf(_root.transform)) return true;
            if (Time.frameCount != _wheelFrame) { _wheelFrame = Time.frameCount; _wheelTop = TopWindowAt(O5Input.MousePosition); }
            return _wheelTop != null && c.transform.IsChildOf(_wheelTop.Rect);
        }

        private bool AllowWheelAt(EMUI.O5Kit.Behaviour.UIScrollController c, Vector2 p) {
            var top = TopWindowAt(p);
            return top != null && c.transform.IsChildOf(top.Rect);
        }

        private IEnumerable<O5Window> AllWindows() {
            if (_launcher != null && !_launcher.IsDisposed) yield return _launcher;
            if (_settingsWin != null && !_settingsWin.IsDisposed) yield return _settingsWin;
            if (_profilerWin != null && !_profilerWin.IsDisposed) yield return _profilerWin;
            foreach (var m in _mods) if (m.Window != null && !m.Hidden) yield return m.Window;
        }

        private void CloseFocused() {
            var f = _focused!;
            _focused = null;
            if (f == _launcher) { SetLauncherVisible(false); return; }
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
            // 기준 창: 포커스된 창(보통 방금 누른 런처), 없으면 맨 앞에 보이는 창. 그 창에서 한 칸 비켜 엽니다.
            var anchorWin = _focused != null && Shown(_focused) ? _focused
                : AllWindows().Where(w => w.Rect.gameObject.activeSelf).OrderBy(w => w.Rect.GetSiblingIndex()).LastOrDefault();
            WinRect? anchor = anchorWin != null ? ToRect(anchorWin) : (WinRect?)null;
            var place = WindowPlacement.PlaceNew(size.x, size.y, existing, cs.x, cs.y, anchor);
            var win = _windows!.Create(new O5WindowOptions {
                Id = id, Title = title, Size = size, MinSize = minSize, Resizable = true, ClipContent = true,
                Position = new Vector2(place.X, place.Y), PanelColor = panel,
            });
            // sub_canvas_per_window 힌트: 정렬 재정의 Canvas로 격리하고 앞뒤 순서는 WindowLayers.Restack이 매 프레임 맞춥니다.
            if (subCanvas) WindowLayers.Isolate(win);
            win.Focused += w => _focused = w;
            _focused = win;
            win.BringToFront(); _stackDirty = true;
            return win;
        }

        private void ToggleWindow(ModEntry e) {
            if (e.Window != null) {
                if (e.Hidden) ShowHidden(e); else CloseWindow(e);
                return;
            }
            OpenWindow(e);
        }

        private void OpenWindow(ModEntry e) {
            if (!e.Compatible || _ctx == null) return;
            var d = e.D;
            Color? panel = null;
            if (e.Generated != null) {
                var bag = new DiagnosticBag(d.ModId + ".emui");
                e.ParsedDoc = LoadDoc(e, bag);
                if (bag.HasErrors) {
                    e.Fault = ".emui 오류:\n" + string.Join("\n", bag.Items.Where(x => x.Severity == EmuiSeverity.Error).Take(5));
                } else if (e.ParsedDoc.Window.TryGetValue("bg", out var bg) && ThemeColors.TryGet(_ctx.Theme, bg.Value.String, out var c)) {
                    panel = c;
                }
            }
            var title = e.ParsedDoc != null && e.ParsedDoc.Window.TryGetValue("title", out var te) ? new DocTitle(e.ParsedDoc, CurrentLanguage()).Get(te.Value.String) : d.DisplayName;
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
                    // 모드가 emui.conf에서 켠 창별 시스템만 씁니다 (undo_redo, profiles).
                    var opts = new DocOptions {
                        Undo = e.D.Features.Contains("undo_redo"),
                        ProfileDir = e.D.Features.Contains("profiles") ? Path.Combine(ModDataDir(e), "profiles") : null,
                    };
                    e.Doc = new DocWindow(_ctx!, _layers!.Popups, e.ParsedDoc!, e.Generated, CurrentLanguage(), (what, ex) => OnFault(e, what, ex), () => SchedulePersist(e), opts);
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
        /// <param name="destroy">true면 unmount_on_close 힌트와 관계없이 파괴합니다.</param>
        private void CloseWindow(ModEntry e, bool notify = true, bool destroy = false) {
            if (e.Window == null) return;
            if (!destroy && !e.D.Hints.UnmountOnClose) {
                // unmount_on_close = false: 닫아도 UI 트리를 유지하고 숨깁니다 (다시 열 때 재구성 없음).
                if (!e.Hidden) {
                    e.Hidden = true;
                    e.Window.Rect.gameObject.SetActive(false);
                    if (_focused == e.Window) _focused = null;
                    if (notify) {
                        try { e.Provider.OnClosed(); }
                        catch (Exception ex) { MelonLogger.Error($"[EMUI] '{e.D.ModId}' OnClosed threw: {ex}"); }
                    }
                    _launcherDirty = true;
                }
                return;
            }
            e.Hidden = false;
            e.HiddenByLauncher = false;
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

        /// <summary>최소화: 마운트를 유지한 채 숨깁니다 (OnClosed 없음). 런처에서 다시 누르면 복원합니다.</summary>
        private void Minimize(ModEntry e) {
            if (e.Window == null || e.Hidden) return;
            e.Hidden = true;
            e.Window.Rect.gameObject.SetActive(false);
            if (_focused == e.Window) _focused = null;
            _launcherDirty = true;
            _stackDirty = true;
        }

        /// <param name="bringToFront">false면 숨기기 전의 앞뒤 순서 그대로 다시 표시 (런처와 함께 되살릴 때).</param>
        private void ShowHidden(ModEntry e, bool bringToFront = true) {
            if (e.Window == null || !e.Hidden) return;
            e.Hidden = false;
            e.Window.Rect.gameObject.SetActive(true);
            _stackDirty = true;
            if (bringToFront) { e.Window.BringToFront(); _focused = e.Window; }
            e.Doc?.RefreshAll(); // 숨겨져 있는 동안 바뀐 값 반영
            _launcherDirty = true;
        }

        /// <summary>창을 파괴하고 같은 위치·크기·오류·숨김 상태로 다시 만듭니다 (테마·언어 변경, 핫리로드).</summary>
        private void RebuildWindow(ModEntry m) {
            if (m.Window == null) return;
            var (pos, size) = (m.Window.Rect.anchoredPosition, m.Window.Rect.sizeDelta);
            var fault = m.Fault;
            bool hidden = m.Hidden;
            CloseWindow(m, notify: false, destroy: true);
            m.Fault = fault;
            OpenWindow(m);
            Restore(m.Window, pos, size);
            if (hidden) Minimize(m);
        }

        private void OpenAllForTest() {
            _openAllAt = -1f;
            if (_launcher != null && !_launcher.Rect.gameObject.activeSelf) ToggleLauncher();
            foreach (var m in _mods.ToArray()) if (m.Compatible && m.Window == null) ToggleWindow(m);
            MelonLogger.Msg($"[EMUI] --emui-open-all: opened launcher + {_mods.Count(m => m.Window != null)} mod windows");
            if (_themeTest) { OpenSettings(); MelonCoroutines.Start(ThemeTest()); }
            if (_phase3Test) MelonCoroutines.Start(Phase3Test());
            if (_extTest) MelonCoroutines.Start(ExtTest());
        }

        // ================================================================== launcher

        /// <summary>
        /// 모드 목록 창: 위쪽은 검색칸과 모드 목록(스크롤), 아래쪽은 스크롤과 무관한 고정 여백에 설정 버튼.
        /// 창 정렬·일괄 닫기 같은 기능은 설정 창의 "창 관리" 항목으로 옮겼습니다.
        /// </summary>
        private void CreateLauncher() {
            var ctx = _ctx!;
            _launcher = _windows!.Create(new O5WindowOptions {
                Id = "emui.launcher", Title = "EMUI 모드 목록", Size = LauncherSize, MinSize = new Vector2(420f, 260f), Resizable = true, ClipContent = true,
            });
            WindowLayers.Isolate(_launcher);
            _launcher.CloseRequested += _ => SetLauncherVisible(false);
            _launcher.Focused += w => _focused = w;
            _launcher.Rect.gameObject.SetActive(false);

            var (viewport, content, _) = O5Factory.ScrollView(ctx, _launcher.Content, spacing: 6f);
            // 스크롤 영역은 창 아래쪽 여백만큼 위로 줄이고, 그 여백에 설정 버튼을 고정합니다.
            ((RectTransform)viewport.parent).offsetMin = new Vector2(0f, LauncherFooterHeight);
            var footer = new GameObject("Footer", typeof(RectTransform));
            footer.transform.SetParent(_launcher.Content, false);
            var fr = (RectTransform)footer.transform;
            fr.anchorMin = new Vector2(0f, 0f); fr.anchorMax = new Vector2(1f, 0f); fr.pivot = new Vector2(0.5f, 0f);
            fr.sizeDelta = new Vector2(0f, LauncherFooterHeight); fr.anchoredPosition = Vector2.zero;
            var fh = footer.AddComponent<HorizontalLayoutGroup>();
            fh.padding = new RectOffset { top = 12 };
            fh.childAlignment = TextAnchor.MiddleRight;
            fh.childControlWidth = fh.childControlHeight = true; fh.childForceExpandWidth = false; fh.childForceExpandHeight = true;
            AddSmallButton(footer.transform, "설정", OpenSettings, 140f);

            _launcherControls.Add(O5Factory.Input(ctx, O5Factory.Row(ctx, content), "emui_search", o => {
                o.Placeholder = "모드 검색"; o.Value = _search;
                o.OnChanged = s => { _search = s ?? ""; _launcherDirty = true; };
            }));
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

        private EMUI.O5Kit.Control.O5Button AddSmallButton(Transform row, string text, Action onClick, float? width = null, List<O5Object>? owner = null) {
            var b = O5Factory.Button(_ctx!, row, "emui_btn_" + text, o => { o.Text = text; o.OnClick = onClick; });
            var le = b.Rect.GetComponent<LayoutElement>() ?? b.Rect.gameObject.AddComponent<LayoutElement>();
            if (width is float w) { le.preferredWidth = w; le.minWidth = w; le.flexibleWidth = 0f; } else le.flexibleWidth = 1f;
            (owner ?? _launcherControls).Add(b);
            return b;
        }

        private void ToggleLauncher() {
            if (_launcher == null) return;
            SetLauncherVisible(!_launcher.Rect.gameObject.activeSelf);
        }

        /// <summary>
        /// 런처를 닫으면 열려 있던 EMUI 창(모드 창·설정·프로파일러)도 모두 숨기고, 다시 열면 같은 위치·크기·상태로 되살립니다.
        /// 창을 파괴하지 않으므로 OnClosed는 부르지 않습니다. 따로 최소화해 둔 창은 숨긴 채로 둡니다.
        /// </summary>
        private void SetLauncherVisible(bool show) {
            if (_launcher == null || _launcher.IsDisposed) return;
            if (!show) {
                foreach (var m in _mods) if (m.Window != null && !m.Hidden) { Minimize(m); m.HiddenByLauncher = true; }
                _settingsHiddenByLauncher = Shown(_settingsWin);
                if (_settingsHiddenByLauncher) _settingsWin!.Rect.gameObject.SetActive(false);
                _profilerHiddenByLauncher = Shown(_profilerWin);
                if (_profilerHiddenByLauncher) _profilerWin!.Rect.gameObject.SetActive(false);
                _launcher.Rect.gameObject.SetActive(false);
                _focused = null;
            } else {
                _launcher.Rect.gameObject.SetActive(true);
                if (_settingsHiddenByLauncher && _settingsWin != null && !_settingsWin.IsDisposed) _settingsWin.Rect.gameObject.SetActive(true);
                if (_profilerHiddenByLauncher && _profilerWin != null && !_profilerWin.IsDisposed) _profilerWin.Rect.gameObject.SetActive(true);
                _settingsHiddenByLauncher = _profilerHiddenByLauncher = false;
                // 숨기기 전 형제 순서(앞뒤)를 그대로 둔 채 다시 표시합니다. 포커스는 맨 앞 창.
                foreach (var m in _mods) if (m.HiddenByLauncher) { m.HiddenByLauncher = false; ShowHidden(m, bringToFront: false); }
                _focused = AllWindows().Where(w => w.Rect.gameObject.activeSelf).OrderBy(w => w.Rect.GetSiblingIndex()).LastOrDefault();
            }
            _stackDirty = true;
            _launcherDirty = true;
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
                ResolveMeta(e);
                var row = HRow(_listContent);
                // 이름은 남는 폭을 모두 쓰고 열기 버튼은 고정 폭으로 오른쪽 끝에 맞춥니다 (행 높이 = 테마 컨트롤 높이).
                row.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = false;
                _launcherRows.Add(row.gameObject);
                var label = O5Factory.ControlText(_ctx, row, _ctx.Theme.FontSizeBody);
                label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                label.overflowMode = TMPro.TextOverflowModes.Ellipsis;
                string state = !e.Compatible ? $"  (EMUI 업데이트 필요: {e.D.RequiredContract})" : e.Fault != null ? "  ⚠" : e.Window != null && e.Hidden ? "  ○" : e.Window != null ? "  ●" : "";
                label.text = LauncherText.ModLine(e.D.DisplayName, e.Author, e.Version) + state;
                if (!e.Compatible) label.color = _ctx.Theme.SoftRed;
                var le = label.gameObject.GetComponent<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f; le.minWidth = 0f;
                if (e.Compatible) AddSmallButton(row, "열기", () => OpenOrFocus(e), 120f);
            }
        }

        /// <summary>열기: 닫혀 있으면 열고, 숨겨져 있으면 다시 표시하고, 이미 보이면 맨 앞으로 가져옵니다.</summary>
        private void OpenOrFocus(ModEntry e) {
            if (e.Window == null) { OpenWindow(e); return; }
            if (e.Hidden) { ShowHidden(e); return; }
            e.Window.BringToFront(); _focused = e.Window; _stackDirty = true;
        }

        /// <summary>모드의 MelonInfo(제작자·버전)를 찾습니다. 창 제공자가 있는 어셈블리의 Melon을 씁니다.</summary>
        private static void ResolveMeta(ModEntry e) {
            if (e.MetaResolved) return;
            try {
                var asm = e.Generated?.GetType().Assembly ?? e.Provider.GetType().Assembly;
                if (asm.IsDynamic) {
                    // source-embedded 모드: Reflection.Emit 어댑터가 모드 안의 창 객체를 _w 필드에 들고 있습니다.
                    var w = e.Provider.GetType().GetField("_w", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(e.Provider);
                    if (w != null) asm = w.GetType().Assembly;
                }
                var melon = MelonBase.RegisteredMelons.FirstOrDefault(m => m.MelonAssembly?.Assembly == asm);
                if (melon == null) return; // 아직 등록 전이면 다음 목록 갱신 때 다시 찾습니다.
                e.Author = melon.Info.Author;
                e.Version = melon.Info.Version;
                e.MetaResolved = true;
            } catch (Exception ex) {
                e.MetaResolved = true;
                MelonLogger.Warning($"[EMUI] '{e.D.ModId}' 제작자·버전 정보를 찾지 못했습니다: {ex.Message}");
            }
        }

        /// <summary>모두 최소화: 열린 모드 창을 마운트한 채 숨깁니다. 다시 열면 같은 상태로 복원됩니다.</summary>
        private void MinimizeAll() {
            foreach (var m in _mods) if (m.Window != null && !m.Hidden) Minimize(m);
        }

        private List<O5Window> ArrangeTargets() => AllWindows().Where(w => w.Rect.gameObject.activeSelf).ToList();

        private void ArrangeCascade() {
            var wins = ArrangeTargets();
            var cs = CanvasSize();
            var rects = WindowPlacement.Cascade(wins.Select(ToRect).ToList(), cs.x, cs.y);
            for (int i = 0; i < wins.Count; i++) { Apply(wins[i], rects[i]); wins[i].BringToFront(); _stackDirty = true; }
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

        /// <summary>
        /// 설정 창: 항목별로 접을 수 있는 카드(화면 · 언어 · 단축키 · 창 관리 · 성능/개발자)로 묶습니다.
        /// 펼친 항목은 창을 다시 만들어도(테마 변경 등) 그대로 유지합니다.
        /// </summary>
        private void OpenSettings() {
            if (_settingsWin != null && !_settingsWin.IsDisposed) { _settingsWin.BringToFront(); _focused = _settingsWin; _stackDirty = true; return; }
            var ctx = _ctx!;
            _settingsWin = CreateWindow("emui.settings", "EMUI 설정", new Vector2(560f, 600f), new Vector2(360f, 300f), true);
            _settingsWin.CloseRequested += _ => CloseSettings();
            var (_, c, _) = O5Factory.ScrollView(ctx, _settingsWin.Content, spacing: 8f);
            var sections = new List<(string key, RectTransform card)>();

            var view = Section(c, "view", "화면", sections);
            _settingsControls.Add(O5Factory.Slider(ctx, O5Factory.Row(ctx, view), "emui_scale", o => {
                o.Label = "UI 배율"; o.Min = HostSettings.MinScale; o.Max = HostSettings.MaxScale; o.Value = _settings.UiScale; o.DefaultValue = 1.0; o.Format = "F2"; o.DragStep = 0.05;
                o.OnComplete = v => { _settings.UiScale = (float)v; _windows!.Canvas.ApplyScale(_settings.UiScale); SaveSettings(); };
            }));
            // Segmented는 자체 LayoutElement로 크기를 정하므로 레이아웃 그룹에 직접 넣습니다 (Row 안에 넣으면 기본 정사각형 크기로 찌그러짐).
            _settingsControls.Add(O5Factory.Segmented<string>(ctx, view, "emui_theme", o => {
                o.Values = HostSettings.Themes; o.Value = _settings.Theme; o.DefaultValue = "dark";
                o.Display = Themes.Display;
                o.OnChanged = t => {
                    _settings.Theme = t; ctx.SetTheme(Themes.For(t)); SaveSettings();
                    // 컨트롤 콜백 안에서 이 Segmented를 파괴하지 않도록 다음 프레임에 창을 다시 만듭니다.
                    MelonCoroutines.Start(RethemeNextFrame());
                };
            }));

            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, view), "emui_anim", o => {
                o.Text = "애니메이션 (끄면 즉시 전환)"; o.Value = _settings.Animations; o.DefaultValue = true;
                o.OnChanged = v => { _settings.Animations = v; ctx.Config.AnimationSpeed = v ? 1f : 0f; SaveSettings(); };
            }));

            var lang = Section(c, "lang", "언어", sections);
            var langs = new List<string> { "auto" };
            foreach (var m in _mods) if (m.ParsedDoc != null) foreach (var l in m.ParsedDoc.Languages) if (!langs.Contains(l)) langs.Add(l);
            foreach (var l in new[] { "en", "ko" }) if (!langs.Contains(l)) langs.Add(l);
            if (!langs.Contains(_settings.Language)) langs.Add(_settings.Language);
            _settingsControls.Add(O5Factory.DropDown<string>(ctx, O5Factory.Row(ctx, lang), "emui_lang", o => {
                o.Values = langs; o.Value = _settings.Language; o.DefaultValue = "auto";
                o.Display = l => l == "auto" ? "언어: 자동" : "언어: " + l;
                o.OnChanged = l => { _settings.Language = l; SaveSettings(); ReopenDocWindows(); };
            }));
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, lang), "emui_follow_lang", o => {
                o.Text = $"자동일 때 ADOFAI 언어 따르기 (현재 게임 언어: {_gameLangTag ?? "알 수 없음"})"; o.Value = _settings.FollowGameLanguage; o.DefaultValue = true;
                o.OnChanged = v => { _settings.FollowGameLanguage = v; SaveSettings(); ReopenDocWindows(); };
            }));

            var keys = Section(c, "hotkeys", "단축키", sections);
            var launcherKey = HRow(keys);
            var lkLabel = O5Factory.ControlText(ctx, launcherKey, ctx.Theme.FontSizeBody * 0.9f);
            lkLabel.text = "모드 목록 열기/닫기";
            (lkLabel.gameObject.GetComponent<LayoutElement>() ?? lkLabel.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 1f;
            var lkInput = O5Factory.Input(ctx, launcherKey, "emui_hotkey", o => {
                o.Value = _settings.ToggleKey; o.Placeholder = "기본: Ctrl+G";
                o.OnEndEdit = s => {
                    if (KeyCombo.TryParse(s ?? "", out var kc) && Enum.TryParse(kc.Key, true, out KeyCode _)) { _settings.ToggleKey = kc.ToString(); ApplyToggleKey(); SaveSettings(); _hotkeys?.MarkDirty(); }
                    else MelonLogger.Warning($"[EMUI] 단축키 '{s}'를 해석할 수 없습니다. 예: Ctrl+G, Ctrl+Shift+K");
                };
            });
            var lkle = lkInput.Rect.GetComponent<LayoutElement>() ?? lkInput.Rect.gameObject.AddComponent<LayoutElement>();
            lkle.preferredWidth = 150f; lkle.flexibleWidth = 0f;
            _settingsControls.Add(lkInput);
            BuildHotkeySection(keys);

            var win = Section(c, "windows", "창 관리", sections);
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, win), "emui_open_on_start", o => {
                o.Text = "게임 시작 시 모드 목록 열기"; o.Value = _settings.OpenOnStart; o.DefaultValue = true;
                o.OnChanged = v => { _settings.OpenOnStart = v; SaveSettings(); };
            }));
            var b1 = HRow(win);
            AddSmallButton(b1, "모두 닫기", () => { foreach (var m in _mods.ToArray()) CloseWindow(m); }, null, _settingsControls);
            AddSmallButton(b1, "모두 최소화", MinimizeAll, null, _settingsControls);
            var b2 = HRow(win);
            AddSmallButton(b2, "계단식", ArrangeCascade, null, _settingsControls);
            AddSmallButton(b2, "바둑판", ArrangeTile, null, _settingsControls);
            AddSmallButton(b2, "위치 초기화", ResetPositions, null, _settingsControls);

            var perf = Section(c, "perf", "성능 · 개발자", sections);
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, perf), "emui_tick", o => {
                o.Text = "유휴 시 틱 생략 (열린 창이 없을 때)"; o.Value = _settings.EventDrivenTick; o.DefaultValue = true;
                o.OnChanged = v => { _settings.EventDrivenTick = v; SaveSettings(); };
            }));
            _settingsControls.Add(O5Factory.Toggle(ctx, O5Factory.Row(ctx, perf), "emui_dev", o => {
                o.Text = "개발자 모드 (프로파일러 · 핫리로드)"; o.Value = _settings.DeveloperMode; o.DefaultValue = false;
                o.OnChanged = SetDeveloperMode;
            }));

            // 내용을 다 채운 뒤에 접어야 다시 펼 때 높이가 맞습니다 (O5Kit 카드는 접을 때 현재 높이를 기억).
            foreach (var (key, card) in sections) {
                var trigger = card.Find("Header/TitleTrigger")?.GetComponent<EMUI.O5Kit.Behaviour.OventHandler>();
                if (trigger == null) continue;
                if (!_openSections.Contains(key)) trigger.OnClick?.Invoke(UnityEngine.EventSystems.PointerEventData.InputButton.Left);
                var k = key;
                trigger.OnClick += btn => {
                    if (btn != UnityEngine.EventSystems.PointerEventData.InputButton.Left) return;
                    if (!_openSections.Remove(k)) _openSections.Add(k);
                };
            }
        }

        /// <summary>설정 항목 하나: 제목을 누르면 펼치고 접는 카드. 내용 영역을 돌려줍니다.</summary>
        private RectTransform Section(Transform parent, string key, string title, List<(string, RectTransform)> sections) {
            var (card, content) = O5Factory.Card(_ctx!, parent, title, true, null, null, showDeleteButton: false, showActiveToggle: false);
            sections.Add((key, card));
            return content;
        }

        /// <summary>
        /// 모드 단축키 목록 (hotkey_manager). 칸에 "Ctrl+Shift+K" 형식으로 입력하면 재지정, 비우면 해제,
        /// "기본"을 입력하면 기본값으로 돌아갑니다. 겹치는 단축키는 ⚠로 표시하고 실행하지 않습니다.
        /// </summary>
        private void BuildHotkeySection(Transform c) {
            var ctx = _ctx!;
            var all = EmuiHotkeys.All;
            var header = O5Factory.ControlText(ctx, O5Factory.Row(ctx, c), ctx.Theme.FontSizeBody);
            header.text = all.Count == 0 ? "모드 단축키: 없음" : "모드 단축키 (비우면 해제, \"기본\" = 기본값)";
            if (_hotkeys != null && _hotkeys.LauncherConflicts) {
                var warn = O5Factory.ControlText(ctx, O5Factory.Row(ctx, c), ctx.Theme.FontSizeBody * 0.9f);
                warn.text = "⚠ 런처 단축키가 모드 단축키와 겹칩니다. 겹친 모드 단축키는 실행되지 않습니다.";
                warn.color = ctx.Theme.SoftRed;
            }
            foreach (var hk in all.OrderBy(h => h.ModId, StringComparer.Ordinal).ThenBy(h => h.DisplayName, StringComparer.CurrentCulture)) {
                var h = hk;
                var row = HRow(c);
                var label = O5Factory.ControlText(ctx, row, ctx.Theme.FontSizeBody * 0.9f);
                var owner = _mods.FirstOrDefault(m => m.D.ModId == h.ModId)?.D.DisplayName ?? h.ModId;
                label.text = (h.HasConflict ? "⚠ " : "") + owner + " · " + h.DisplayName;
                if (h.HasConflict) label.color = ctx.Theme.SoftRed;
                var le = label.gameObject.GetComponent<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                var input = O5Factory.Input(ctx, row, "emui_hk_" + h.ModId + "/" + h.Id, o => {
                    o.Value = h.Combo; o.Placeholder = "해제됨";
                    o.OnEndEdit = text => {
                        var t = (text ?? "").Trim();
                        bool ok = _hotkeys != null && _hotkeys.Rebind(h, t == "기본" ? null : t);
                        if (!ok) MelonLogger.Warning($"[EMUI] 단축키 '{t}'를 해석할 수 없습니다. 예: Ctrl+Shift+K");
                        SaveSettings();
                        MelonCoroutines.Start(ReopenSettingsNextFrame()); // 충돌 표시 갱신
                    };
                });
                var ile = input.Rect.GetComponent<LayoutElement>() ?? input.Rect.gameObject.AddComponent<LayoutElement>();
                ile.preferredWidth = 150f; ile.flexibleWidth = 0f;
                _settingsControls.Add(input);
            }
        }

        private System.Collections.IEnumerator ReopenSettingsNextFrame() {
            yield return null;
            yield return null; // HotkeyService가 다음 프레임에 충돌을 다시 계산한 뒤
            if (_settingsWin == null || _settingsWin.IsDisposed) yield break;
            var (pos, size) = (_settingsWin.Rect.anchoredPosition, _settingsWin.Rect.sizeDelta);
            CloseSettings();
            OpenSettings();
            Restore(_settingsWin, pos, size);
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
            foreach (var m in _mods.Where(m => m.Window != null && m.Generated != null).ToList()) RebuildWindow(m);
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

            foreach (var m in _mods.Where(m => m.Window != null).ToList()) RebuildWindow(m);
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

            foreach (var k in stack) WindowOf(k!)?.BringToFront(); _stackDirty = true;
            _focused = focusKey != null ? WindowOf(focusKey) : null;
        }

        /// <summary>--emui-theme-test: 창을 연 채로 테마를 바꿔 창 배경색이 새 테마를 따르는지 로그로 확인합니다 (설정은 저장하지 않음).</summary>
        private System.Collections.IEnumerator ThemeTest() {
            var original = _settings.Theme;
            foreach (var t in new[] { "light", "overlayer", original }) {
                float until = Time.unscaledTime + 2f;
                while (Time.unscaledTime < until) yield return null;
                _ctx!.SetTheme(Themes.For(t));
                MelonCoroutines.Start(RethemeNextFrame());
                yield return null; yield return null;
                var expected = _ctx.Theme.PanelBG;
                var wins = AllWindows().Where(w => w.Rect.gameObject.activeSelf).ToList();
                int ok = wins.Count(w => w.Rect.GetComponent<Image>() is Image img && (img.color == expected || w.Options.PanelColor != null));
                MelonLogger.Msg($"[EMUI][theme-test] {t}: windows={wins.Count} panelMatches={ok} focused={(_focused != null ? KeyOf(_focused) : "none")}");
            }
        }

        /// <summary>
        /// --emui-phase3-test: Phase 3 시스템을 인게임에서 자동 확인하고 결과를 로그로 남깁니다.
        /// 입력 차단(강제 차단 중 게임 입력 호출이 막히는지), 단축키 충돌 감지, 자동 저장, 게임 언어, 모두 최소화.
        /// </summary>
        private System.Collections.IEnumerator Phase3Test() {
            float Wait(float s) => Time.unscaledTime + s;
            float until;

            MelonLogger.Msg($"[EMUI][p3] input gate patches={InputGate.Installed} rawInternalCalls={EMUI.O5Kit.Input.EmuiRawInput.UsesInternalCalls} gameLang={_gameLangTag ?? "null"} current={CurrentLanguage()}");

            int before = InputGate.BlockedCalls;
            InputGate.ForceBlock = true;
            until = Wait(2f); while (Time.unscaledTime < until) yield return null;
            int blocked = InputGate.BlockedCalls - before;
            InputGate.ForceBlock = false;
            before = InputGate.BlockedCalls;
            until = Wait(2f); while (Time.unscaledTime < until) yield return null;
            MelonLogger.Msg($"[EMUI][p3] input gate: blocked {blocked} game input calls in 2s while forced; {InputGate.BlockedCalls - before} after release");

            var speed = EmuiHotkeys.All.FirstOrDefault(h => h.Id == "toggle_enabled");
            EmuiHotkeys.Register("emui.test", "conflict", "conflict test", speed?.Combo ?? "Ctrl+Shift+S", () => { });
            yield return null; yield return null;
            bool conflictOn = speed != null && speed.HasConflict;
            EmuiHotkeys.Unregister("emui.test", "conflict");
            yield return null; yield return null;
            MelonLogger.Msg($"[EMUI][p3] hotkeys: registered={EmuiHotkeys.All.Count} conflictDetected={conflictOn} clearedAfterUnregister={speed != null && !speed.HasConflict}");

            var sm = _mods.FirstOrDefault(m => m.D.ModId == "com.example.speedmod" && m.Generated != null);
            if (sm != null) {
                var doc = ParseForPersist(sm);
                var node = doc?.Nodes.FirstOrDefault(n => n.Id == "sld_speed");
                if (node != null) {
                    double old = sm.Generated!.GetNumber(node.IdSlot);
                    double next = Math.Abs(old - 1.25) < 1e-6 ? 1.5 : 1.25;
                    bool ok = sm.Generated.SetNumber(node.IdSlot, next);
                    SchedulePersist(sm);
                    FlushPersist(sm);
                    var path = PersistPath(sm);
                    var text = File.Exists(path) ? File.ReadAllText(path).Replace("\n", " ") : "(missing)";
                    MelonLogger.Msg($"[EMUI][p3] persist: set sld_speed {old} -> {next} accepted={ok}; file={text}");
                }
            }

            int openBefore = _mods.Count(m => m.Window != null && !m.Hidden);
            MinimizeAll();
            int openAfter = _mods.Count(m => m.Window != null && !m.Hidden);
            int mounted = _mods.Count(m => m.Window != null);
            foreach (var m in _mods.Where(m => m.Hidden).ToList()) ShowHidden(m);
            MelonLogger.Msg($"[EMUI][p3] minimize all: visible {openBefore} -> {openAfter}, still mounted {mounted}, restored {_mods.Count(m => m.Window != null && !m.Hidden)}");

            // 런처를 닫으면 모든 창이 숨고, 다시 열면 같은 위치로 돌아오는지
            if (!Shown(_launcher)) SetLauncherVisible(true);
            var posBefore = _mods.Where(m => m.Window != null).ToDictionary(m => m.D.ModId, m => m.Window!.Rect.anchoredPosition);
            var orderBefore = string.Join(",", AllWindows().Where(w => w.Rect.gameObject.activeSelf).OrderBy(w => w.Rect.GetSiblingIndex()).Select(KeyOf));
            int visBefore = OpenWindowCount();
            SetLauncherVisible(false);
            yield return null;
            int visHidden = OpenWindowCount();
            bool skipped = !AnyWindowOpen();
            SetLauncherVisible(true);
            yield return null;
            bool samePos = _mods.Where(m => m.Window != null).All(m => posBefore.TryGetValue(m.D.ModId, out var pb) && (pb - m.Window!.Rect.anchoredPosition).sqrMagnitude < 0.01f);
            int clipped = AllWindows().Count(w => w.Rect.GetComponent<RectMask2D>() != null);
            bool sameOrder = orderBefore == string.Join(",", AllWindows().Where(w => w.Rect.gameObject.activeSelf).OrderBy(w => w.Rect.GetSiblingIndex()).Select(KeyOf));
            MelonLogger.Msg($"[EMUI][p3] launcher close hides all: visible {visBefore} -> {visHidden} (ticks skipped={skipped}) -> {OpenWindowCount()} after reopen, positions kept={samePos}, order kept={sameOrder}; clipped windows {clipped}/{AllWindows().Count()}");

            // 창별 중첩 Canvas: 겹친 두 창의 겹친 지점을 레이캐스트해 앞 창이 클릭을 받는지, 순서를 바꾼 뒤에도 맞는지
            ArrangeCascade();
            yield return null; yield return null;
            var wins = _mods.Where(m => m.Window != null && !m.Hidden).Select(m => m.Window!).OrderBy(w => w.Rect.GetSiblingIndex()).ToList();
            O5Window? back = null, front = null; Vector2 pt = default;
            for (int i = 0; i < wins.Count && front == null; i++)
                for (int j = i + 1; j < wins.Count && front == null; j++)
                    if (Overlap(wins[i].Rect, wins[j].Rect, out pt)) { back = wins[i]; front = wins[j]; }
            if (front == null || back == null) { MelonLogger.Warning("[EMUI][p3] raycast: no overlapping windows"); yield break; }
            // 그 지점을 덮는 모든 창 중 맨 앞 창이 클릭을 받아야 하고, 맨 뒤 창을 앞으로 가져오면 그 창이 받아야 합니다.
            var covering = wins.Where(w => RectTransformUtility.RectangleContainsScreenPoint(w.Rect, pt, null)).ToList();
            front = covering.Last(); back = covering.First();
            bool firstOk = TopHit(pt, front);
            back.BringToFront(); _stackDirty = true;
            yield return null; yield return null;
            bool swappedOk = TopHit(pt, back);
            int isolated = wins.Count(w => w.Rect.GetComponent<Canvas>() != null);
            var orders = string.Join(",", wins.Select(w => w.Rect.GetComponent<Canvas>()?.sortingOrder ?? 0));
            var frontScroll = back.Rect.GetComponentInChildren<EMUI.O5Kit.Behaviour.UIScrollController>();   // back은 이제 맨 앞
            var hidden = covering.Where(w => w != back).Select(w => w.Rect.GetComponentInChildren<EMUI.O5Kit.Behaviour.UIScrollController>()).FirstOrDefault(c => c != null);
            MelonLogger.Msg($"[EMUI][p3] wheel: front window scroll allowed={frontScroll != null && AllowWheelAt(frontScroll, pt)}, window behind allowed={hidden != null && AllowWheelAt(hidden, pt)}");

            var reopen = _mods.FirstOrDefault(m => m.Window != null && m.Generated == null);
            if (reopen != null && _launcher != null) {
                CloseWindow(reopen);
                _focused = _launcher; _launcher.BringToFront();
                OpenWindow(reopen);
                var lr = ToRect(_launcher); var nr = ToRect(reopen.Window!);
                MelonLogger.Msg($"[EMUI][p3] placement: launcher top-left ({lr.Left:0},{lr.Top:0}) -> new window top-left ({nr.Left:0},{nr.Top:0})");
            }
            MelonLogger.Msg($"[EMUI][p3] sub-canvas: isolated {isolated}/{wins.Count}; raycast front-window hit={firstOk}, after reorder={swappedOk}; orders=[{orders}]; tooltip layer={_layers?.Popups.Find("Tooltip") != null}");
        }

        /// <summary>
        /// --emui-ext-test: Phase 3 이월 항목 확인 (virtual_list 셀 풀링, undo_redo, profiles, 유휴 틱·할당, 애니메이션 설정).
        /// 마우스·키보드를 건드리지 않은 상태에서 실행해야 유휴 측정이 맞습니다.
        /// </summary>
        private System.Collections.IEnumerator ExtTest() {
            float Wait(float s) => Time.unscaledTime + s;
            float until = Wait(1f); while (Time.unscaledTime < until) yield return null;
            var sc = _mods.FirstOrDefault(m => m.D.ModId == "com.example.showcase");
            if (sc?.Doc == null || sc.Window == null) { MelonLogger.Warning("[EMUI][ext] showcase window not open"); yield break; }
            if (sc.Hidden) ShowHidden(sc);
            sc.Window.BringToFront(); _stackDirty = true;
            yield return null; yield return null;

            // virtual_list: 1000개 항목이어도 셀은 보이는 만큼만
            var info = sc.Doc.ListInfo();
            int objs = sc.Window.Rect.GetComponentsInChildren<Transform>(true).Length;
            var content = sc.Window.Rect.GetComponentsInChildren<VirtualListDriver>(true).FirstOrDefault()?.transform as RectTransform;
            string scrolled = "n/a";
            if (content != null) {
                content.anchoredPosition = new Vector2(content.anchoredPosition.x, content.sizeDelta.y / 1000f * 500f);
                yield return null; yield return null;
                var shown = content.GetComponentsInChildren<TMPro.TextMeshProUGUI>(false).Select(t => t.text).Where(t => t.StartsWith("항목 ", StringComparison.Ordinal)).OrderBy(t => t.Length).ThenBy(t => t, StringComparer.Ordinal).ToList();
                scrolled = shown.Count > 0 ? $"{shown.First()}..{shown.Last()} ({shown.Count} rows)" : "none";
                content.anchoredPosition = new Vector2(content.anchoredPosition.x, 0f);
            }
            MelonLogger.Msg($"[EMUI][ext] virtual_list: {info}; window GameObjects={objs}; after scrolling to row 500: {scrolled}");

            // undo_redo
            var doc = sc.ParsedDoc!;
            var sld = doc.Find("sld_b")!;
            double b0 = sc.Generated!.GetNumber(sld.IdSlot);
            sc.Doc.TestCommit(sld, b0 + 10);
            sc.Doc.TestCommit(sld, b0 + 20);
            double afterTwo = sc.Generated.GetNumber(sld.IdSlot);
            sc.Doc.Undo(); double u1 = sc.Generated.GetNumber(sld.IdSlot);
            sc.Doc.Undo(); double u2 = sc.Generated.GetNumber(sld.IdSlot);
            sc.Doc.Redo(); double r1 = sc.Generated.GetNumber(sld.IdSlot);
            MelonLogger.Msg($"[EMUI][ext] undo_redo: {b0} -> {afterTwo}; undo {u1}, undo {u2}; redo {r1}");
            sc.Doc.Undo();

            // profiles
            var pdir = Path.Combine(ModDataDir(sc), "profiles");
            sc.Doc.TestSaveProfile("ext-test");
            bool saved = File.Exists(ProfileLogic.PathOf(pdir, "ext-test"));
            sc.Doc.TestCommit(sld, 77.0);
            sc.Doc.TestLoadProfile("ext-test");
            double restored = sc.Generated.GetNumber(sld.IdSlot);
            sc.Doc.Undo(); double undoneLoad = sc.Generated.GetNumber(sld.IdSlot);
            sc.Doc.Redo();
            try { File.Delete(ProfileLogic.PathOf(pdir, "ext-test")); } catch { }
            sc.Doc.TestRefreshProfiles();
            MelonLogger.Msg($"[EMUI][ext] profiles: saved={saved}; set 77 then load -> {restored}; undo load -> {undoneLoad}");

            // 유휴: 창을 연 채 입력 없이 60초
            int windows = OpenWindowCount();
            int ticks0 = _ticksTotal, idle0 = _idleSkipsTotal, am0 = _actMouse, ak0 = _actKey, ao0 = _actOther;
            long alloc0 = _allocTotal; int allocFrames0 = _allocFramesTotal;
            until = Wait(60f); while (Time.unscaledTime < until) yield return null;
            MelonLogger.Msg($"[EMUI][ext] idle 60s with {windows} windows open: control ticks={_ticksTotal - ticks0}, skipped frames={_idleSkipsTotal - idle0}, EMUI heap growth={_allocTotal - alloc0} B over {_allocFramesTotal - allocFrames0} frames without GC; activity frames mouse={_actMouse - am0} key/button={_actKey - ak0} other={_actOther - ao0}; focused={Application.isFocused}");

            // 애니메이션 설정 (tween)
            float before = _ctx!.Config.AnimationSpeed;
            _ctx.Config.AnimationSpeed = 0f;
            float t0 = Time.unscaledTime; bool done = false;
            _ctx.Tween.TweenFloat(() => 0f, _ => { }, 1f, 1f, () => done = true);
            while (!done && Time.unscaledTime - t0 < 2f) yield return null;
            MelonLogger.Msg($"[EMUI][ext] animations off: 1s tween completed in {(Time.unscaledTime - t0) * 1000f:F0} ms");
            _ctx.Config.AnimationSpeed = before;
        }

        /// <summary>--emui-perf: 시작 15초 뒤 GC 후 관리 힙·EMUI 활성 모듈 수를 한 번 기록 (Hub-Linked 메모리 비교용).</summary>
        private System.Collections.IEnumerator MemReport() {
            float until = Time.unscaledTime + 15f;
            while (Time.unscaledTime < until) yield return null;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long managed = GC.GetTotalMemory(true);
            long mono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            int objs = UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            MelonLogger.Msg($"[EMUI][mem] mods={_mods.Count} windows={OpenWindowCount()} activeModules={_activeModules.Count} managedHeap={managed} monoUsed={mono} rectTransforms={objs}");
        }

        private static bool Overlap(RectTransform a, RectTransform b, out Vector2 center) {
            var ca = new Vector3[4]; var cb = new Vector3[4];
            a.GetWorldCorners(ca); b.GetWorldCorners(cb);
            float x0 = Math.Max(ca[0].x, cb[0].x), y0 = Math.Max(ca[0].y, cb[0].y), x1 = Math.Min(ca[2].x, cb[2].x), y1 = Math.Min(ca[2].y, cb[2].y);
            center = new Vector2((x0 + x1) / 2f, (y0 + y1) / 2f);
            return x1 - x0 > 20f && y1 - y0 > 20f;
        }

        /// <summary>EMUI 창들 사이의 앞뒤 판정만 봅니다. 다른 모드의 32767 차단막(예: UMM 창이 열려 있을 때)은 따로 기록합니다.</summary>
        private bool TopHit(Vector2 screen, O5Window expected) {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null) return false;
            var results = new List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(new UnityEngine.EventSystems.PointerEventData(es) { position = screen }, results);
            if (results.Count > 0 && !results[0].gameObject.transform.IsChildOf(_root!.transform))
                MelonLogger.Msg($"[EMUI][p3] raycast: foreign top-most target '{TransformPath(results[0].gameObject.transform)}' (order {results[0].sortingOrder}) — EMUI windows rank below it");
            var mine = results.FirstOrDefault(r => r.gameObject.transform.IsChildOf(_root!.transform));
            return mine.gameObject != null && mine.gameObject.transform.IsChildOf(expected.Rect);
        }

        private static string TransformPath(Transform t) {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 5; i++, t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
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

        // ================================================================== i18n · auto_persist

        /// <summary>창에 쓸 언어: 고정 언어 > (auto + 게임 언어 따르기) ADOFAI 언어 > 문서 default_lang.</summary>
        private string CurrentLanguage() => GameLanguage.Effective(_settings.Language, _settings.FollowGameLanguage, _gameLangTag);

        private string? ReadGameLanguage() {
            try {
                if (_gameLangRaw != null) { _gameLangLast = _gameLangRaw(); return GameLanguage.ToTag(Enum.ToObject(_gameLangField!.FieldType, _gameLangLast).ToString()); }
                return GameLanguage.ToTag(_gameLangField?.GetValue(null)?.ToString());
            }
            catch { return null; }
        }

        /// <summary>
        /// 정적 enum/int 필드를 박싱 없이 읽는 대리자 (FieldInfo.GetValue는 호출마다 할당). 4바이트 이하 정수형만.
        /// </summary>
        private static Func<int>? IntGetter(System.Reflection.FieldInfo? f) {
            if (f == null || !f.IsStatic) return null;
            var t = f.FieldType.IsEnum ? Enum.GetUnderlyingType(f.FieldType) : f.FieldType;
            if (t != typeof(int) && t != typeof(uint) && t != typeof(short) && t != typeof(ushort) && t != typeof(byte) && t != typeof(sbyte)) return null;
            try {
                var dm = new System.Reflection.Emit.DynamicMethod("emui_read_" + f.Name, typeof(int), Type.EmptyTypes, typeof(EmuiHostMod).Module, true);
                var il = dm.GetILGenerator();
                il.Emit(System.Reflection.Emit.OpCodes.Ldsfld, f);
                il.Emit(System.Reflection.Emit.OpCodes.Ret);
                return (Func<int>)dm.CreateDelegate(typeof(Func<int>));
            } catch { return null; }
        }

        /// <summary>1초마다 ADOFAI 언어를 확인하고, 바뀌었으면 언어를 따르는 열린 창을 다시 만듭니다.</summary>
        private void PollGameLanguage() {
            _nextLangPoll = Time.unscaledTime + 1f;
            if (_gameLangField == null) return;
            if (_gameLangRaw != null) {
                int raw;
                try { raw = _gameLangRaw(); } catch { return; }
                if (raw == _gameLangLast) return; // 바뀌지 않았으면 문자열을 만들지 않습니다.
            }
            var tag = ReadGameLanguage();
            if (tag == _gameLangTag) return;
            var before = CurrentLanguage();
            _gameLangTag = tag;
            if (CurrentLanguage() == before) return;
            MelonLogger.Msg($"[EMUI] Game language changed -> {tag ?? "?"}; refreshing EMUI windows.");
            ReopenDocWindows();
            _launcherDirty = true;
        }

        private static string ModDataDir(ModEntry e) =>
            Path.Combine(Path.Combine(MelonEnvironment.UserDataDirectory, "EMUI"), SafeFileName(e.D.ModId));

        private static string PersistPath(ModEntry e) => Path.Combine(ModDataDir(e), "settings.json");

        private static string SafeFileName(string s) {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        /// <summary>
        /// 창 문서: 핫 리로드 원문 → binary_layout(.emuib) → .emui 원문 순. .emuib는 빌드 때 검증되었으므로 해석·검증을 건너뜁니다.
        /// 손상된 .emuib는 .emui 오류처럼 진단으로 보고합니다.
        /// </summary>
        private static EmuiDocument LoadDoc(ModEntry e, DiagnosticBag bag) {
            if (e.SourceOverride == null && e.Generated is IEmuiBinaryWindow bw) {
                var bytes = bw.Binary;
                if (bytes != null && bytes.Length > 0) {
                    try { return EMUI.Format.Binary.EmuibReader.Read(bytes, e.D.ModId + ".emuib"); }
                    catch (FormatException ex) { bag.Add(EmuiDiagnosticCodes.Syntax, 1, 1, ex.Message); }
                }
            }
            return EmuiDocument.Load(e.SourceOverride ?? e.Generated!.Source, e.D.ModId + ".emui", bag);
        }

        private static EmuiDocument? ParseForPersist(ModEntry e) {
            var bag = new DiagnosticBag(e.D.ModId + ".emui");
            var doc = LoadDoc(e, bag);
            return bag.HasErrors ? null : doc;
        }

        /// <summary>auto_persist: 등록 시 저장값을 불러옵니다. 모드 검증에 거부된 값은 기본값을 유지합니다.</summary>
        private int LoadPersist(ModEntry e) {
            if (e.Generated == null || e.Generated.PersistSlots.Count == 0) return 0;
            var path = PersistPath(e);
            if (!File.Exists(path)) return 0;
            try {
                var doc = ParseForPersist(e);
                if (doc == null) return 0;
                var rejected = new List<string>();
                int n = PersistLogic.Load(e.Generated, doc, File.ReadAllText(path, Encoding.UTF8), rejected);
                if (rejected.Count > 0) MelonLogger.Warning($"[EMUI] '{e.D.ModId}' 저장값 중 적용하지 않은 항목: {string.Join(", ", rejected)}");
                return n;
            } catch (Exception ex) {
                MelonLogger.Error($"[EMUI] '{e.D.ModId}' 저장값 불러오기 실패: {ex}");
                return 0;
            }
        }

        /// <summary>값이 확정될 때마다 0.5초 뒤 저장 (디바운스).</summary>
        private void SchedulePersist(ModEntry e) {
            if (e.Generated == null || e.Generated.PersistSlots.Count == 0) return;
            e.SaveDue = Time.unscaledTime + 0.5f;
        }

        private void FlushPersist(ModEntry e) {
            if (e.SaveDue < 0f) return;
            e.SaveDue = -1f;
            try {
                var doc = ParseForPersist(e);
                if (doc == null) return;
                var path = PersistPath(e);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, PersistLogic.Save(e.Generated!, doc), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            } catch (Exception ex) {
                MelonLogger.Warning($"[EMUI] '{e.D.ModId}' 설정 저장 실패: {ex.Message}");
            }
        }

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
            // 창이 내용을 잘라 내므로, 긴 줄은 줄바꿈하고 넘치면 스크롤합니다.
            var (_, content, _) = O5Factory.ScrollView(_ctx!, _profilerWin.Content, spacing: 4f);
            var row = O5Factory.Row(_ctx!, content, 260f);
            _profilerText = O5Factory.ControlText(_ctx!, row, _ctx!.Theme.FontSizeBody * 0.9f);
            _profilerText.textWrappingMode = TMPro.TextWrappingModes.Normal;
            _profilerText.alignment = TMPro.TextAlignmentOptions.TopLeft;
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
                var current = LoadDoc(e, new DiagnosticBag(null));
                var reason = HotReloadCompat.Check(current, next);
                if (reason != null) { MelonLogger.Warning($"[EMUI] Hot reload 거부 ('{modId}'): {reason} → 리빌드 필요"); continue; }
                e.SourceOverride = text;
                RebuildWindow(e);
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
