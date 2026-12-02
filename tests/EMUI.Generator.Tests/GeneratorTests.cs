// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using EMUI.Bridge;
using EMUI.Format;
using EMUI.Format.Config;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Generator.Tests;

internal sealed class MemoryText : AdditionalText {
    private readonly SourceText _text;
    public MemoryText(string path, string text) { Path = path; _text = SourceText.From(text); }
    public override string Path { get; }
    public override SourceText GetText(CancellationToken ct = default) => _text;
}

internal static class Harness {
    public static string Root { get; } = typeof(Harness).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .First(a => a.Key == "EmuiRepoRoot").Value!;
    public static string RepoPath(params string[] p) => Path.Combine(new[] { Root }.Concat(p).ToArray());

    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
        .Append(MetadataReference.CreateFromFile(typeof(EmuiRegistry).Assembly.Location))
        .ToArray();

    public sealed class Result {
        public required Compilation Output { get; init; }
        public required ImmutableArray<Diagnostic> GeneratorDiagnostics { get; init; }
        public required string? Generated { get; init; }
        public IEnumerable<string> Codes => GeneratorDiagnostics.Select(d => d.Id).Where(id => id.StartsWith("EMUI"));
        public IEnumerable<Diagnostic> CompileErrors => Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
    }

    public static Result Run(string csharp, string emui, string? resolvedJson = null, string emuiPath = "C:/proj/UI/w.emui") {
        var tree = CSharpSyntaxTree.ParseText(csharp, new CSharpParseOptions(LanguageVersion.Preview), path: "C:/proj/Test.cs");
        var compilation = CSharpCompilation.Create("EmuiTest", new[] { tree }, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var texts = new List<AdditionalText> { new MemoryText(emuiPath, emui) };
        if (resolvedJson != null) texts.Add(new MemoryText("C:/proj/obj/emui.resolved.json", resolvedJson));
        var driver = CSharpGeneratorDriver.Create(new[] { new EmuiGenerator().AsSourceGenerator() }, texts,
            (CSharpParseOptions)tree.Options);
        driver = (CSharpGeneratorDriver)driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diags);
        var run = driver.GetRunResult();
        return new Result {
            Output = output,
            GeneratorDiagnostics = diags,
            Generated = run.GeneratedTrees.FirstOrDefault()?.ToString(),
        };
    }

    public static string ResolvedFor(string confText, string emuiText) {
        var bag = new DiagnosticBag("t.emui");
        var doc = EmuiDocument.Load(emuiText, "t.emui", bag);
        return EmuiConfigResolver.Resolve(confText, "emui.conf", null, new[] { doc }, new DiagnosticBag("emui.conf")).ToJson();
    }

