// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Linq;
using EMUI.Sample.Embedded;
using EMUI.Sample.Embedded.Emui;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(EmbeddedMod), "EMUI.Sample.Embedded", "0.3.0", "EMUI")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]

namespace EMUI.Sample.Embedded {
    /// <summary>
    /// source-embedded 샘플 모드. EMUI Host가 있으면 중앙 런처에 합류하고, 없으면 Ctrl+Shift+M으로 자기 창을 엽니다.
    /// --emui-embedded-test: 몇 초 뒤 동작 방식(hub/standalone)을 기록하고, 단독 실행이면 창을 열어 구성 결과를 기록합니다.
    /// </summary>
    public sealed class EmbeddedMod : MelonMod {
        private readonly EmbeddedSettings _settings = new EmbeddedSettings();
        private bool _test;
        private float _testAt = -1f;

        public override void OnInitializeMelon() {
            EmuiEmbedded.Start(_settings, "Ctrl+Shift+M");
            _test = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--emui-embedded-test", StringComparison.OrdinalIgnoreCase));
        }

        public override void OnUpdate() {
            if (!_test) return;
            if (_testAt < 0f) _testAt = Time.unscaledTime + 6f;
            if (Time.unscaledTime < _testAt) return;
            _test = false;
            var mode = EmuiEmbedded.ModeOf(_settings);
            bool open = mode == "standalone" && EmuiEmbedded.Toggle(_settings);
            LoggerInstance.Msg($"[embedded-test] mode={mode} windowOpened={open} objects={EmuiEmbedded.WindowObjectCount(_settings)} enabled={_settings.Enabled}");
        }

        public override void OnDeinitializeMelon() => EmuiEmbedded.Stop(_settings);
    }
}
