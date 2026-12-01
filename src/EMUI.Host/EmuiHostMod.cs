// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EMUI.Bridge;
using EMUI.Host;
using MelonLoader;
using O5Kit.Core;
using O5Kit.Factory;
using O5Kit.Input;
using UnityEngine;

[assembly: MelonInfo(typeof(EmuiHostMod), "EMUI.Host", EmuiHostMod.HostVersion, "musicmark; O5Kit authors (modlist-org)")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Host {
    /// <summary>
    /// Phase 0 워킹 스켈레톤 Host: 단일 런처 바 + 모드별 창(지연 마운트/닫힘 시 언마운트) + modded 로그 표기. 런처와 창은 레벨 플레이 중에도 동작합니다.
    /// </summary>
    public sealed class EmuiHostMod : MelonMod, IEmuiHostSink {
        public const string HostVersion = "0.1.0";

        private sealed class ModEntry {
            public ModEntry(IEmuiWindowProvider provider) { Provider = provider; }
            public IEmuiWindowProvider Provider { get; }
            public O5Window? Window;
            public readonly List<O5Object> Controls = new List<O5Object>();
            public bool Compatible => EmuiContract.Satisfies(Provider.Descriptor.RequiredContract);
        }

        private readonly List<ModEntry> _mods = new List<ModEntry>();
        private readonly List<O5Object> _launcherControls = new List<O5Object>();
        private readonly List<GameObject> _launcherRows = new List<GameObject>();

        private O5Context? _ctx;
        private O5WindowManager? _windows;
        private GameObject? _root;
        private O5Window? _launcher;
        private RectTransform? _launcherContent;
        private bool _launcherDirty;

        // 성능 기준선 (--emui-perf 실행 인자로 활성화). Unity Mono에서는 GC.GetAllocatedBytesForCurrentThread가 0만 반환해 할당량은 Unity Profiler로 측정합니다.
        private bool _perf;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _perfMsSum;
        private int _perfFrames;
        private float _perfNextLog;
        private float _openAllAt;

        public override void OnInitializeMelon() {
            ModdedLogFlag.Emit("EMUI Host", HostVersion);
            var args = Environment.GetCommandLineArgs();
            _perf = args.Any(a => string.Equals(a, "--emui-perf", StringComparison.OrdinalIgnoreCase));
            // 테스트용: 시작 후 런처와 모든 모드 창을 자동으로 열어 다중 창 성능을 측정합니다.
            _openAllAt = args.Any(a => string.Equals(a, "--emui-open-all", StringComparison.OrdinalIgnoreCase)) ? 5f : -1f;

            _ctx = new O5Context(config: new O5Config { UIScale = 1f }, theme: O5Theme.Dark);
            _root = new GameObject("EMUI.Host");
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _windows = O5WindowManager.Create(_ctx, _root.transform, "EMUI.Windows");

            _launcher = _windows.Create(new O5WindowOptions {
                Id = "emui.launcher",
                Title = "EMUI",
                Size = new Vector2(320f, 360f),
                MinSize = new Vector2(240f, 200f),
                Resizable = true,
            });
            _launcher.CloseRequested += w => w.Rect.gameObject.SetActive(false);
            _launcher.Rect.gameObject.SetActive(false);
            var (_, content, _) = O5Factory.ScrollView(_ctx, _launcher.Content, spacing: 6f);
            _launcherContent = content;

            if (!EmuiRegistry.AttachHost(this, HostVersion)) {
                MelonLogger.Error($"[EMUI] Another EMUI Host ({EmuiRegistry.HostVersion}) is already attached. This copy stays idle.");
                return;
            }
            _launcherDirty = true;
            MelonLogger.Msg($"[EMUI] Host {HostVersion} ready (Bridge contract {EmuiContract.Version}). Toggle: Ctrl+Shift+F10");
        }

        // --- IEmuiHostSink -------------------------------------------------

        public void OnRegistered(IEmuiWindowProvider provider) {
            _mods.Add(new ModEntry(provider));
            _launcherDirty = true;
            var d = provider.Descriptor;
            if (EmuiContract.Satisfies(d.RequiredContract))
                MelonLogger.Msg($"[EMUI] Registered '{d.ModId}' ({d.DisplayName})");
            else
                MelonLogger.Warning($"[EMUI] '{d.ModId}' requires EMUI contract {d.RequiredContract}, installed {EmuiContract.Version}. EMUI update needed.");
        }

        public void OnUnregistered(IEmuiWindowProvider provider) {
            int i = _mods.FindIndex(m => ReferenceEquals(m.Provider, provider));
            if (i < 0) return;
            CloseWindow(_mods[i]);
            _mods.RemoveAt(i);
            _launcherDirty = true;
            MelonLogger.Msg($"[EMUI] Unregistered '{provider.Descriptor.ModId}'");
        }

        // --- Frame loop ----------------------------------------------------

        public override void OnUpdate() {
            if (_ctx == null || _windows == null || _root == null) return;
            if (_perf) _sw.Restart();

            if (IsToggleComboPressed()) ToggleLauncher();
            if (_openAllAt >= 0f && Time.unscaledTime >= _openAllAt) {
                _openAllAt = -1f;
                if (_launcher != null && !_launcher.Rect.gameObject.activeSelf) ToggleLauncher();
                foreach (var m in _mods.ToArray()) if (m.Compatible && m.Window == null) ToggleWindow(m);
                MelonLogger.Msg($"[EMUI] --emui-open-all: opened launcher + {_mods.Count(m => m.Window != null)} mod windows");
            }
            if (_launcherDirty) RebuildLauncher();
            O5Object.TickAll();
            _ctx.Shapes.Tick(_windows.Canvas.Canvas.scaleFactor);
            _ctx.Tooltip.Tick();

            if (_perf) {
                _sw.Stop();
                _perfMsSum += _sw.Elapsed.TotalMilliseconds;
                _perfFrames++;
                if (Time.unscaledTime >= _perfNextLog) {
                    int open = _mods.Count(m => m.Window != null) + (_launcher != null && _launcher.Rect.gameObject.activeSelf ? 1 : 0);
                    MelonLogger.Msg($"[EMUI][perf] windows={open} frames={_perfFrames} avgUpdateMs={_perfMsSum / Math.Max(1, _perfFrames):F4}");
                    _perfMsSum = 0; _perfFrames = 0;
                    _perfNextLog = Time.unscaledTime + 10f;
                }
            }
        }

        private static bool IsToggleComboPressed() =>
            O5Input.GetKeyDown(KeyCode.F10)
            && (O5Input.GetKey(KeyCode.LeftControl) || O5Input.GetKey(KeyCode.RightControl))
            && (O5Input.GetKey(KeyCode.LeftShift) || O5Input.GetKey(KeyCode.RightShift));

        private void ToggleLauncher() {
            if (_launcher == null) return;
            var go = _launcher.Rect.gameObject;
            go.SetActive(!go.activeSelf);
            if (go.activeSelf) _launcher.BringToFront();
        }

        private void RebuildLauncher() {
            _launcherDirty = false;
            if (_ctx == null || _launcherContent == null) return;
            foreach (var c in _launcherControls) c.Dispose();
            _launcherControls.Clear();
            foreach (var r in _launcherRows) if (r) UnityEngine.Object.Destroy(r);
            _launcherRows.Clear();

            foreach (var entry in _mods) {
                var e = entry;
                var d = e.Provider.Descriptor;
                var row = O5Factory.Row(_ctx, _launcherContent);
                _launcherRows.Add(row.gameObject);
                string label = !e.Compatible ? $"{d.DisplayName}  (EMUI 업데이트 필요: {d.RequiredContract})"
                             : e.Window != null ? $"{d.DisplayName}  ●" : d.DisplayName;
                _launcherControls.Add(O5Factory.Button(_ctx, row, "launch_" + d.ModId, o => {
                    o.Text = label;
                    o.OnClick = () => { if (e.Compatible) ToggleWindow(e); };
                }));
            }
        }

        // --- Mod windows: 열 때 마운트, 닫을 때 언마운트 ---------------------

        private void ToggleWindow(ModEntry e) {
            if (e.Window != null) { CloseWindow(e); return; }
            if (_ctx == null || _windows == null) return;
            var d = e.Provider.Descriptor;
            var win = _windows.Create(new O5WindowOptions {
                Id = "emui.mod." + d.ModId,
                Title = d.DisplayName,
                Size = new Vector2(d.Width, d.Height),
                MinSize = new Vector2(240f, 160f),
                Resizable = true,
            });
            e.Window = win;
            win.CloseRequested += _ => CloseWindow(e);
            var (_, content, _) = O5Factory.ScrollView(_ctx, win.Content, spacing: 6f);
            try {
                e.Provider.Build(new O5WindowBuilder(_ctx, content, d.ModId, e.Controls));
            } catch (Exception ex) {
                MelonLogger.Error($"[EMUI] '{d.ModId}' Build threw, closing its window: {ex}");
                CloseWindow(e);
                return;
            }
            win.BringToFront();
            _launcherDirty = true;
        }

        private void CloseWindow(ModEntry e) {
            if (e.Window == null) return;
            var win = e.Window;
            e.Window = null;
            foreach (var c in e.Controls) c.Dispose();
            e.Controls.Clear();
            _windows?.Destroy(win);
            try { e.Provider.OnClosed(); }
            catch (Exception ex) { MelonLogger.Error($"[EMUI] '{e.Provider.Descriptor.ModId}' OnClosed threw: {ex}"); }
            _launcherDirty = true;
        }

        public override void OnDeinitializeMelon() {
            EmuiRegistry.DetachHost(this);
            // 게임 종료 중에는 Unity가 오브젝트를 먼저 파괴할 수 있으므로(Phase 0에서 NRE 확인),
            // 각 단계를 독립적으로 보호하고 실패해도 나머지 정리를 계속합니다.
            foreach (var m in _mods) SafeCleanup(() => CloseWindow(m));
            foreach (var c in _launcherControls) SafeCleanup(c.Dispose);
            SafeCleanup(() => _windows?.Dispose());
            SafeCleanup(() => _ctx?.Dispose());
            SafeCleanup(() => { if (_root) UnityEngine.Object.Destroy(_root); });
        }

        private static void SafeCleanup(Action step) {
            try { step(); }
            catch (Exception e) { MelonLogger.Msg($"[EMUI] cleanup skipped ({e.GetType().Name}); objects already destroyed by shutdown."); }
        }
    }
}
