// SPDX-License-Identifier: LGPL-3.0-or-later
// 사용: VendorO5Kit <O5Kit src 폴더> <출력 폴더>
// O5Kit 코드 식별자 `O5Kit.`/`O5Kit;`를 `EMUI.O5Kit`로 바꿉니다. 문자열 리터럴("O5Kit.Asset." 등)과 O5KitNative 같은 다른 이름은 건드리지 않습니다.
// 이유: 같은 프로세스의 다른 모드(O5Kit.{major}.{minor}.dll 사용)와 전체 형식 이름이 겹치지 않게 하는 예방 조치입니다.
// 이름으로 형식을 찾는 코드(리플렉션, Harmony AccessTools.TypeByName 등)가 EMUI 쪽 형식을 잘못 집지 않게 합니다.
// UIScrollController에는 인스턴스별 휠 필터를 추가합니다(아래 PatchScroll).
// 또한 `UnityEngine.Input.GetKey/GetKeyDown/GetKeyUp(KeyCode)` 직접 호출을 EmuiRawInput으로 바꿉니다:
// Host의 입력 차단(Harmony, EMUI 입력칸 포커스 중)이 EMUI 자신의 키 읽기는 막지 않도록 하기 위해서입니다.
using System.Text;
using System.Text.RegularExpressions;

var src = Path.GetFullPath(args[0]);
var dst = Path.GetFullPath(args[1]);
var rx = new Regex(@"(?<![A-Za-z0-9_""\.])O5Kit(?=[.;])", RegexOptions.Compiled);
var rawInput = new Regex(@"UnityEngine\.Input\.(GetKey|GetKeyDown|GetKeyUp)\(", RegexOptions.Compiled);
var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
int changed = 0;
foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)) {
    var rel = Path.GetRelativePath(src, file);
    if (rel.StartsWith("obj" + Path.DirectorySeparatorChar) || rel.StartsWith("bin" + Path.DirectorySeparatorChar)) continue;
    var text = File.ReadAllText(file);
    var output = rx.Replace(text, "EMUI.O5Kit");
    output = rawInput.Replace(output, "global::EMUI.O5Kit.Input.EmuiRawInput.$1(");
    if (rel.Replace('\\', '/').EndsWith("Behaviour/UIScrollController.cs", StringComparison.OrdinalIgnoreCase)) output = PatchScroll(output);
    if (output != text) changed++;
    output = "// EMUI: O5Kit 원본에서 네임스페이스를 EMUI.O5Kit.*로, Input 키 호출을 EmuiRawInput으로 변경 (tools/VendorO5Kit). 원본: https://github.com/modlist-org/O5Kit\n" + output;
    var target = Path.Combine(dst, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    if (!File.Exists(target) || File.ReadAllText(target) != output) File.WriteAllText(target, output, new UTF8Encoding(false));
    written.Add(target);
}
foreach (var stale in Directory.EnumerateFiles(dst, "*.cs", SearchOption.AllDirectories).Where(f => !written.Contains(f)).ToList()) File.Delete(stale);
Console.WriteLine($"VendorO5Kit: {written.Count} files, {changed} rewritten -> {dst}");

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
