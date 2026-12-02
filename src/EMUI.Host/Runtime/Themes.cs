// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.O5Kit.Core;
using UnityEngine;

namespace EMUI.Host.Runtime {
    /// <summary>Host 테마 목록 (HostSettings.Themes와 같은 이름).</summary>
    internal static class Themes {
        /// <summary>
        /// High-Contrast: 검정 배경 + 흰 글자 + 흰 테두리. 강조색은 흰 글자와 대비가 4.5:1 이상인 진한 파랑,
        /// 포커스·호버 테두리는 노랑. O5Kit Dark 테마를 바탕으로 색만 바꿉니다.
        /// </summary>
        public static O5Theme HighContrast { get; } = O5Theme.Dark with {
            PanelBG = new Color(0f, 0f, 0f, 1f),
            TopBar = new Color(0.10f, 0.10f, 0.10f, 1f),
            MenuBG = new Color(0.06f, 0.06f, 0.06f, 1f),
            ObjectBG = new Color(0.14f, 0.14f, 0.14f, 1f),
            ObjectButton = new Color(0f, 0.30f, 0.80f, 1f),
            ObjectActive = new Color(0f, 0.36f, 0.90f, 1f),
            ObjectActiveBright = new Color(0.20f, 0.55f, 1f, 1f),
            MenuHover = new Color(1f, 0.90f, 0f, 0.35f),
            CardHeader = new Color(0.16f, 0.16f, 0.16f, 1f),
            CardPanel = new Color(0.04f, 0.04f, 0.04f, 1f),
            ButtonHover = new Color(0.10f, 0.45f, 1f, 1f),
            ButtonPressed = new Color(0f, 0.20f, 0.60f, 1f),
            Text = new Color(1f, 1f, 1f, 1f),
            TextDimAlpha = 0.85f,
            TextFaintAlpha = 0.55f,
            InactiveAlpha = 0.6f,
            TooltipBG = new Color(0f, 0f, 0f, 0.97f),
            Outline = new Color(1f, 1f, 1f, 0.9f),
            ControlOutlineIdle = new Color(1f, 1f, 1f, 0.7f),
            ControlOutlineHover = new Color(1f, 0.90f, 0f, 1f),
            SoftRed = new Color(1f, 0.45f, 0.45f, 1f),
        };

        public static O5Theme For(string name) =>
            name == "light" ? O5Theme.Light
            : name == "overlayer" ? O5Theme.Overlayer
            : name == "high_contrast" ? HighContrast
            : O5Theme.Dark;

        public static string Display(string name) =>
            name == "dark" ? "다크" : name == "light" ? "라이트" : name == "overlayer" ? "Overlayer" : name == "high_contrast" ? "고대비" : name;
    }
}
