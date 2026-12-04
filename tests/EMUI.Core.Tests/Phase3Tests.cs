// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Host.Logic;

namespace EMUI.Core.Tests;

public class HotkeyLogicTests {
    private static KeyValuePair<string, string> P(string k, string v) => new(k, v);

    [Fact]
    public void Same_combo_in_any_spelling_conflicts() {
        var c = HotkeyLogic.FindConflicts(new[] { P("a/x", "Ctrl+K"), P("b/y", "control+k"), P("c/z", "Ctrl+Shift+K") });
        Assert.Equal(new[] { "a/x", "b/y" }, c.OrderBy(x => x));
    }

    [Fact]
    public void Unbound_and_invalid_combos_never_conflict() {
        var c = HotkeyLogic.FindConflicts(new[] { P("a/x", ""), P("b/y", ""), P("c/z", "Ctrl+"), P("d/w", "Ctrl+") });
        Assert.Empty(c);
    }

    [Fact]
    public void Override_wins_and_empty_means_unbound() {
        var o = new Dictionary<string, string> { ["m/a"] = "Alt+P", ["m/b"] = "" };
        Assert.Equal("Alt+P", HotkeyLogic.Effective("m/a", "Ctrl+P", o));
        Assert.Equal("", HotkeyLogic.Effective("m/b", "Ctrl+P", o));
        Assert.Equal("Ctrl+P", HotkeyLogic.Effective("m/c", "Ctrl+P", o));
    }

    [Fact]
    public void Settings_round_trip_hotkeys_and_language_follow() {
        var s = new HostSettings { FollowGameLanguage = false, Theme = "high_contrast" };
        s.HotkeyOverrides["com.x/open"] = "Ctrl+Alt+O";
        s.HotkeyOverrides["com.x/off"] = "";
        var r = HostSettings.FromJson(s.ToJson());
        Assert.False(r.FollowGameLanguage);
        Assert.Equal("high_contrast", r.Theme);
        Assert.Equal("Ctrl+Alt+O", r.HotkeyOverrides["com.x/open"]);
        Assert.Equal("", r.HotkeyOverrides["com.x/off"]);
    }

    [Fact]
    public void Settings_drop_unparsable_hotkey_override() {
        var r = HostSettings.FromJson("{\"hotkeys\": {\"a/b\": \"Ctrl+\", \"a/c\": \"F5\"}}");
        Assert.False(r.HotkeyOverrides.ContainsKey("a/b"));
        Assert.Equal("F5", r.HotkeyOverrides["a/c"]);
    }
}

public class GameLanguageTests {
    [Theory]
    [InlineData("Korean", "ko")]
    [InlineData("ChineseSimplified", "zh-cn")]
    [InlineData("ChineseTraditional", "zh-tw")]
    [InlineData("Unknown", null)]
    [InlineData(null, null)]
    public void Maps_system_language(string? sys, string? tag) => Assert.Equal(tag, GameLanguage.ToTag(sys));

    [Theory]
    [InlineData("ko", true, "ja", "ko")]      // 사용자가 고정한 언어가 우선
    [InlineData("auto", true, "ja", "ja")]    // 자동 + 게임 언어 따르기
    [InlineData("auto", false, "ja", "auto")] // 따르기 꺼짐 → 문서 기본 언어
    [InlineData("auto", true, null, "auto")]  // 게임 언어를 모름
    public void Effective_language(string setting, bool follow, string? game, string expected) =>
        Assert.Equal(expected, GameLanguage.Effective(setting, follow, game));
}

public class PersistLogicTests {
    private const string Doc =
        "[meta]\nformat = 1\nid = \"p\"\n[window]\ntitle = \"P\"\n" +
        "[widget.tgl]\nparent = \"root\"\ntype = \"toggle\"\n" +
        "[widget.sld]\nparent = \"root\"\ntype = \"slider\"\nmin = 0\nmax = 10\n" +
        "[widget.txt]\nparent = \"root\"\ntype = \"input_field\"\n" +
        "[widget.dd]\nparent = \"root\"\ntype = \"dropdown\"\noptions = [\"a\", \"b\", \"c\"]\n" +
        "[widget.col]\nparent = \"root\"\ntype = \"color_picker\"\n" +
        "[widget.notsaved]\nparent = \"root\"\ntype = \"toggle\"\n";

    private static EmuiDocument Load() {
        var bag = new DiagnosticBag("p.emui");
        var d = EmuiDocument.Load(Doc, "p.emui", bag);
        Assert.False(bag.HasErrors, string.Join("\n", bag.Items));
        return d;
    }

    /// <summary>슬롯 = .emui 노드 순서. notsaved는 Persist가 아님. sld는 5 초과를 거부(검증 롤백).</summary>
    private sealed class FakeWindow : IEmuiGeneratedWindow {
        public FakeWindow(EmuiDocument doc) {
            _slot = doc.Nodes.ToDictionary(n => n.Id, n => n.IdSlot);
            PersistSlots = new[] { "tgl", "sld", "txt", "dd", "col" }.Select(i => _slot[i]).ToArray();
        }
        private readonly Dictionary<string, int> _slot;
        public bool Tgl, NotSaved; public double Sld = 1; public string Txt = ""; public int Dd; public uint Col = 0xFF0000FF;
        public int S(string id) => _slot[id];

