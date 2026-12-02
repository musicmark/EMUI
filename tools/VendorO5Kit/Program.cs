// SPDX-License-Identifier: LGPL-3.0-or-later
// 사용: VendorO5Kit <O5Kit src 폴더> <출력 폴더>
// O5Kit 코드 식별자 `O5Kit.`/`O5Kit;`를 `EMUI.O5Kit`로 바꿉니다. 문자열 리터럴("O5Kit.Asset." 등)과 O5KitNative 같은 다른 이름은 건드리지 않습니다.
// 이유: 같은 프로세스의 다른 모드(O5Kit.{major}.{minor}.dll 사용)와 전체 형식 이름이 겹치지 않게 하는 예방 조치입니다.
// 이름으로 형식을 찾는 코드(리플렉션, Harmony AccessTools.TypeByName 등)가 EMUI 쪽 형식을 잘못 집지 않게 합니다.
using System.Text;
using System.Text.RegularExpressions;

var src = Path.GetFullPath(args[0]);
var dst = Path.GetFullPath(args[1]);
var rx = new Regex(@"(?<![A-Za-z0-9_""\.])O5Kit(?=[.;])", RegexOptions.Compiled);
var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
int changed = 0;
foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)) {
    var rel = Path.GetRelativePath(src, file);
    if (rel.StartsWith("obj" + Path.DirectorySeparatorChar) || rel.StartsWith("bin" + Path.DirectorySeparatorChar)) continue;
    var text = File.ReadAllText(file);
    var output = rx.Replace(text, "EMUI.O5Kit");
    if (output != text) changed++;
    output = "// EMUI: O5Kit 원본에서 네임스페이스만 EMUI.O5Kit.*로 변경 (tools/VendorO5Kit). 원본: https://github.com/modlist-org/O5Kit\n" + output;
    var target = Path.Combine(dst, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    if (!File.Exists(target) || File.ReadAllText(target) != output) File.WriteAllText(target, output, new UTF8Encoding(false));
    written.Add(target);
}
foreach (var stale in Directory.EnumerateFiles(dst, "*.cs", SearchOption.AllDirectories).Where(f => !written.Contains(f)).ToList()) File.Delete(stale);
Console.WriteLine($"VendorO5Kit: {written.Count} files, {changed} rewritten -> {dst}");
