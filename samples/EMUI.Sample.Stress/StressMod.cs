// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Bridge;
using EMUI.Sample.Stress;
using MelonLoader;

[assembly: MelonInfo(typeof(StressMod), "EMUI.Sample.Stress", "0.2.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.Stress {
    /// <summary>다중 창 성능 측정용: 토글 4개짜리 창 7개를 등록합니다 (다른 샘플과 합쳐 모드 창 10개).</summary>
    public sealed class StressMod : MelonMod {
        private const int Count = 7;

        private sealed class Panel : IEmuiWindowProvider {
            private readonly bool[] _values = new bool[4];
            public Panel(int i) { Descriptor = new EmuiModDescriptor($"emui.sample.stress_{i}", $"Stress {i}") { Width = 300f, Height = 240f }; }
            public EmuiModDescriptor Descriptor { get; }
            public void Build(IEmuiWindowBuilder ui) {
                for (int k = 0; k < _values.Length; k++) {
                    int idx = k;
                    ui.Toggle($"tgl_{k}", $"Option {k}", _values[k], v => _values[idx] = v);
                }
            }
            public void OnClosed() { }
        }

        public override void OnInitializeMelon() {
            for (int i = 1; i <= Count; i++) EmuiRegistry.Register(new Panel(i));
        }

        public override void OnDeinitializeMelon() {
            for (int i = 1; i <= Count; i++) EmuiRegistry.Unregister($"emui.sample.stress_{i}");
        }
    }
}
