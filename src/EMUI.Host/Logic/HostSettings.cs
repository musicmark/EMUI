// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EMUI.Format.Config;

namespace EMUI.Host.Logic {
    /// <summary>전역 EMUI 설정 (UserData/EMUI/host.json).</summary>
    public sealed class HostSettings {
        public const float MinScale = 0.5f, MaxScale = 2f;
        public static readonly string[] Themes = { "dark", "light", "overlayer" };

        public float UiScale { get; set; } = 1f;
        public string Theme { get; set; } = "dark";
        /// <summary>"auto" = 문서의 default_lang (ADOFAI 언어 동기화는 i18n 모듈에서).</summary>
        public string Language { get; set; } = "auto";
        public string ToggleKey { get; set; } = "Ctrl+Shift+F10";
        public bool DeveloperMode { get; set; }
        /// <summary>Host 전역 최적화: 열린 창이 없으면 틱을 건너뜀.</summary>
        public bool EventDrivenTick { get; set; } = true;
        public List<string> Pinned { get; } = new List<string>();

        public string ToJson() {
            var sb = new StringBuilder("{\n");
            sb.Append("  \"ui_scale\": ").Append(UiScale.ToString("0.###", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"theme\": ").Append(Q(Theme)).Append(",\n");
            sb.Append("  \"language\": ").Append(Q(Language)).Append(",\n");
            sb.Append("  \"toggle_key\": ").Append(Q(ToggleKey)).Append(",\n");
            sb.Append("  \"developer_mode\": ").Append(DeveloperMode ? "true" : "false").Append(",\n");
            sb.Append("  \"event_driven_tick\": ").Append(EventDrivenTick ? "true" : "false").Append(",\n");
            sb.Append("  \"pinned\": [").Append(string.Join(", ", Pinned.Select(Q))).Append("]\n}\n");
            return sb.ToString();
        }

        /// <summary>손상되었거나 일부만 있는 파일도 읽을 수 있는 값만 반영하고 나머지는 기본값을 유지합니다.</summary>
        public static HostSettings FromJson(string? json) {
            var s = new HostSettings();
            if (string.IsNullOrWhiteSpace(json) || !(MiniJson.Parse(json!) is Dictionary<string, object?> d)) return s;
            if (d.TryGetValue("ui_scale", out var sc) && sc is double dv) s.UiScale = (float)Math.Max(MinScale, Math.Min(MaxScale, dv));
            if (d.TryGetValue("theme", out var th) && th is string ts && Themes.Contains(ts)) s.Theme = ts;
            if (d.TryGetValue("language", out var la) && la is string ls && ls.Length > 0) s.Language = ls;
            if (d.TryGetValue("toggle_key", out var tk) && tk is string tks && KeyCombo.TryParse(tks, out _)) s.ToggleKey = tks;
            if (d.TryGetValue("developer_mode", out var dm) && dm is bool dmb) s.DeveloperMode = dmb;
            if (d.TryGetValue("event_driven_tick", out var et) && et is bool etb) s.EventDrivenTick = etb;
            if (d.TryGetValue("pinned", out var pn) && pn is List<object?> list) foreach (var p in list) if (p is string ps) s.Pinned.Add(ps);
            return s;
        }

        private static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>"Ctrl+Shift+F10" 같은 단축키 표기. 키 이름은 UnityEngine.KeyCode 이름과 같습니다.</summary>
    public sealed class KeyCombo {
        public bool Ctrl { get; private set; }
        public bool Shift { get; private set; }
        public bool Alt { get; private set; }
        public string Key { get; private set; } = "";

        public static bool TryParse(string text, out KeyCombo combo) {
            combo = new KeyCombo();
            if (string.IsNullOrWhiteSpace(text) || text.TrimEnd().EndsWith("+", StringComparison.Ordinal)) return false;
            var parts = text.Split('+').Select(p => p.Trim()).ToList();
            if (parts.Count == 0 || parts.Any(p => p.Length == 0)) return false;
            var last = parts[parts.Count - 1].ToLowerInvariant();
            if (last == "ctrl" || last == "control" || last == "shift" || last == "alt") return false;
            for (int i = 0; i < parts.Count - 1; i++) {
                switch (parts[i].ToLowerInvariant()) {
                    case "ctrl": case "control": combo.Ctrl = true; break;
                    case "shift": combo.Shift = true; break;
                    case "alt": combo.Alt = true; break;
                    default: return false;
                }
            }
            var key = parts[parts.Count - 1];
            if (key.Length == 0 || !char.IsLetterOrDigit(key[0])) return false;
            combo.Key = key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key.Substring(1);
            return true;
        }

        public override string ToString() =>
            (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + Key;
    }
}
