// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Reflection;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Host.Logic;

namespace EMUI.Core.Tests;

public class PlacementTests {
    private const float W = 1920, H = 1080;

    [Fact]
    public void Clamp_keeps_window_inside_canvas() {
        var r = WindowPlacement.Clamp(new WinRect(2000, -900, 400, 300), W, H);
        Assert.Equal(W / 2 - 200, r.X);
        Assert.Equal(-H / 2 + 150, r.Y);
    }

    [Fact]
    public void Oversized_window_aligns_top_left() {
        var r = WindowPlacement.Clamp(new WinRect(0, 0, 3000, 2000), W, H);
        Assert.Equal(-W / 2 + 1500, r.X);
        Assert.Equal(H / 2 - 1000, r.Y);
    }

    [Fact]
    public void New_windows_cascade_without_overlapping_corners() {
        var placed = new List<WinRect>();
        for (int i = 0; i < 5; i++) placed.Add(WindowPlacement.PlaceNew(400, 300, placed, W, H));
        for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
                Assert.False(Math.Abs(placed[i].Left - placed[j].Left) < 1 && Math.Abs(placed[i].Top - placed[j].Top) < 1);
        Assert.All(placed, p => Assert.True(p.Left >= -W / 2 && p.Right <= W / 2 && p.Bottom >= -H / 2 && p.Top <= H / 2));
    }

    [Fact]
    public void Tile_fills_grid_within_canvas() {
        var wins = Enumerable.Range(0, 10).Select(_ => new WinRect(0, 0, 300, 200)).ToList();
        var mins = wins.Select(_ => (100f, 80f)).ToList();
        var tiles = WindowPlacement.Tile(wins, mins, W, H);
        Assert.Equal(10, tiles.Count);
        Assert.All(tiles, t => Assert.True(t.Left >= -W / 2 - 0.01 && t.Right <= W / 2 + 0.01));
        Assert.Equal(4, tiles.Select(t => Math.Round(t.X)).Distinct().Count()); // ceil(sqrt(10)) = 4열
    }

    [Fact]
    public void Cascade_starts_top_left() {
        var r = WindowPlacement.Cascade(new[] { new WinRect(0, 0, 400, 300), new WinRect(0, 0, 400, 300) }, W, H);
        Assert.True(r[0].Left < r[1].Left && r[0].Top > r[1].Top);
        Assert.Equal(-W / 2 + 24, r[0].Left, 3);
    }
}

