// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using EMUI.Bridge;
using EMUI.Sample.DummyB;
using MelonLoader;

[assembly: MelonInfo(typeof(DummyBMod), "EMUI.Sample.DummyB", "0.1.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.DummyB {
    /// <summary>
    /// Phase 0 더미 모드 B: 토글 2개 + 예외를 던지는 버튼(크래시 격리 확인용).
    /// 이 모드의 예외는 Host와 다른 모드에 영향을 주지 않아야 합니다.
    /// </summary>
    public sealed class DummyBMod : MelonMod, IEmuiWindowProvider {
        private bool _alpha;
        private bool _beta = true;

        public EmuiModDescriptor Descriptor { get; } = new EmuiModDescriptor("emui.sample.dummy_b", "Dummy B") {
            Width = 380f,
            Height = 260f,
        };

        public override void OnInitializeMelon() => EmuiRegistry.Register(this);
        public override void OnDeinitializeMelon() => EmuiRegistry.Unregister(Descriptor.ModId);

        public void Build(IEmuiWindowBuilder ui) {
            ui.Toggle("tgl_alpha", "Alpha", _alpha, v => { _alpha = v; LoggerInstance.Msg($"alpha = {v}"); });
            ui.Toggle("tgl_beta", "Beta", _beta, v => { _beta = v; LoggerInstance.Msg($"beta = {v}"); });
            ui.Button("btn_throw", "Throw (fault isolation test)", () => throw new InvalidOperationException("intentional test exception"));
        }

        public void OnClosed() => LoggerInstance.Msg("window closed (unmounted)");
    }
}
