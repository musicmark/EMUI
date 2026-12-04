// SPDX-License-Identifier: LGPL-3.0-or-later
// 사용:
//   VendorO5Kit <src 폴더|파일> <출력 폴더> [--map From=To]... [--no-clean]
// --map이 없으면 O5Kit 기본 규칙(O5Kit → EMUI.O5Kit)을 씁니다 (EMUI.Core 빌드).
// --map을 주면 그 규칙만 적용합니다 (source-embedded 모드: 모드 전용 네임스페이스로 옮김, EMUI.Source.targets).
//
// 바꾸는 것:
// - 식별자 이름공간: `From.`/`From;` (앞이 식별자·점·따옴표가 아닌 경우)를 `To`로. 문자열 리터럴("O5Kit.Asset." 등)과
//   O5KitNative 같은 다른 이름은 건드리지 않습니다. 이유: 같은 프로세스의 다른 모드(O5Kit.{major}.{minor}.dll 사용)나
//   다른 source-embedded 모드와 전체 형식 이름이 겹치지 않게 하는 예방 조치입니다 (이름으로 형식을 찾는 리플렉션·Harmony 대비).
// - `UnityEngine.Input.GetKey/GetKeyDown/GetKeyUp(KeyCode)` 직접 호출 → EmuiRawInput: Host의 입력 차단(Harmony,
//   EMUI 입력칸 포커스 중)이 EMUI 자신의 키 읽기는 막지 않도록. O5Kit 이름공간 규칙이 있을 때만 적용합니다.
// - UIScrollController: 인스턴스별 휠 필터 추가 (아래 PatchScroll).
// - --no-tween (source-embedded에서 tween 피처가 꺼져 있을 때): 트윈 엔진 연결(LitMotion·DOTween·PrimeTween·자동 선택)을 빼고
//   O5Context 기본값을 InstantTweenRunner(즉시 적용)로 바꿉니다. GTweens 파일 제외는 EMUI.Source.targets가 합니다.
using System.Text;
using System.Text.RegularExpressions;

var positional = new List<string>();
var maps = new List<(string From, string To)>();
bool clean = true, noTween = false;
for (int i = 0; i < args.Length; i++) {
    if (args[i] == "--map" && i + 1 < args.Length) {
        var kv = args[++i].Split('=', 2);
        if (kv.Length != 2 || kv[0].Length == 0 || kv[1].Length == 0) { Console.Error.WriteLine($"VendorO5Kit: bad --map '{args[i]}'"); return 1; }
        maps.Add((kv[0], kv[1]));
    } else if (args[i] == "--no-clean") clean = false;
    else if (args[i] == "--no-tween") noTween = true;
    else positional.Add(args[i]);
}
if (positional.Count != 2) { Console.Error.WriteLine("usage: VendorO5Kit <src> <dst> [--map From=To]... [--no-clean]"); return 1; }
if (maps.Count == 0) maps.Add(("O5Kit", "EMUI.O5Kit"));
// 긴 이름부터 바꿔야 "EMUI.Host.Logic"이 "EMUI.Host"보다 먼저 맞습니다.
var rules = maps.OrderByDescending(m => m.From.Length)
    .Select(m => (Rx: new Regex(@"(?<![A-Za-z0-9_""\.])" + Regex.Escape(m.From) + @"(?=[.;]|\s+\{)", RegexOptions.Compiled), m.From, m.To)).ToList();
string? o5Target = maps.FirstOrDefault(m => m.From == "O5Kit" || m.From == "EMUI.O5Kit").To;
var rawInput = new Regex(@"UnityEngine\.Input\.(GetKey|GetKeyDown|GetKeyUp)\(", RegexOptions.Compiled);

var src = Path.GetFullPath(positional[0]);
var dst = Path.GetFullPath(positional[1]);
var files = File.Exists(src)
    ? new[] { (Path: src, Rel: Path.GetFileName(src)) }
    : Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Select(f => (Path: f, Rel: Path.GetRelativePath(src, f)))
        .Where(f => !f.Rel.StartsWith("obj" + Path.DirectorySeparatorChar) && !f.Rel.StartsWith("bin" + Path.DirectorySeparatorChar)).ToArray();

var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
int changed = 0;
string header = "// EMUI: 원본에서 이름공간을 바꿔 생성한 파일 (tools/VendorO5Kit: " + string.Join(", ", maps.Select(m => m.From + "→" + m.To)) + "). "
                + "O5Kit 원본: https://github.com/modlist-org/O5Kit\n";
