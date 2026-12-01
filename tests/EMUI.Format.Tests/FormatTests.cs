// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Reflection;
using EMUI.Format;
using EMUI.Format.Config;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Format.Tests;

internal static class Repo {
    public static string Root { get; } = typeof(Repo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .First(a => a.Key == "EmuiRepoRoot").Value!;
    public static string Path(params string[] parts) => System.IO.Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public static (EmuiDocument doc, DiagnosticBag bag) Load(string text, string path = "test.emui") {
        var bag = new DiagnosticBag(path);
        return (EmuiDocument.Load(text, path, bag), bag);
    }

    public static string Codes(DiagnosticBag bag) =>
        bag.Items.Count == 0 ? "none" : string.Join(" ", bag.Items.Select(d => d.Code).OrderBy(c => c, StringComparer.Ordinal));
}

public class TestVectorTests {
    public static IEnumerable<object[]> Vectors() =>
        Directory.GetFiles(Repo.Path("spec", "test-vectors", "format"), "*.emui").OrderBy(f => f).Select(f => new object[] { System.IO.Path.GetFileName(f) });

    [Theory]
    [MemberData(nameof(Vectors))]
    public void Vector_produces_expected_diagnostics(string file) {
        var text = File.ReadAllText(Repo.Path("spec", "test-vectors", "format", file));
        var header = text.Split('\n')[0];
        Assert.StartsWith("# expect: ", header);
        var expected = string.Join(" ", header.Substring("# expect: ".Length).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(c => c, StringComparer.Ordinal));
        var (_, bag) = Repo.Load(text, file);
        Assert.True(expected == Repo.Codes(bag), $"{file}: expected [{expected}] but got:\n" + string.Join("\n", bag.Items));
    }

    [Fact]
    public void Every_format_level_code_has_a_positive_vector() {
        var formatCodes = new[] { C.Syntax, C.Expression, C.Tree, C.FormatVersion, C.MissingDefaultLangKey, C.MissingTranslation,
            C.UnknownThemeToken, C.HexColor, C.SliderRange, C.UnknownType, C.UnknownProperty, C.InvalidValue, C.I18n, C.FloatEquality };
        var covered = Directory.GetFiles(Repo.Path("spec", "test-vectors", "format"), "*.emui")
            .SelectMany(f => File.ReadLines(f).First().Substring("# expect: ".Length).Split(' ')).ToHashSet();
        Assert.Empty(formatCodes.Where(c => !covered.Contains(c)));
    }
}

public class ExampleTests {
    private static (EmuiDocument doc, DiagnosticBag bag) Example() =>
        Repo.Load(File.ReadAllText(Repo.Path("spec", "examples", "settings.emui")), "settings.emui");

    [Fact]
    public void Settings_example_has_no_warnings_or_errors() {
        var (_, bag) = Example();
        Assert.Empty(bag.Items.Where(d => d.Severity != EmuiSeverity.Info));
    }

    [Fact]
    public void Sibling_order_follows_file_order_across_sections() {
        var (doc, _) = Example();
        Assert.Equal(new[] { "row_header", "sep_main", "sld_speed", "dd_mode", "card_advanced" }, doc.Roots.Select(n => n.Id));
        Assert.Equal(new[] { "tgl_enabled", "btn_reset" }, doc.Find("row_header")!.Children.Select(n => n.Id));
        Assert.Equal(new[] { "inp_tag" }, doc.Find("card_advanced")!.Children.Select(n => n.Id));
    }

    [Fact]
    public void Order_property_overrides_file_order() {
        var (doc, bag) = Repo.Load(File.ReadAllText(Repo.Path("spec", "test-vectors", "format", "valid_order.emui")));
        Assert.Equal("none", Repo.Codes(bag));
        Assert.Equal(new[] { "w_third", "l_second", "w_first_in_file" }, doc.Roots.Select(n => n.Id));
    }

