// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.O5Kit.Core;
using EMUI.O5Kit.Resource;
using TMPro;
using UnityEngine;

namespace EMUI.Embedded {
    /// <summary>
    /// bundled_fonts = false(기본)일 때의 글꼴: 번들 폰트(약 1.1MB)를 넣지 않고 OS 글꼴로 TMP 글꼴을 만듭니다.
    /// 한글이 있는 "Malgun Gothic"을 먼저 찾고, 없으면 다른 OS 글꼴로 대체합니다. 아이콘 글꼴(약 1KB)은 항상 포함합니다.
    /// </summary>
    internal sealed class OsFontProvider : IFontProvider {
        private static readonly string[] Body = { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Segoe UI", "Arial" };
        private static readonly string[] Mono = { "Consolas", "D2Coding", "Menlo", "Courier New" };

        private TMP_FontAsset? _regular, _mono, _icons;
        private bool _iconsLoaded;

        public TMP_FontAsset Regular => _regular ??= Make(Body);
        public TMP_FontAsset Medium => Regular;
        public TMP_FontAsset Monospace => _mono ??= Make(Mono);

        public TMP_FontAsset? Icons {
            get {
                if (!_iconsLoaded) {
                    _iconsLoaded = true;
                    _icons = O5Resources.Bundled().LoadIconFontAsset("O5KitIcons.ttf");
                }
                return _icons;
            }
        }

        private static TMP_FontAsset Make(string[] names) {
            var font = Font.CreateDynamicFontFromOSFont(names, 32);
            return TMP_FontAsset.CreateFontAsset(font);
        }
    }
}