    public static Assembly Load(Compilation c) {
        using var ms = new MemoryStream();
        var r = c.Emit(ms);
        Assert.True(r.Success, string.Join("\n", r.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        ms.Position = 0;
        return new AssemblyLoadContext("emui-test-" + Guid.NewGuid(), isCollectible: true).LoadFromStream(ms);
    }
}

public class SpeedModSampleTests {
    private static readonly string Emui = File.ReadAllText(Harness.RepoPath("spec", "examples", "settings.emui"));
    private static readonly string Conf = File.ReadAllText(Harness.RepoPath("spec", "examples", "emui.conf"));
    private static readonly string Code = File.ReadAllText(Harness.RepoPath("samples", "EMUI.Sample.Settings", "SpeedModSettings.cs"));

    private static Harness.Result Run() => Harness.Run(Code, Emui, Harness.ResolvedFor(Conf, Emui), "C:/proj/UI/settings.emui");

    [Fact]
    public void Compiles_without_errors_and_reports_only_unbound_info() {
        var r = Run();
        Assert.Empty(r.CompileErrors);
        Assert.Equal(new[] { C.UnboundWidget }, r.Codes);   // inp_tag만 바인딩되지 않음
        Assert.Contains("inp_tag", r.GeneratorDiagnostics.Single().GetMessage());
    }

    [Fact]
    public void Generated_code_matches_snapshot() {
        var r = Run();
        var actual = Normalize(r.Generated!);
        var path = Harness.RepoPath("spec", "test-vectors", "generator", "speedmod.g.cs");
        if (Environment.GetEnvironmentVariable("EMUI_UPDATE_SNAPSHOTS") == "1" || !File.Exists(path)) File.WriteAllText(path, actual);
        Assert.Equal(Normalize(File.ReadAllText(path)), actual);
    }

    private static string Normalize(string s) => s.TrimStart('\uFEFF').Replace("\r\n", "\n");

    [Fact]
    public void Generated_window_behaves_per_spec() {
        var asm = Harness.Load(Run().Output);
        var type = asm.GetType("EMUI.Sample.Settings.SpeedModSettings")!;
        var obj = Activator.CreateInstance(type)!;
        var w = (IEmuiGeneratedWindow)obj;
        int Id(string name) => (int)type.GetNestedType("Ids")!.GetField(name)!.GetValue(null)!;
        object? Prop(string name) => type.GetProperty(name)!.GetValue(obj);

        Assert.Equal("com.example.speedmod", w.Descriptor.ModId);
        Assert.Equal(520f, w.Descriptor.Width);
        // hub-linked 사용 선언 = emui.conf 해석 결과(standard 프리셋 + 개별 지정 + auto_detect)
        Assert.Equal(new[] { "auto_persist", "button", "card", "conditional_ui", "dropdown", "fault_isolation", "hotkey_manager", "i18n", "input_field", "label", "math_eval", "separator", "slider", "toggle", "tooltip" }, w.Descriptor.Features);
        Assert.True(w.Descriptor.Hints.SubCanvasPerWindow);
        Assert.Equal(new[] { Id("TglEnabled"), Id("SldSpeed"), Id("DdMode") }, w.PersistSlots);

        // 조건식: sld_speed.visible_if = tgl_enabled
        Assert.True(w.IsVisible(Id("SldSpeed")));
        Assert.True(w.SetBool(Id("TglEnabled"), false));
        Assert.False(w.IsVisible(Id("SldSpeed")));
        Assert.False(w.IsEnabled(Id("DdMode")));
        Assert.True(w.SetBool(Id("TglEnabled"), true));

        // 검증 롤백: 0.5~2.0만 허용
        Assert.False(w.SetNumber(Id("SldSpeed"), 3.0));
        Assert.Equal(1.0f, Prop("Speed"));
        Assert.True(w.SetNumber(Id("SldSpeed"), 1.5));
        Assert.Equal(1.5f, Prop("Speed"));
        Assert.Equal(1.5f, Prop("LastApplied"));   // OnChanged

        // enum 인덱스 매핑 + 카드 조건 (tgl_enabled && dd_mode == 2)
        Assert.False(w.IsVisible(Id("CardAdvanced")));
        Assert.True(w.SetIndex(Id("DdMode"), 2));
        Assert.Equal("Custom", Prop("Mode")!.ToString());
        Assert.Equal(2, w.GetIndex(Id("DdMode")));
        Assert.True(w.IsVisible(Id("CardAdvanced")));
        Assert.False(w.SetIndex(Id("DdMode"), 3));  // 범위 밖

        // 바인딩되지 않은 위젯은 생성된 필드에 .emui default로 보관
        Assert.Equal("custom", w.GetString(Id("InpTag")));
        Assert.True(w.SetString(Id("InpTag"), "abc"));

        // 버튼 → ResetAllToDefaults (.emui default 기준)
        w.Invoke(Id("BtnReset"));
        Assert.Equal(1.0f, Prop("Speed"));
        Assert.Equal("Normal", Prop("Mode")!.ToString());
        Assert.Equal("custom", w.GetString(Id("InpTag")));
        Assert.Throws<ArgumentOutOfRangeException>(() => w.GetBool(Id("SldSpeed")));
    }
}

public class BindingDiagnosticTests {
    private const string Head = "[meta]\nformat = 1\nid = \"t\"\n[window]\ntitle = \"T\"\n";
    private const string Toggle = "[widget.tgl_a]\nparent = \"root\"\ntype = \"toggle\"\ndefault = true\n";
    private const string Slider = "[widget.sld_b]\nparent = \"root\"\ntype = \"slider\"\nmin = 0\nmax = 10\ndefault = 5\n";
    private const string Button = "[widget.btn_c]\nparent = \"root\"\ntype = \"button\"\n";

    private static string Cls(string body) =>
        "using EMUI.Attributes;\nnamespace T { [EmuiWindow(\"UI/w.emui\")] public partial class W {\n" + body + "\n} }";

    private static Harness.Result Run(string body, string emuiBody, string? resolved = null) => Harness.Run(Cls(body), Head + emuiBody, resolved);

    [Fact]
    public void Clean_binding_has_no_diagnostics() {
        var r = Run("[EmuiBind(\"tgl_a\")] public bool A { get; set; } = true;", Toggle);
        Assert.Empty(r.Codes);
        Assert.Empty(r.CompileErrors);
    }

    [Fact]
    public void EMUI001_unknown_id() =>
        Assert.Contains(C.UnknownBindingId, Run("[EmuiBind(\"nope\")] public bool A { get; set; }", Toggle).Codes);

    [Theory]
    [InlineData("[EmuiBind(\"tgl_a\")] public int A { get; set; }")]                              // 타입 불일치
    [InlineData("[EmuiBind(\"tgl_a\")] public bool A { get; }")]                                  // setter 없음
    [InlineData("[EmuiBind(\"btn_c\")] public bool A { get; set; }")]                              // button에 Bind
    [InlineData("[EmuiAction(\"tgl_a\")] void A() {}")]                                            // toggle에 Action
    [InlineData("[EmuiAction(\"btn_c\")] int A() => 0;")]                                          // Action 반환형
    [InlineData("[EmuiValidate(\"sld_b\")] bool V(int a, int b) => true;")]                        // 검증기 타입(double이어야)
    [InlineData("[EmuiOnChanged(\"tgl_a\")] void C(int v) {}")]                                    // 알림 타입
    [InlineData("[EmuiBind(\"tgl_a\")] public static bool A { get; set; }")]                       // static
    public void EMUI002_incompatible_signatures(string member) =>
        Assert.Contains(C.IncompatibleSignature, Run(member, Toggle + Slider + Button).Codes);

    [Fact]
    public void EMUI002_non_partial_class() {
        var r = Harness.Run("using EMUI.Attributes;\nnamespace T { [EmuiWindow(\"UI/w.emui\")] public class W { } }", Head + Toggle);
        Assert.Contains(C.IncompatibleSignature, r.Codes);
    }

    [Fact]
    public void EMUI002_enum_option_count_mismatch() {
        var r = Harness.Run("using EMUI.Attributes;\nnamespace T { public enum E { A, B } [EmuiWindow(\"UI/w.emui\")] public partial class W { [EmuiBind(\"dd\")] public E M { get; set; } } }",
            Head + "[widget.dd]\nparent = \"root\"\ntype = \"dropdown\"\noptions = [\"a\", \"b\", \"c\"]\n");
        Assert.Contains(C.IncompatibleSignature, r.Codes);
    }

    [Fact]
    public void EMUI012_unbound_interactive_widget_is_info() {
        var r = Run("", Toggle + Button);
        Assert.Equal(2, r.Codes.Count(c => c == C.UnboundWidget));
        Assert.All(r.GeneratorDiagnostics, d => Assert.Equal(DiagnosticSeverity.Info, d.Severity));
        Assert.Empty(r.CompileErrors);
    }

    [Fact]
    public void EMUI019_persist_without_auto_persist() {
        var member = "[EmuiBind(\"tgl_a\", Persist = true)] public bool A { get; set; } = true;";
        var off = Harness.ResolvedFor("[preset]\nuse = \"minimal\"\n", Head + Toggle);
        var on = Harness.ResolvedFor("[preset]\nuse = \"standard\"\n", Head + Toggle);
        Assert.Contains(C.PersistWithoutFeature, Run(member, Toggle, off).Codes);
        Assert.DoesNotContain(C.PersistWithoutFeature, Run(member, Toggle, on).Codes);
    }

    [Fact]
    public void EMUI020_initializer_differs_from_emui_default() {
        Assert.Contains(C.DefaultMismatch, Run("[EmuiBind(\"tgl_a\")] public bool A { get; set; } = false;", Toggle).Codes);
        Assert.Contains(C.DefaultMismatch, Run("[EmuiBind(\"sld_b\")] public float B { get; set; } = 3f;", Slider).Codes);
        Assert.DoesNotContain(C.DefaultMismatch, Run("[EmuiBind(\"sld_b\")] public float B { get; set; } = 5f;", Slider).Codes);
    }

    [Fact]
    public void EMUI021_ids_collision() {
        var r = Run("", "[widget.a_1b]\nparent = \"root\"\ntype = \"separator\"\n[widget.a1b]\nparent = \"root\"\ntype = \"separator\"\n");
        Assert.Contains(C.IdsCollision, r.Codes);
    }

    [Fact]
    public void Flags_enum_and_string_dropdown_round_trip() {
        var code = "using EMUI.Attributes;\nnamespace T { [System.Flags] public enum F { None = 0, A = 1, B = 2, C = 4 }\n" +
                   "[EmuiWindow(\"UI/w.emui\")] public partial class W { [EmuiBind(\"md\")] public F Flags { get; set; } [EmuiBind(\"dd\")] public string Pick { get; set; } = \"x\"; } }";
        var emui = Head + "[widget.md]\nparent = \"root\"\ntype = \"multi_dropdown\"\noptions = [\"a\", \"b\", \"c\"]\ndefault = 5\n" +
                   "[widget.dd]\nparent = \"root\"\ntype = \"dropdown\"\noptions = [\"x\", \"@key.y\"]\n";
        var r = Harness.Run(code, emui);
        Assert.Empty(r.CompileErrors);
        var t = Harness.Load(r.Output).GetType("T.W")!;
        var o = Activator.CreateInstance(t)!;
        var w = (IEmuiGeneratedWindow)o;
        w.ResetAllToDefaults();
        Assert.Equal("A, C", t.GetProperty("Flags")!.GetValue(o)!.ToString());
        Assert.Equal(5, w.GetIndex(0));
        Assert.True(w.SetIndex(1, 1));
        Assert.Equal("key.y", t.GetProperty("Pick")!.GetValue(o));
    }
}
