// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using EMUI.Bridge;
using EMUI.Sample.NeedsNewer;
using MelonLoader;

[assembly: MelonInfo(typeof(NeedsNewerMod), "EMUI.Sample.NeedsNewer", "0.3.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.NeedsNewer {
    /// <summary>미래 계약(1.9)을 요구하는 모드. Host는 창을 열지 않고 "EMUI 업데이트 필요"로 표시합니다.</summary>
    public sealed class NeedsNewerMod : MelonMod, IEmuiWindowProvider {
        public EmuiModDescriptor Descriptor { get; } = new EmuiModDescriptor("emui.sample.needs_newer", "Needs Newer EMUI") {
            RequiredContract = new Version(EmuiContract.Major, 9),
        };

        public override void OnInitializeMelon() => EmuiRegistry.Register(this);
        public override void OnDeinitializeMelon() => EmuiRegistry.Unregister(Descriptor.ModId);
        public void Build(IEmuiWindowBuilder ui) { }
        public void OnClosed() { }
    }
}
