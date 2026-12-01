// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Attributes;
using EMUI.Bridge;

namespace EMUI.Sample.Settings {
    public enum SpeedMode { Normal, Strict, Custom }

    /// <summary>ARCHITECTURE.md §4의 DX 예시를 그대로 빌드해 보는 샘플.</summary>
    [EmuiWindow("UI/settings.emui", ModId = "com.example.speedmod", DisplayName = "Speed Mod")]
    public partial class SpeedModSettings {
        [EmuiBind("tgl_enabled", Persist = true)]
        public bool Enabled { get; set; } = true;

        [EmuiBind("sld_speed", Persist = true)]
        public float Speed { get; set; } = 1.0f;

        [EmuiBind("dd_mode", Persist = true)]
        public SpeedMode Mode { get; set; } = SpeedMode.Normal;

        public float LastApplied { get; private set; }

        // 유효성 검사 실패 시 이전 값으로 자동 롤백
        [EmuiValidate("sld_speed")]
        private bool ValidateSpeed(float prevValue, float nextValue) => nextValue is >= 0.5f and <= 2.0f;

        [EmuiOnChanged("sld_speed")]
        private void OnSpeedChanged(float value) => LastApplied = value;

        [EmuiAction("btn_reset")]
        private void OnResetClicked() => ResetAllToDefaults();

        // 동적 제어용 명령형 API
        partial void OnDynamicBind(EmuiBindContext ui) {
            ui.SetTooltip(Ids.SldSpeed, () => $"Current: {Speed:F2}x");
        }
    }
}