    [Fact]
    public void Example_feature_usage_is_detected() {
        var (doc, _) = Example();
        Assert.Equal(new[] { "button", "card", "dropdown", "input_field", "separator", "slider", "toggle" }, doc.UsedControls);
        Assert.Equal(new[] { "conditional_ui", "i18n", "math_eval", "tooltip" }, doc.UsedSystems);
        Assert.Equal(new[] { "en", "ko" }, doc.Languages);
        Assert.Equal("Enable Mod", doc.I18n["en"]["opt.enabled"]);
    }
}

public class ExpressionTests {
    private static ExprChecker.Result Check(string text, Func<string, ExprSymbol?>? resolve = null) =>
        ExprChecker.Check(ExprParser.Parse(text), resolve ?? (id => id switch {
            "t" => new ExprSymbol(ValueType.Bool, false, false),
            "n" => new ExprSymbol(ValueType.Number, true, false),
            "f" => new ExprSymbol(ValueType.Number, false, false),
            "s" => new ExprSymbol(ValueType.String, false, false),
            "m" => new ExprSymbol(ValueType.Number, true, true),
            "b" => new ExprSymbol(ValueType.None, false, false),
            _ => null,
        }));

    [Theory]
    [InlineData("t")]
    [InlineData("!t && n >= 1 || s == \"x\"")]
    [InlineData("(n == 2) == t")]
    [InlineData("!t == false")]
    [InlineData("m == 3")]
    public void Valid_expressions(string e) => Assert.Empty(Check(e).Errors);

    [Theory]
    [InlineData("n")]
    [InlineData("t > 1")]
    [InlineData("s < \"a\"")]
    [InlineData("missing")]
    [InlineData("b")]
    [InlineData("m > 1")]
    [InlineData("!n")]
    public void Invalid_expressions(string e) => Assert.NotEmpty(Check(e).Errors);

    [Fact]
    public void Not_binds_tighter_than_comparison() {
        var e = (BinaryExpr)ExprParser.Parse("!t == false");
        Assert.IsType<NotExpr>(e.Left);
    }

    [Fact]
    public void Float_equality_is_flagged_only_for_non_integers() {
        Assert.True(Check("f == 1").FloatEquality);
        Assert.True(Check("n == 1.5").FloatEquality);
        Assert.False(Check("n == 2").FloatEquality);
    }

    [Theory]
    [InlineData("a == b == c")]
    [InlineData("(t")]
    [InlineData("")]
    [InlineData("t &&")]
    public void Syntax_errors(string e) => Assert.Throws<ExprParser.ParseError>(() => ExprParser.Parse(e));

    [Fact]
    public void Stack_depth_limit() {
        var deep = string.Join(" && ", Enumerable.Range(0, 3).Select(_ => "t")) ;
        Assert.Empty(Check(deep).Errors);
        var nested = "t";
        for (int i = 0; i < 20; i++) nested = $"t && ({nested})";
        Assert.Contains(Check(nested).Errors, e => e.Contains("스택"));
    }
}

public class ConfigTests {
    private static ResolvedConfig Resolve(string? conf, string emui, out DiagnosticBag bag, ProjectOverrides? project = null) {
        var (doc, _) = Repo.Load(emui);
        bag = new DiagnosticBag("emui.conf");
        return EmuiConfigResolver.Resolve(conf, "emui.conf", project, new[] { doc }, bag);
    }

    private const string UsesSlider = "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n[widget.s]\nparent = \"root\"\ntype = \"slider\"\n";

    [Fact]
    public void Defaults_are_all_off() {
        var r = Resolve(null, "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n", out var bag);
        Assert.Empty(bag.Items);
        Assert.All(r.Controls.Values.Concat(r.Systems.Values), f => Assert.False(f.Enabled));
        Assert.True(r.Optimize["lazy_mount"].Enabled);
        Assert.False(r.Optimize["binary_layout"].Enabled);
    }

    [Fact]
    public void Preset_then_override_then_project() {
        var r = Resolve("[preset]\nuse = \"standard\"\n[features.controls]\nslider = false\ncard = true\n", "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n", out var bag,
            new ProjectOverrides { Features = "virtual_list;-button" });
        Assert.Empty(bag.Items);
        Assert.True(r.Controls["toggle"].Enabled);      // preset
        Assert.False(r.Controls["slider"].Enabled);     // conf override
        Assert.True(r.Controls["card"].Enabled);        // conf override
        Assert.True(r.Controls["virtual_list"].Enabled); // csproj
        Assert.False(r.Controls["button"].Enabled);     // csproj explicit false
        Assert.Equal(FeatureSource.Project, r.Controls["button"].Source);
    }

