// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using EMUI.Bridge;
using EMUI.O5Kit.Core;
using EMUI.O5Kit.Factory;
using UnityEngine;

namespace EMUI.Host {
    /// <summary>Bridge의 최소 위젯 API를 O5Kit(EMUI.Core) 컨트롤로 구현합니다.</summary>
    internal sealed class O5WindowBuilder : IEmuiWindowBuilder {
        private readonly O5Context _ctx;
        private readonly Transform _content;
        private readonly string _modId;
        private readonly List<O5Object> _controls;
        private readonly Action<string, Exception> _fault;

        public O5WindowBuilder(O5Context ctx, Transform content, string modId, List<O5Object> controls, Action<string, Exception> fault) {
            _ctx = ctx;
            _content = content;
            _modId = modId;
            _controls = controls;
            _fault = fault;
        }

        public void Toggle(string id, string label, bool value, Action<bool> onChanged) {
            var row = O5Factory.Row(_ctx, _content);
            _controls.Add(O5Factory.Toggle(_ctx, row, id, o => {
                o.Text = label;
                o.DefaultValue = value;
                o.Value = value;
                o.OnChanged = v => Guard(() => onChanged?.Invoke(v));
            }));
        }

        public void Button(string id, string label, Action onClick) {
            var row = O5Factory.Row(_ctx, _content);
            _controls.Add(O5Factory.Button(_ctx, row, id, o => {
                o.Text = label;
                o.OnClick = () => Guard(() => onClick?.Invoke());
            }));
        }

        // 크래시 격리: 모드 콜백 예외는 Host가 해당 창만 에러 카드로 바꿉니다.
        private void Guard(Action action) {
            try { action(); }
            catch (Exception e) { _fault("callback", e); }
        }
    }
}
