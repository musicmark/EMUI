// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Bridge;
using EMUI.Sample.DummyA;
using MelonLoader;

[assembly: MelonInfo(typeof(DummyAMod), "EMUI.Sample.DummyA", "0.1.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.DummyA {
    /// <summary>Phase 0 더미 모드 A: 토글 + 버튼 창 하나를 런처 바에 등록합니다.</summary>
    public sealed class DummyAMod : MelonMod, IEmuiWindowProvider {
        private bool _enabled = true;
        private int _clicks;

        public EmuiModDescriptor Descriptor { get; } = new EmuiModDescriptor("emui.sample.dummy_a", "Dummy A");

        public override void OnInitializeMelon() => EmuiRegistry.Register(this);
        public override void OnDeinitializeMelon() => EmuiRegistry.Unregister(Descriptor.ModId);

        public void Build(IEmuiWindowBuilder ui) {
            ui.Toggle("tgl_enabled", "Dummy A enabled", _enabled, v => {
                _enabled = v;
                LoggerInstance.Msg($"tgl_enabled = {v}");
            });
            ui.Button("btn_ping", "Ping", () => LoggerInstance.Msg($"ping #{++_clicks}"));
        }

        public void OnClosed() => LoggerInstance.Msg("window closed (unmounted)");
    }
}
