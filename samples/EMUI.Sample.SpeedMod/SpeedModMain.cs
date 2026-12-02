// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Bridge;
using EMUI.Sample.Settings;
using EMUI.Sample.SpeedMod;
using MelonLoader;

[assembly: MelonInfo(typeof(SpeedModMain), "EMUI.Sample.SpeedMod", "0.2.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.SpeedMod {
    /// <summary>[EmuiWindow] 생성 창을 등록하는 최소 모드 (Host가 .emui 원문으로 창을 구성).</summary>
    public sealed class SpeedModMain : MelonMod {
        private readonly SpeedModSettings _settings = new SpeedModSettings();

        public override void OnInitializeMelon() =>
            _settings.RegisterWindow(onClosed: () => LoggerInstance.Msg($"closed: Enabled={_settings.Enabled}, Speed={_settings.Speed:F2}, Mode={_settings.Mode}"));

        public override void OnDeinitializeMelon() => EmuiRegistry.Unregister(SpeedModSettings.EmuiDescriptor.ModId);
    }
}
