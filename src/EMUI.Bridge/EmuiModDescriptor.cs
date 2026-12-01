// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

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

        /// <summary>
        /// 이 모드가 사용한다고 선언한 피처(`features.controls` / `features.systems` 키).
        /// hub-linked 모드에서 Host는 선언된 모듈만 지연 활성화합니다.
        /// </summary>
        public IReadOnlyList<string> Features { get; set; } = new string[0];

        /// <summary>이 모드의 창에만 적용되는 최적화 힌트 (spec/EMUI_CONFIG.md §5).</summary>
        public EmuiWindowHints Hints { get; set; } = new EmuiWindowHints();
    }

    /// <summary>창별 런타임 최적화 힌트. Host 전역 옵션(event_driven_tick, shared_resources)은 포함하지 않습니다.</summary>
    public sealed class EmuiWindowHints {
        public bool LazyMount { get; set; } = true;
        public bool UnmountOnClose { get; set; } = true;
        public bool ObjectPool { get; set; } = true;
        public bool SubCanvasPerWindow { get; set; } = true;
    }
}
