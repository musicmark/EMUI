// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace EMUI.Bridge {
    /// <summary>
    /// EMUI.Generator가 [EmuiWindow] 클래스에 구현하는 계약. Host는 슬롯(Ids) 기반 접근만 하며 리플렉션을 쓰지 않습니다.
    /// 값 종류: Bool(toggle, card), Number(slider, 숫자형 input_field), String(input_field, label),
    /// Index(dropdown·segmented 옵션 인덱스, multi_dropdown 비트마스크), Color(color_picker RGBA).
    /// </summary>
    public interface IEmuiGeneratedWindow {
        EmuiModDescriptor Descriptor { get; }
        /// <summary>창의 .emui 원문.</summary>
        string Source { get; }
        /// <summary>Persist = true인 슬롯.</summary>
        IReadOnlyList<int> PersistSlots { get; }

        bool GetBool(int slot);
        /// <returns>검증을 통과해 값이 바뀌었으면 true (false면 롤백).</returns>
        bool SetBool(int slot, bool value);
        double GetNumber(int slot);
        bool SetNumber(int slot, double value);
        string GetString(int slot);
        bool SetString(int slot, string value);
        int GetIndex(int slot);
        bool SetIndex(int slot, int value);
        uint GetColor(int slot);
        bool SetColor(int slot, uint rgba);
        object? GetObject(int slot);

        void Invoke(int slot);
        bool IsEnabled(int slot);
        bool IsVisible(int slot);
        void ResetAllToDefaults();
        /// <summary>창이 마운트될 때마다 정적 바인딩 직후 1회 호출됩니다.</summary>
        void DynamicBind(EmuiBindContext ui);
    }

    /// <summary>동적 바인딩 컨텍스트. 창이 언마운트되면 Host가 <see cref="Clear"/>합니다.</summary>
    public sealed class EmuiBindContext {
        private readonly Dictionary<int, Func<string>> _tooltips = new Dictionary<int, Func<string>>();

        public void SetTooltip(int slot, Func<string> text) {
            if (text == null) _tooltips.Remove(slot);
            else _tooltips[slot] = text;
        }

        public bool TryGetTooltip(int slot, out Func<string>? text) {
            var ok = _tooltips.TryGetValue(slot, out var t);
            text = t;
            return ok;
        }

        public void Clear() => _tooltips.Clear();
    }

    /// <summary>virtual_list 데이터 원본.</summary>
    public interface IEmuiListSource {
        int Count { get; }
        event Action? Changed;
    }

    public interface IEmuiListSource<out T> : IEmuiListSource {
        T this[int index] { get; }
    }
}
