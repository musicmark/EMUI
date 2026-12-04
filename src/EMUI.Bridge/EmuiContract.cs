// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Bridge {
    /// <summary>
    /// 이 Bridge 어셈블리가 구현하는 계약 버전. major는 어셈블리 이름(EMUI.Bridge.{major})에,
    /// minor는 추가 전용 확장에 대응합니다.
    /// </summary>
    public static class EmuiContract {
        public const int Major = 1;
        /// <summary>1.1: EmuiHotkeys(중앙 단축키 테이블) 추가. 1.2: IEmuiListItem(virtual_list 셀 값), IEmuiBinaryWindow(.emuib) 추가.</summary>
        public const int Minor = 2;

        public static Version Version { get; } = new Version(Major, Minor);

        /// <summary>요구 버전을 이 Bridge가 만족하는지 (같은 major, minor 이하).</summary>
        public static bool Satisfies(Version required) =>
            required != null && required.Major == Major && required.Minor <= Minor;
    }
}
