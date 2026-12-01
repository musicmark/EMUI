// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Bridge {
    /// <summary>런처 바에 표시되는 모드 메타데이터.</summary>
    public sealed class EmuiModDescriptor {
        public EmuiModDescriptor(string modId, string displayName) {
            if (string.IsNullOrEmpty(modId)) throw new ArgumentException("modId is required", nameof(modId));
            ModId = modId;
            DisplayName = string.IsNullOrEmpty(displayName) ? modId : displayName;
        }

        /// <summary>전역 고유 ID (예: "com.example.speedmod").</summary>
        public string ModId { get; }

        /// <summary>런처 바와 창 제목에 표시할 이름.</summary>
        public string DisplayName { get; }

        /// <summary>이 모드가 빌드된 계약 버전. 기본값은 빌드 시점의 <see cref="EmuiContract.Version"/>.</summary>
        public Version RequiredContract { get; set; } = EmuiContract.Version;

        /// <summary>창 초기 크기 (px).</summary>
        public float Width { get; set; } = 420f;
        public float Height { get; set; } = 300f;
    }
}