foreach (var (path, rel) in files) {
    var text = File.ReadAllText(path);
    var output = text;
    foreach (var r in rules) output = r.Rx.Replace(output, r.To);
    if (o5Target != null) output = rawInput.Replace(output, "global::" + o5Target + ".Input.EmuiRawInput.$1(");
    var relN = rel.Replace('\\', '/');
    if (relN.EndsWith("Behaviour/UIScrollController.cs", StringComparison.OrdinalIgnoreCase)) output = PatchScroll(output);
    if (noTween) {
        if (relN.EndsWith("Core/TweenFallback.cs", StringComparison.OrdinalIgnoreCase))
            output = StripTypes(output, "TweenBackendProbe", "DOTweenRunner", "PrimeTweenRunner", "ShippedLitMotionRunner", "AutoTweenRunner");
        else if (relN.EndsWith("Core/Tween.cs", StringComparison.OrdinalIgnoreCase))
            output = StripTypes(output, "SimpleTweenRunner");
        else if (relN.EndsWith("Core/O5Context.cs", StringComparison.OrdinalIgnoreCase))
            output = Require(output, "AutoTweenRunner.Instance").Replace("AutoTweenRunner.Instance", "InstantTweenRunner.Instance");
    }
    if (output != text) changed++;
    output = header + output;
    var target = Path.Combine(dst, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    if (!File.Exists(target) || File.ReadAllText(target) != output) File.WriteAllText(target, output, new UTF8Encoding(false));
    written.Add(target);
}
if (clean && Directory.Exists(dst))
    foreach (var stale in Directory.EnumerateFiles(dst, "*.cs", SearchOption.AllDirectories).Where(f => !written.Contains(f)).ToList()) File.Delete(stale);
Console.WriteLine($"VendorO5Kit: {written.Count} files, {changed} rewritten -> {dst}");
return 0;

// UIScrollController는 휠 입력을 화면 좌표(커서가 영역 안인지)로만 판단해, 겹친 창 뒤쪽의 스크롤 뷰도 함께 움직입니다.
// 인스턴스별 필터(WheelFilter)를 추가해 Host가 "커서 아래 맨 앞 창의 스크롤 뷰"만 허용할 수 있게 합니다.
// O5Kit 원본이 바뀌어 패턴을 찾지 못하면 빌드를 실패시켜 조용히 빠지지 않게 합니다.
static string PatchScroll(string text) {
    const string field = "public static Func<bool>? ShouldConsumeParentScroll { get; set; }";
    const string check = "if (!IsPointerOverViewport()) {";
    if (!text.Contains(field) || !text.Contains(check)) {
        Console.Error.WriteLine("VendorO5Kit: UIScrollController patch pattern not found (O5Kit changed?)");
        Environment.Exit(1);
    }
    text = text.Replace(field, field + "\n\n    /// <summary>EMUI: 인스턴스별 휠 허용 필터. false를 돌려주면 이 스크롤 뷰는 휠을 무시합니다 (겹친 창 뒤쪽 스크롤 방지).</summary>\n    public static Func<UIScrollController, bool>? WheelFilter { get; set; }");
    return text.Replace(check, "if (!IsPointerOverViewport() || (WheelFilter != null && !WheelFilter(this))) {");
}

static string Require(string text, string pattern) {
    if (text.Contains(pattern)) return text;
    Console.Error.WriteLine($"VendorO5Kit: --no-tween pattern '{pattern}' not found (O5Kit changed?)");
    Environment.Exit(1);
    return text;
}

// 최상위 형식 선언(바로 위 /// 주석 포함)을 중괄호 짝을 맞춰 통째로 지웁니다. 문자열·문자·주석 안의 중괄호는 건너뜁니다.
static string StripTypes(string text, params string[] names) {
    foreach (var name in names) {
        var m = Regex.Match(text, @"(?m)^(?:[ \t]*///[^\n]*\n)*public (?:sealed |static )?class " + Regex.Escape(name) + @"\b");
        if (!m.Success) { Console.Error.WriteLine($"VendorO5Kit: --no-tween type '{name}' not found (O5Kit changed?)"); Environment.Exit(1); }
        int i = text.IndexOf('{', m.Index + m.Length);
        int depth = 0;
        for (; i < text.Length; i++) {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { i = text.IndexOf('\n', i); if (i < 0) i = text.Length; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*') { i = text.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1; continue; }
            if (c == '"' || c == '\'') {
                bool verbatim = c == '"' && i > 0 && text[i - 1] == '@';
                for (i++; i < text.Length && text[i] != c; i++) if (!verbatim && text[i] == '\\') i++;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0) break;
        }
        int end = Math.Min(text.Length, i + 1);
        while (end < text.Length && (text[end] == '\r' || text[end] == '\n')) end++;
        text = text.Substring(0, m.Index) + text.Substring(end);
    }
    return text;
}
