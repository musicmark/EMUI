// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Bridge {
    /// <summary>모드가 구현하는 창 제공자. Host가 창을 열 때(지연 마운트) <see cref="Build"/>를 호출합니다.</summary>
    public interface IEmuiWindowProvider {
        EmuiModDescriptor Descriptor { get; }

        /// <summary>창 내용을 구성합니다. 창이 마운트될 때마다 1회 호출됩니다.</summary>
        void Build(IEmuiWindowBuilder ui);

        /// <summary>창이 닫혀 언마운트된 뒤 호출됩니다.</summary>
        void OnClosed();
    }

    /// <summary>
    /// Phase 0 최소 위젯 API. Host가 구현하며, 모드는 Unity·UI 툴킷 타입을 직접 참조하지 않습니다.
    /// (계약 1.x에서는 멤버를 추가만 합니다.)
    /// </summary>
    public interface IEmuiWindowBuilder {
        void Toggle(string id, string label, bool value, Action<bool> onChanged);
        void Button(string id, string label, Action onClick);
    }
}