public class SettingsTests {
    [Fact]
    public void Round_trip() {
        var s = new HostSettings { UiScale = 1.25f, Theme = "light", Language = "ko", ToggleKey = "Ctrl+F9", DeveloperMode = true, EventDrivenTick = false };
        s.Pinned.Add("com.a");
        var b = HostSettings.FromJson(s.ToJson());
        Assert.Equal(1.25f, b.UiScale);
        Assert.Equal("light", b.Theme);
        Assert.Equal("ko", b.Language);
        Assert.Equal("Ctrl+F9", b.ToggleKey);
        Assert.True(b.DeveloperMode);
        Assert.False(b.EventDrivenTick);
        Assert.Equal(new[] { "com.a" }, b.Pinned);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"ui_scale\": 99, \"theme\": \"neon\", \"toggle_key\": \"Hyper+X\"}")]
    public void Bad_input_falls_back_to_defaults(string? json) {
        var s = HostSettings.FromJson(json);
        Assert.InRange(s.UiScale, HostSettings.MinScale, HostSettings.MaxScale);
        Assert.Equal("dark", s.Theme);
        Assert.Equal("Ctrl+Shift+F10", s.ToggleKey);
    }

    [Theory]
    [InlineData("Ctrl+Shift+F10", true, true, false, "F10")]
    [InlineData("alt+k", false, false, true, "K")]
    [InlineData("F9", false, false, false, "F9")]
    public void Key_combo_parsing(string text, bool ctrl, bool shift, bool alt, string key) {
        Assert.True(KeyCombo.TryParse(text, out var k));
        Assert.Equal((ctrl, shift, alt, key), (k.Ctrl, k.Shift, k.Alt, k.Key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Win+X")]
    public void Key_combo_rejects(string text) => Assert.False(KeyCombo.TryParse(text, out _));
}

public class DocLogicTests {
    private const string Doc = "[meta]\nformat = 1\nid = \"x\"\ndefault_lang = \"en\"\n[window]\ntitle = \"@t\"\n" +
                               "[widget.a]\nparent = \"root\"\ntype = \"toggle\"\n[widget.b]\nparent = \"root\"\ntype = \"slider\"\n" +
                               "[i18n.en]\nt = \"Title\"\nonly_en = \"E\"\n[i18n.ko]\nt = \"제목\"\n";

    private static EmuiDocument Load(string text) {
        var bag = new DiagnosticBag("x.emui");
        var d = EmuiDocument.Load(text, "x.emui", bag);
        Assert.False(bag.HasErrors, string.Join("\n", bag.Items));
        return d;
    }

    [Theory]
    [InlineData("@t", "auto", "Title")]
    [InlineData("@t", "ko", "제목")]
    [InlineData("@only_en", "ko", "E")]     // default_lang 폴백
    [InlineData("@missing", "ko", "@missing")]
    [InlineData("@@lit", "ko", "@lit")]
    [InlineData("plain", "ko", "plain")]
    public void Text_resolution(string raw, string lang, string expected) =>
        Assert.Equal(expected, TextResolver.Resolve(Load(Doc), raw, lang));

    [Fact]
    public void Hot_reload_allows_property_changes() =>
        Assert.Null(HotReloadCompat.Check(Load(Doc), Load(Doc.Replace("type = \"slider\"", "type = \"slider\"\nmin = 1\nmax = 5"))));

    [Fact]
    public void Hot_reload_rejects_id_and_type_changes() {
        Assert.Contains("추가", HotReloadCompat.Check(Load(Doc), Load(Doc.Replace("[i18n.en]", "[widget.c]\nparent = \"root\"\ntype = \"toggle\"\n[i18n.en]")))!);
        Assert.Contains("타입 변경", HotReloadCompat.Check(Load(Doc), Load(Doc.Replace("type = \"toggle\"", "type = \"button\"")))!);
    }

    [Fact]
    public void Hot_reload_rejects_section_reorder() {
        var swapped = Doc.Replace("[widget.a]\nparent = \"root\"\ntype = \"toggle\"\n[widget.b]\nparent = \"root\"\ntype = \"slider\"\n",
                                  "[widget.b]\nparent = \"root\"\ntype = \"slider\"\n[widget.a]\nparent = \"root\"\ntype = \"toggle\"\n");
        Assert.Contains("슬롯", HotReloadCompat.Check(Load(Doc), Load(swapped))!);
    }
}

/// <summary>
/// Bridge 계약 동결 검사 (RUNTIME_AND_COMPLIANCE.md §4): 기준선(api/EMUI.Bridge.1.txt)의 공개 멤버가 삭제·변경되면 실패합니다.
/// 추가된 멤버는 EMUI_UPDATE_API=1로 기준선에 반영합니다.
/// </summary>
public class BridgeApiTests {
    private static string Root => typeof(BridgeApiTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "EmuiRepoRoot").Value!;

    public static List<string> Surface(Assembly asm) {
        var lines = new List<string>();
        const BindingFlags F = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        string N(Type t) => t.IsGenericType ? t.Namespace + "." + t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(N)) + ">" : (t.FullName ?? t.Name);
        foreach (var t in asm.GetExportedTypes()) {
            var kind = t.IsInterface ? "interface" : t.IsEnum ? "enum" : t.IsValueType ? "struct" : "class";
            lines.Add($"{kind} {N(t)}" + (t.BaseType != null && t.BaseType != typeof(object) && !t.IsValueType ? " : " + N(t.BaseType) : ""));
            foreach (var c in t.GetConstructors(F)) lines.Add($"{N(t)}::.ctor({string.Join(", ", c.GetParameters().Select(p => N(p.ParameterType)))})");
            foreach (var p in t.GetProperties(F)) lines.Add($"{N(t)}::{p.Name} : {N(p.PropertyType)} {{{(p.GetMethod?.IsPublic == true ? " get;" : "")}{(p.SetMethod?.IsPublic == true ? " set;" : "")} }}");
            foreach (var f in t.GetFields(F)) if (!f.IsSpecialName) lines.Add($"{N(t)}::{f.Name} : {N(f.FieldType)}{(f.IsLiteral ? " = " + f.GetRawConstantValue() : "")}");
            foreach (var e in t.GetEvents(F)) lines.Add($"{N(t)}::event {e.Name} : {N(e.EventHandlerType!)}");
            foreach (var m in t.GetMethods(F).Where(m => !m.IsSpecialName))
                lines.Add($"{N(t)}::{m.Name}({string.Join(", ", m.GetParameters().Select(p => N(p.ParameterType)))}) : {N(m.ReturnType)}");
        }
        return lines.Distinct().OrderBy(l => l, StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void Bridge_public_api_is_additive_only() {
        var path = Path.Combine(Root, "api", $"EMUI.Bridge.{EmuiContract.Major}.txt");
        var current = Surface(typeof(EmuiRegistry).Assembly);
        if (Environment.GetEnvironmentVariable("EMUI_UPDATE_API") == "1" || !File.Exists(path)) {
            File.WriteAllLines(path, current);
            return;
        }
        var baseline = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
        var removed = baseline.Except(current).ToList();
        Assert.True(removed.Count == 0, "Bridge 계약에서 삭제·변경된 공개 API (같은 major에서는 금지):\n" + string.Join("\n", removed));
        var added = current.Except(baseline).ToList();
        Assert.True(added.Count == 0, "기준선에 없는 공개 API가 추가되었습니다. 의도한 추가면 EMUI_UPDATE_API=1로 api/ 기준선을 갱신하세요:\n" + string.Join("\n", added));
    }
}
