// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Bridge;
using EMUI.Sample.Settings;
using EMUI.Sample.SpeedMod;
using MelonLoader;

[assembly: MelonInfo(typeof(SpeedModMain), "EMUI.Sample.SpeedMod", "0.3.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.SpeedMod {
    /// <summary>[EmuiWindow] 생성 창을 등록하는 최소 모드 (Host가 .emui 원문으로 창을 구성).</summary>
    public sealed class SpeedModMain : MelonMod {
        private readonly SpeedModSettings _settings = new SpeedModSettings();

        public override void OnInitializeMelon() {
            _settings.RegisterWindow(onClosed: () => LoggerInstance.Msg($"closed: Enabled={_settings.Enabled}, Speed={_settings.Speed:F2}, Mode={_settings.Mode}"));
            // 계약 1.1: 중앙 단축키 테이블. 충돌 감지·재지정·입력칸 포커스 중 차단은 Host가 처리합니다.
            EmuiHotkeys.Register(SpeedModSettings.EmuiDescriptor.ModId, "toggle_enabled", "Speed Mod 켜기/끄기", "Ctrl+Shift+S", () => {
                _settings.Enabled = !_settings.Enabled;
                LoggerInstance.Msg($"hotkey: Enabled={_settings.Enabled}");
            });
        }

        public override void OnDeinitializeMelon() {
            EmuiHotkeys.UnregisterAll(SpeedModSettings.EmuiDescriptor.ModId);
            EmuiRegistry.Unregister(SpeedModSettings.EmuiDescriptor.ModId);
        }
    }
}