    [Fact]
    public void Feature_used_but_disabled_without_auto_detect_is_EMUI003() {
        Resolve("[preset]\nuse = \"minimal\"\n", UsesSlider, out var bag);
        Assert.Contains(bag.Items, d => d.Code == C.FeatureDisabled && d.File == "test.emui" && d.Line == 8);
    }

    [Fact]
    public void Auto_detect_enables_unset_features() {
        var r = Resolve("[emui]\nauto_detect_from_emui = true\n", UsesSlider, out var bag);
        Assert.Empty(bag.Items);
        Assert.True(r.Controls["slider"].Enabled);
        Assert.Equal(FeatureSource.AutoDetect, r.Controls["slider"].Source);
    }

    [Fact]
    public void Auto_detect_does_not_override_explicit_false() {
        var r = Resolve("[emui]\nauto_detect_from_emui = true\n[features.controls]\nslider = false\n", UsesSlider, out var bag);
        Assert.False(r.Controls["slider"].Enabled);
        Assert.Contains(bag.Items, d => d.Code == C.FeatureDisabled);
    }

    [Fact]
    public void Host_global_optimize_in_hub_linked_is_EMUI013_only_when_explicit() {
        Resolve("[optimize]\nlazy_mount = true\n", UsesSlider.Replace("slider", "toggle"), out var none, new ProjectOverrides { Features = "toggle" });
        Assert.DoesNotContain(none.Items, d => d.Code == C.HostGlobalOptimize);
        Resolve("[optimize]\nevent_driven_tick = false\n", UsesSlider.Replace("slider", "toggle"), out var bag, new ProjectOverrides { Features = "toggle" });
        Assert.Contains(bag.Items, d => d.Code == C.HostGlobalOptimize && d.Severity == EmuiSeverity.Info);
    }

    [Fact]
    public void Defines_only_in_source_embedded() {
        var hub = Resolve("[preset]\nuse = \"minimal\"\n", "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n", out _);
        Assert.Empty(hub.DefineConstants);
        var emb = Resolve("[emui]\nmode = \"source-embedded\"\n[preset]\nuse = \"minimal\"\n[optimize]\nsub_canvas_per_window = true\n", "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n", out _);
        Assert.Contains("EMUI_USE_TOGGLE", emb.DefineConstants);
        Assert.Contains("EMUI_USE_FAULT_ISOLATION", emb.DefineConstants);
        Assert.Contains("EMUI_OPT_SUB_CANVAS", emb.DefineConstants);
        Assert.DoesNotContain("EMUI_USE_SLIDER", emb.DefineConstants);
    }

    [Fact]
    public void Json_round_trip() {
        var r = Resolve("[preset]\nuse = \"rich\"\n", "[meta]\nformat = 1\nid = \"x\"\n[window]\ntitle = \"T\"\n", out _);
        var back = ResolvedConfig.FromJson(r.ToJson())!;
        Assert.Equal(r.Mode, back.Mode);
        Assert.Equal(r.Preset, back.Preset);
        Assert.Equal(r.Controls.Where(x => x.Value.Enabled).Select(x => x.Key), back.Controls.Where(x => x.Value.Enabled).Select(x => x.Key));
        Assert.True(back.IsEnabled("auto_persist"));
    }

    [Fact]
    public void Example_conf_with_example_emui_resolves_cleanly() {
        var conf = File.ReadAllText(Repo.Path("spec", "examples", "emui.conf"));
        var (doc, _) = Repo.Load(File.ReadAllText(Repo.Path("spec", "examples", "settings.emui")), "settings.emui");
        var bag = new DiagnosticBag("emui.conf");
        var r = EmuiConfigResolver.Resolve(conf, "emui.conf", null, new[] { doc }, bag);
        Assert.Empty(bag.Items.Where(d => d.Severity == EmuiSeverity.Error));
        Assert.True(r.IsEnabled("card"));
        Assert.True(r.IsEnabled("i18n"));
        Assert.True(r.IsEnabled("math_eval"));
    }
}
