// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Bridge {
    /// <summary>
    /// [EmuiWindow]로 생성된 창을 레지스트리에 올리는 어댑터. Host는 이 타입을 감지해 <see cref="Window"/>의
    /// .emui 원문(<see cref="IEmuiGeneratedWindow.Source"/>)으로 창을 구성합니다.
    /// </summary>
    public sealed class GeneratedWindowProvider : IEmuiWindowProvider {
        public GeneratedWindowProvider(IEmuiGeneratedWindow window, Action? onClosed = null) {
            Window = window ?? throw new ArgumentNullException(nameof(window));
            _onClosed = onClosed;
        }

        private readonly Action? _onClosed;

        public IEmuiGeneratedWindow Window { get; }
        public EmuiModDescriptor Descriptor => Window.Descriptor;

        /// <summary>생성된 창은 Host가 .emui로 구성하므로 사용하지 않습니다.</summary>
        public void Build(IEmuiWindowBuilder ui) { }

        public void OnClosed() => _onClosed?.Invoke();
    }

    public static class EmuiRegistryExtensions {
        /// <summary>[EmuiWindow] 생성 창을 등록합니다. <c>EmuiRegistry.Register(new MySettings())</c> 대신 이 메서드를 씁니다.</summary>
        public static GeneratedWindowProvider RegisterWindow(this IEmuiGeneratedWindow window, Action? onClosed = null) {
            var p = new GeneratedWindowProvider(window, onClosed);
            EmuiRegistry.Register(p);
            return p;
        }
    }
}
