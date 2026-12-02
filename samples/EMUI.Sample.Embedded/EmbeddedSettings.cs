// SPDX-License-Identifier: LGPL-3.0-or-later
using EMUI.Attributes;

namespace EMUI.Sample.Embedded {
    /// <summary>source-embedded 샘플의 창. 생성 코드와 EMUI.Bridge 형식(사본)은 모두 이 모드 DLL 안에 있습니다.</summary>
    [EmuiWindow("UI/embedded.emui", ModId = "emui.sample.embedded", DisplayName = "Embedded Sample")]
    public partial class EmbeddedSettings {
        [EmuiBind("tgl_enabled", Persist = true)]
        public bool Enabled { get; set; } = true;

        public int Pings { get; private set; }

        [EmuiAction("btn_ping")]
        private void OnPing() => Pings++;
    }
}
