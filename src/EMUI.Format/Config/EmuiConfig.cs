// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using EMUI.Format.Toml;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Format.Config {
    public enum BuildMode { HubLinked, SourceEmbedded }

    /// <summary>값이 어느 계층에서 정해졌는지 (spec/EMUI_CONFIG.md §1).</summary>
    public enum FeatureSource { Unset, Preset, Config, Project, AutoDetect }

    public sealed class FeatureState {
        public FeatureState(string name) { Name = name; }
        public string Name { get; }
        public bool Enabled { get; internal set; }
        public FeatureSource Source { get; internal set; }
        /// <summary>3·4단계(emui.conf 개별 / csproj)에서 명시적으로 정해졌는지.</summary>
        public bool Explicit => Source == FeatureSource.Config || Source == FeatureSource.Project;
    }

    /// <summary>최종 피처 집합 (EMUI.Build가 계산해 emui.resolved.json으로 기록).</summary>
    public sealed class ResolvedConfig {
        public BuildMode Mode { get; internal set; } = BuildMode.HubLinked;
        public string Preset { get; internal set; } = "none";
        public bool AutoDetect { get; internal set; }
        public SortedDictionary<string, FeatureState> Controls { get; } = new SortedDictionary<string, FeatureState>(StringComparer.Ordinal);
        public SortedDictionary<string, FeatureState> Systems { get; } = new SortedDictionary<string, FeatureState>(StringComparer.Ordinal);
        public SortedDictionary<string, FeatureState> Optimize { get; } = new SortedDictionary<string, FeatureState>(StringComparer.Ordinal);

        public bool IsEnabled(string feature) =>
            (Controls.TryGetValue(feature, out var c) && c.Enabled) || (Systems.TryGetValue(feature, out var s) && s.Enabled);

        /// <summary>source-embedded 모드에서만 정의되는 전처리 심볼.</summary>
        public IReadOnlyList<string> DefineConstants {
            get {
                var list = new List<string>();
                if (Mode != BuildMode.SourceEmbedded) return list;
                foreach (var f in Controls.Values.Concat(Systems.Values)) if (f.Enabled) list.Add("EMUI_USE_" + f.Name.ToUpperInvariant());
                foreach (var f in Optimize.Values) if (f.Enabled) list.Add(EmuiFeatures.OptimizeSymbol(f.Name));
                return list;
            }
        }

        public string ToJson() {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"format\": 1,\n");
            sb.Append("  \"mode\": \"").Append(Mode == BuildMode.HubLinked ? "hub-linked" : "source-embedded").Append("\",\n");
            sb.Append("  \"preset\": \"").Append(Preset).Append("\",\n");
            sb.Append("  \"auto_detect_from_emui\": ").Append(AutoDetect ? "true" : "false").Append(",\n");
            Section(sb, "controls", Controls); sb.Append(",\n");
            Section(sb, "systems", Systems); sb.Append(",\n");
            Section(sb, "optimize", Optimize); sb.Append(",\n");
            sb.Append("  \"defines\": [").Append(string.Join(", ", DefineConstants.Select(d => "\"" + d + "\""))).Append("]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        private static void Section(StringBuilder sb, string name, SortedDictionary<string, FeatureState> map) {
            sb.Append("  \"").Append(name).Append("\": {");
            sb.Append(string.Join(",", map.Values.Select(f => $"\n    \"{f.Name}\": {(f.Enabled ? "true" : "false")}")));
            sb.Append(map.Count > 0 ? "\n  }" : "}");
        }

        /// <summary>emui.resolved.json 읽기 (Generator용, 최소 JSON 파서).</summary>
        public static ResolvedConfig? FromJson(string json) {
            var root = MiniJson.Parse(json) as Dictionary<string, object?>;
            if (root == null) return null;
            var r = new ResolvedConfig();
            if (root.TryGetValue("mode", out var m) && m is string ms) r.Mode = ms == "source-embedded" ? BuildMode.SourceEmbedded : BuildMode.HubLinked;
            if (root.TryGetValue("preset", out var p) && p is string ps) r.Preset = ps;
            if (root.TryGetValue("auto_detect_from_emui", out var a) && a is bool ab) r.AutoDetect = ab;
            Load(root, "controls", r.Controls);
            Load(root, "systems", r.Systems);
            Load(root, "optimize", r.Optimize);
            return r;
        }

        private static void Load(Dictionary<string, object?> root, string name, SortedDictionary<string, FeatureState> map) {
            if (!root.TryGetValue(name, out var o) || !(o is Dictionary<string, object?> d)) return;
            foreach (var kv in d) map[kv.Key] = new FeatureState(kv.Key) { Enabled = kv.Value is bool b && b, Source = FeatureSource.Config };
        }
    }

    /// <summary>피처·프리셋 정의 (spec/EMUI_CONFIG.md §3~5).</summary>
    public static class EmuiFeatures {
        public static readonly IReadOnlyList<string> Controls = new[] {
            "label", "button", "toggle", "slider", "input_field", "dropdown", "multi_dropdown", "segmented",
            "color_picker", "virtual_list", "separator", "card",
        };
        public static readonly IReadOnlyList<string> Systems = new[] {
            "tween", "tooltip", "i18n", "conditional_ui", "math_eval", "auto_persist", "profiles", "undo_redo", "hotkey_manager", "fault_isolation",
        };
        public static readonly IReadOnlyDictionary<string, bool> OptimizeDefaults = new Dictionary<string, bool>(StringComparer.Ordinal) {
            ["lazy_mount"] = true, ["unmount_on_close"] = true, ["static_codegen"] = true, ["binary_layout"] = false,
            ["shared_resources"] = true, ["object_pool"] = true, ["event_driven_tick"] = true, ["sub_canvas_per_window"] = true,
            ["bundled_fonts"] = false,
        };
        /// <summary>source-embedded 전용 (hub-linked에서는 Host가 폰트를 공유하므로 무시, EMUI013).</summary>
        public static readonly IReadOnlyList<string> EmbeddedOnlyOptimize = new[] { "bundled_fonts" };
        /// <summary>Host 전역 최적화 (hub-linked에서는 무시, EMUI013).</summary>
        public static readonly IReadOnlyList<string> HostGlobalOptimize = new[] { "event_driven_tick", "shared_resources" };

        public static readonly IReadOnlyList<string> Presets = new[] { "none", "minimal", "standard", "rich", "full" };

        public static string OptimizeSymbol(string key) =>
            key == "sub_canvas_per_window" ? "EMUI_OPT_SUB_CANVAS" : "EMUI_OPT_" + key.ToUpperInvariant();

        public static IEnumerable<string> PresetFeatures(string preset) {
            var minimalC = new[] { "label", "button", "toggle" };
            var minimalS = new[] { "fault_isolation" };
            var standardC = minimalC.Concat(new[] { "slider", "input_field", "dropdown", "separator" });
            var standardS = new[] { "fault_isolation", "tooltip", "conditional_ui", "auto_persist", "hotkey_manager" };
            var richC = standardC.Concat(new[] { "multi_dropdown", "segmented", "color_picker", "card", "virtual_list" });
            var richS = standardS.Concat(new[] { "i18n", "profiles", "undo_redo", "math_eval", "tween" });
            switch (preset) {
                case "minimal": return minimalC.Concat(minimalS);
                case "standard": return standardC.Concat(standardS);
                case "rich": return richC.Concat(richS);
                case "full": return Controls.Concat(Systems);
                default: return Enumerable.Empty<string>();
            }
        }
    }

    /// <summary>csproj 프로퍼티 입력 (spec/EMUI_CONFIG.md §6).</summary>
    public sealed class ProjectOverrides {
        public string? Preset { get; set; }
        /// <summary>"a;b;-c" 형식. '-'는 명시적 false.</summary>
        public string? Features { get; set; }
        public string? Optimize { get; set; }
    }

    /// <summary>emui.conf 해석기.</summary>
    public static class EmuiConfigResolver {
        /// <param name="confText">emui.conf 내용 (없으면 null → 기본값).</param>
        /// <param name="documents">자동 감지 및 EMUI003 검사 대상 .emui 문서.</param>
        public static ResolvedConfig Resolve(string? confText, string? confPath, ProjectOverrides? project,
                                             IReadOnlyList<EmuiDocument> documents, DiagnosticBag diag) {
            var r = new ResolvedConfig();
            foreach (var c in EmuiFeatures.Controls) r.Controls[c] = new FeatureState(c);
            foreach (var s in EmuiFeatures.Systems) r.Systems[s] = new FeatureState(s);
            foreach (var kv in EmuiFeatures.OptimizeDefaults) r.Optimize[kv.Key] = new FeatureState(kv.Key) { Enabled = kv.Value };
            var explicitOptimize = new Dictionary<string, (int line, int col)>(StringComparer.Ordinal);

            // 1~3: emui.conf
            if (confText != null) {
                var toml = TomlParser.Parse(confText, diag);
                var featureEntries = new List<(TomlEntry e, SortedDictionary<string, FeatureState> map, string section)>();
                foreach (var t in toml.Tables) {
                    var name = t.Name;
                    switch (name) {
                        case "":
                            foreach (var e in t.Entries) diag.Add(C.UnknownProperty, e.Line, e.Column, $"섹션 밖의 키 '{e.Key}'는 무시됩니다.");
                            break;
                        case "emui":
                            foreach (var e in t.Entries) {
                                if (e.Key == "format") {
                                    if (e.Value.Kind != TomlKind.Integer || e.Value.Integer != 1) diag.Add(C.FormatVersion, e.Line, e.Column, "emui.conf [emui] format은 1이어야 합니다.");
                                } else if (e.Key == "mode") {
                                    if (e.Value.Kind == TomlKind.String && e.Value.String == "hub-linked") r.Mode = BuildMode.HubLinked;
                                    else if (e.Value.Kind == TomlKind.String && e.Value.String == "source-embedded") r.Mode = BuildMode.SourceEmbedded;
                                    else diag.Add(C.InvalidValue, e.Value.Line, e.Value.Column, "mode는 \"hub-linked\" 또는 \"source-embedded\"여야 합니다.");
                                } else if (e.Key == "auto_detect_from_emui") {
                                    if (e.Value.Kind == TomlKind.Boolean) r.AutoDetect = e.Value.Boolean;
                                    else diag.Add(C.InvalidValue, e.Value.Line, e.Value.Column, "auto_detect_from_emui는 bool이어야 합니다.");
                                } else diag.Add(C.UnknownProperty, e.Line, e.Column, $"[emui]: 알 수 없는 키 '{e.Key}'.");
                            }
                            break;
                        case "preset":
                            foreach (var e in t.Entries) {
                                if (e.Key != "use") { diag.Add(C.UnknownProperty, e.Line, e.Column, $"[preset]: 알 수 없는 키 '{e.Key}'."); continue; }
                                if (e.Value.Kind != TomlKind.String || !EmuiFeatures.Presets.Contains(e.Value.String))
                                    diag.Add(C.InvalidValue, e.Value.Line, e.Value.Column, $"preset은 {string.Join(" / ", EmuiFeatures.Presets)} 중 하나여야 합니다.");
                                else r.Preset = e.Value.String;
                            }
                            break;
                        case "features.controls":
                            foreach (var e in t.Entries) featureEntries.Add((e, r.Controls, name));
                            break;
                        case "features.systems":
                            foreach (var e in t.Entries) featureEntries.Add((e, r.Systems, name));
                            break;
                        case "optimize":
                            foreach (var e in t.Entries) {
                                if (!r.Optimize.TryGetValue(e.Key, out var f)) { diag.Add(C.UnknownProperty, e.Line, e.Column, $"[optimize]: 알 수 없는 키 '{e.Key}'."); continue; }
                                if (e.Value.Kind != TomlKind.Boolean) { diag.Add(C.InvalidValue, e.Value.Line, e.Value.Column, $"'{e.Key}'는 bool이어야 합니다."); continue; }
                                f.Enabled = e.Value.Boolean; f.Source = FeatureSource.Config;
                                explicitOptimize[e.Key] = (e.Line, e.Column);
                            }
                            break;
                        default:
                            diag.Add(C.UnknownProperty, t.Line, 1, $"emui.conf: 알 수 없는 섹션 [{name}].");
                            break;
                    }
                }
                if (project?.Preset is string pp && pp.Length > 0) {
                    if (EmuiFeatures.Presets.Contains(pp)) r.Preset = pp;
                    else diag.Add(C.InvalidValue, 0, 0, $"EmuiPreset '{pp}'는 {string.Join(" / ", EmuiFeatures.Presets)} 중 하나여야 합니다.");
                }
                ApplyPreset(r);
                foreach (var (e, map, section) in featureEntries) {
                    if (!map.TryGetValue(e.Key, out var f)) { diag.Add(C.UnknownProperty, e.Line, e.Column, $"[{section}]: 알 수 없는 피처 '{e.Key}'."); continue; }
                    if (e.Value.Kind != TomlKind.Boolean) { diag.Add(C.InvalidValue, e.Value.Line, e.Value.Column, $"'{e.Key}'는 bool이어야 합니다."); continue; }
                    f.Enabled = e.Value.Boolean; f.Source = FeatureSource.Config;
                }
            } else {
                if (project?.Preset is string pp && EmuiFeatures.Presets.Contains(pp)) r.Preset = pp;
                ApplyPreset(r);
            }

            // 4: csproj
            if (project != null) {
                foreach (var (name, on) in SplitList(project.Features)) {
                    FeatureState? f = r.Controls.TryGetValue(name, out var c) ? c : r.Systems.TryGetValue(name, out var s) ? s : null;
                    if (f == null) { diag.Add(C.UnknownProperty, 0, 0, $"EmuiFeatures: 알 수 없는 피처 '{name}'."); continue; }
                    f.Enabled = on; f.Source = FeatureSource.Project;
                }
                foreach (var (name, on) in SplitList(project.Optimize)) {
                    if (!r.Optimize.TryGetValue(name, out var f)) { diag.Add(C.UnknownProperty, 0, 0, $"EmuiOptimize: 알 수 없는 최적화 옵션 '{name}'."); continue; }
                    f.Enabled = on; f.Source = FeatureSource.Project;
                    explicitOptimize[name] = (0, 0);
                }
            }

            // 5: 자동 감지 + EMUI003
            foreach (var doc in documents) {
                foreach (var feature in doc.UsedControls.Concat(doc.UsedSystems)) {
                    FeatureState? f = r.Controls.TryGetValue(feature, out var c) ? c : r.Systems.TryGetValue(feature, out var s) ? s : null;
                    if (f == null || f.Enabled) continue;
                    doc.FeatureSites.TryGetValue(feature, out var site);
                    if (f.Explicit)
                        diag.AddAt(doc.Path, C.FeatureDisabled, site.line, site.column, $"'{feature}'를 사용하지만 emui.conf/csproj에서 명시적으로 false로 지정되어 있습니다.");
                    else if (r.AutoDetect) { f.Enabled = true; f.Source = FeatureSource.AutoDetect; }
                    else
                        diag.AddAt(doc.Path, C.FeatureDisabled, site.line, site.column, $"'{feature}'를 사용하지만 비활성입니다 (emui.conf에서 켜거나 auto_detect_from_emui = true).");
                }
            }

            if (r.Mode == BuildMode.HubLinked)
                foreach (var key in EmuiFeatures.HostGlobalOptimize)
                    if (explicitOptimize.TryGetValue(key, out var at))
                        diag.Add(C.HostGlobalOptimize, at.line, at.col, $"'{key}'는 Host 전역 옵션이라 hub-linked 모드에서는 무시됩니다 (전역 EMUI 설정에서 변경).");
            if (r.Mode == BuildMode.HubLinked)
                foreach (var key in EmuiFeatures.EmbeddedOnlyOptimize)
                    if (explicitOptimize.TryGetValue(key, out var at))
                        diag.Add(C.HostGlobalOptimize, at.line, at.col, $"'{key}'는 source-embedded 전용이라 hub-linked 모드에서는 무시됩니다 (Host의 공유 폰트 사용).");
            return r;
        }

        private static void ApplyPreset(ResolvedConfig r) {
            foreach (var name in EmuiFeatures.PresetFeatures(r.Preset)) {
                FeatureState? f = r.Controls.TryGetValue(name, out var c) ? c : r.Systems.TryGetValue(name, out var s) ? s : null;
                if (f != null) { f.Enabled = true; f.Source = FeatureSource.Preset; }
            }
        }

        private static IEnumerable<(string name, bool on)> SplitList(string? list) {
            if (string.IsNullOrWhiteSpace(list)) yield break;
            foreach (var raw in list!.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                var s = raw.Trim();
                if (s.Length == 0) continue;
                if (s[0] == '-') yield return (s.Substring(1).Trim(), false);
                else yield return (s.TrimStart('+'), true);
            }
        }

        private static string FileName(string? path) =>
            path == null ? ".emui" : path.Replace('\\', '/').Split('/').Last();
    }
}
