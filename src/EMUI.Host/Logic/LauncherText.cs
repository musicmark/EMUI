// SPDX-License-Identifier: LGPL-3.0-or-later
namespace EMUI.Host.Logic {
    /// <summary>모드 목록 한 줄: "{이름} (by {제작자} | v{버전})". 이름·제작자는 상한을 넘으면 잘라서 "..."을 붙입니다.</summary>
    public static class LauncherText {
        public const int MaxName = 32, MaxAuthor = 20;

        public static string ModLine(string name, string? author, string? version) {
            var a = string.IsNullOrWhiteSpace(author) ? "알 수 없음" : author!.Trim();
            var v = string.IsNullOrWhiteSpace(version) ? "?" : version!.Trim();
            if (v.Length > 1 && (v[0] == 'v' || v[0] == 'V') && char.IsDigit(v[1])) v = v.Substring(1);
            return $"{Truncate(name.Trim(), MaxName)} (by {Truncate(a, MaxAuthor)} | v{v})";
        }

        public static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";
    }
}