        public EmuiModDescriptor Descriptor { get; } = new("p", "P");
        public string Source => Doc;
        public IReadOnlyList<int> PersistSlots { get; }
        public bool GetBool(int s) => s == S("tgl") ? Tgl : NotSaved;
        public bool SetBool(int s, bool v) { if (s == S("tgl")) Tgl = v; else NotSaved = v; return true; }
        public double GetNumber(int s) => Sld;
        public bool SetNumber(int s, double v) { if (v > 5) return false; Sld = v; return true; }
        public string GetString(int s) => Txt;
        public bool SetString(int s, string v) { Txt = v; return true; }
        public int GetIndex(int s) => Dd;
        public bool SetIndex(int s, int v) { Dd = v; return true; }
        public uint GetColor(int s) => Col;
        public bool SetColor(int s, uint v) { Col = v; return true; }
        public object? GetObject(int s) => null;
        public void Invoke(int s) { }
        public bool IsEnabled(int s) => true;
        public bool IsVisible(int s) => true;
        public void ResetAllToDefaults() { }
        public void DynamicBind(EmuiBindContext ui) { }
    }

    [Fact]
    public void Round_trip_all_kinds() {
        var doc = Load();
        var a = new FakeWindow(doc) { Tgl = true, Sld = 2.5, Txt = "say \"hi\"\n\ttab", Dd = 2, Col = 0x11223344, NotSaved = true };
        var json = PersistLogic.Save(a, doc);
        Assert.DoesNotContain("notsaved", json);
        var b = new FakeWindow(doc);
        Assert.Equal(5, PersistLogic.Load(b, doc, json));
        Assert.True(b.Tgl);
        Assert.Equal(2.5, b.Sld);
        Assert.Equal("say \"hi\"\n\ttab", b.Txt);
        Assert.Equal(2, b.Dd);
        Assert.Equal(0x11223344u, b.Col);
        Assert.False(b.NotSaved);
    }

    [Fact]
    public void Rejected_and_mistyped_values_are_skipped() {
        var doc = Load();
        var w = new FakeWindow(doc);
        var rejected = new List<string>();
        int n = PersistLogic.Load(w, doc, "{\"tgl\": \"yes\", \"sld\": 9, \"txt\": \"ok\", \"col\": \"#zz\", \"unknown\": 1}", rejected);
        Assert.Equal(1, n);
        Assert.Equal("ok", w.Txt);
        Assert.Equal(1, w.Sld); // 검증 거부 → 기본값 유지
        Assert.Equal(new[] { "col", "sld", "tgl" }, rejected.OrderBy(x => x));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void Bad_file_applies_nothing(string? json) {
        var doc = Load();
        Assert.Equal(0, PersistLogic.Load(new FakeWindow(doc), doc, json));
    }
}

public class AnchoredPlacementTests {
    private const float W = 1920, H = 1080;

    [Fact]
    public void New_window_opens_one_step_down_right_of_anchor() {
        var launcher = new WinRect(0, 0, 360, 440);
        var r = WindowPlacement.PlaceNew(520, 440, new[] { launcher }, W, H, launcher);
        Assert.Equal(launcher.Left + WindowPlacement.CascadeStep, r.Left, 3);
        Assert.Equal(launcher.Top - WindowPlacement.CascadeStep, r.Top, 3);
    }

    [Fact]
    public void Next_windows_keep_stepping_instead_of_stacking() {
        var launcher = new WinRect(0, 0, 360, 440);
        var placed = new List<WinRect> { launcher };
        for (int i = 0; i < 3; i++) placed.Add(WindowPlacement.PlaceNew(400, 300, placed, W, H, launcher));
        var lefts = placed.Skip(1).Select(p => Math.Round(p.Left)).ToList();
        Assert.Equal(lefts.Count, lefts.Distinct().Count());
        Assert.All(placed.Skip(1), p => Assert.True(p.Left > launcher.Left));
    }

    [Fact]
    public void Anchor_near_edge_is_clamped_on_screen() {
        var anchor = new WinRect(W / 2 - 100, -H / 2 + 100, 200, 200);
        var r = WindowPlacement.PlaceNew(500, 400, new[] { anchor }, W, H, anchor);
        Assert.True(r.Right <= W / 2 + 0.01f && r.Bottom >= -H / 2 - 0.01f);
    }
}

public class LauncherTextTests {
    [Fact]
    public void Mod_line_shows_name_author_version() =>
        Assert.Equal("Speed Mod (by musicmark | v1.2.0)", LauncherText.ModLine("Speed Mod", "musicmark", "1.2.0"));

    [Fact]
    public void Long_name_and_author_are_cut_with_dots() {
        var line = LauncherText.ModLine(new string('N', 40), new string('A', 30), "v2.0");
        Assert.Equal(new string('N', LauncherText.MaxName) + "... (by " + new string('A', LauncherText.MaxAuthor) + "... | v2.0)", line);
    }

    [Fact]
    public void Missing_meta_has_placeholders() =>
        Assert.Equal("X (by 알 수 없음 | v?)", LauncherText.ModLine("X", null, " "));

    [Fact]
    public void Open_on_start_round_trips() {
        Assert.True(new HostSettings().OpenOnStart);
        var s = new HostSettings { OpenOnStart = false };
        Assert.False(HostSettings.FromJson(s.ToJson()).OpenOnStart);
    }
}
