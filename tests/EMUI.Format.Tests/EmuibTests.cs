// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Text;
using EMUI.Format.Binary;
using EMUI.Format.Toml;

namespace EMUI.Format.Tests;

/// <summary>.emuib 인코드 → 디코드가 원본 문서(트리·속성·조건식·i18n)와 같은지.</summary>
public class EmuibTests {
    public static IEnumerable<object[]> Documents() {
        var files = Directory.GetFiles(Repo.Path("samples"), "*.emui", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}") && !f.Contains($"{System.IO.Path.DirectorySeparatorChar}bin{System.IO.Path.DirectorySeparatorChar}"))
            .Concat(Directory.GetFiles(Repo.Path("spec", "examples"), "*.emui"))
            .Concat(Directory.GetFiles(Repo.Path("spec", "test-vectors", "format"), "*.emui"));
        foreach (var f in files.OrderBy(f => f, StringComparer.Ordinal)) {
            var (_, bag) = Repo.Load(File.ReadAllText(f), f);
            if (!bag.HasErrors) yield return new object[] { System.IO.Path.GetRelativePath(Repo.Root, f).Replace('\\', '/') };
        }
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void Round_trip_matches_source_document(string file) {
        var (doc, _) = Repo.Load(File.ReadAllText(Repo.Path(file.Split('/'))), file);
        var bytes = EmuibWriter.Write(doc);
        var back = EmuibReader.Read(bytes);
        Assert.Equal(Dump(doc), Dump(back));
        Assert.Equal(bytes, EmuibWriter.Write(back)); // 결정적: 다시 쓰면 같은 바이트
    }

    [Fact]
    public void Covers_conditions_templates_and_i18n() {
        var (doc, _) = Repo.Load(File.ReadAllText(Repo.Path("samples", "EMUI.Sample.Showcase", "UI", "showcase.emui")));
        var back = EmuibReader.Read(EmuibWriter.Write(doc));
        Assert.NotNull(back.Find("sld_b")!.EnableIf);
        Assert.Single(back.Templates);
        Assert.Equal(doc.Languages, back.Languages);
        Assert.NotEmpty(back.I18n["en"]);
    }

    [Fact]
    public void Header_follows_spec() {
        var (doc, _) = Repo.Load(File.ReadAllText(Repo.Path("samples", "EMUI.Sample.Showcase", "UI", "showcase.emui")));
        var b = EmuibWriter.Write(doc);
        Assert.Equal("EMUI", Encoding.ASCII.GetString(b, 0, 4));
        Assert.Equal(EmuibFormat.Version, BitConverter.ToUInt16(b, 4));
        Assert.Equal(doc.Nodes.Count, BitConverter.ToUInt16(b, 8));
        Assert.Equal(doc.Languages.Count, BitConverter.ToUInt16(b, 10));
        Assert.Equal((uint)b.Length, BitConverter.ToUInt32(b, 12));
        for (int at = 16; at < 44; at += 4) Assert.Equal(0u, BitConverter.ToUInt32(b, at) % 4); // 섹션 4바이트 정렬
        Assert.Equal(EmuibFormat.FlagI18n | EmuibFormat.FlagExpr, BitConverter.ToUInt16(b, 6));
    }

    [Fact]
    public void Corrupt_files_are_rejected() {
        var (doc, _) = Repo.Load(File.ReadAllText(Repo.Path("spec", "examples", "settings.emui")));
        var b = EmuibWriter.Write(doc);
        Assert.Throws<FormatException>(() => EmuibReader.Read(b.Take(b.Length - 4).ToArray()));
        var bad = (byte[])b.Clone(); bad[0] = 0;
        Assert.Throws<FormatException>(() => EmuibReader.Read(bad));
        var ver = (byte[])b.Clone(); ver[4] = 99;
        Assert.Throws<FormatException>(() => EmuibReader.Read(ver));
        var off = (byte[])b.Clone(); BitConverter.GetBytes(0x7FFFFFF0u).CopyTo(off, 0x14);
        Assert.Throws<FormatException>(() => EmuibReader.Read(off));
    }

    // ---- 비교용 정규 표현 (위치 정보 제외)

    private static string Dump(EmuiDocument d) {
        var sb = new StringBuilder();
        sb.Append($"doc {d.DocId} lang={d.DefaultLang} dir={d.I18nDir} format={d.Format}\n");
        sb.Append("window ").Append(Props(d.Window.Values)).Append('\n');
        foreach (var n in d.Nodes) {
            sb.Append($"node {n.IdSlot} {n.Kind} {n.Id} {n.Type} spec={n.Spec?.Name} parentId={n.ParentId} parent={n.Parent?.Id} order={n.Order} vt={n.ValueType} int={n.IsIntegerValue}\n");
            sb.Append("  props ").Append(Props(n.Props.Values.Where(e => e.Key != "enable_if" && e.Key != "visible_if"))).Append('\n');
            sb.Append("  children ").Append(string.Join(",", n.Children.Select(c => c.Id))).Append('\n');
            sb.Append("  enable ").Append(Expr(n.EnableIf)).Append(" visible ").Append(Expr(n.VisibleIf)).Append('\n');
        }
        sb.Append("roots ").Append(string.Join(",", d.Roots.Select(c => c.Id))).Append('\n');
        sb.Append("templates ").Append(string.Join(",", d.Templates.Select(c => c.Id))).Append('\n');
        sb.Append("langs ").Append(string.Join(",", d.Languages)).Append('\n');
        foreach (var l in d.Languages)
            foreach (var kv in d.I18n[l].OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"  {l}.{kv.Key}={kv.Value}\n");
        sb.Append("used ").Append(string.Join(",", d.UsedKeys)).Append(" | ").Append(string.Join(",", d.UsedControls)).Append(" | ").Append(string.Join(",", d.UsedSystems)).Append('\n');
        return sb.ToString();
    }

    private static string Props(IEnumerable<TomlEntry> entries) =>
        string.Join("; ", entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}{(e.Dotted ? "(d)" : "")}={Val(e.Value)}"));

    private static string Val(TomlValue v) => v.Kind == TomlKind.Array ? "[" + string.Join(",", v.Items.Select(Val)) + "]" : v.Kind + ":" + v;

    private static string Expr(Expr? e) => e switch {
        null => "-",
        LiteralExpr l => l.Type == ValueType.Bool ? (l.Bool ? "true" : "false") : l.Type == ValueType.Number ? l.Number.ToString("R") : "'" + l.String + "'",
        IdentExpr i => i.Name,
        NotExpr n => "!(" + Expr(n.Operand) + ")",
        BinaryExpr b => "(" + Expr(b.Left) + " " + b.Op + " " + Expr(b.Right) + ")",
        _ => "?",
    };
}
