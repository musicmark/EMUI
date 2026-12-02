// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Collections.Generic;
using EMUI.O5Kit.Core;
using UnityEngine;

namespace EMUI.Host.Systems {
    /// <summary>
    /// 창별 중첩 Canvas 격리 (sub_canvas_per_window, ARCHITECTURE.md §3-1).
    /// 창마다 정렬 재정의(overrideSorting) Canvas + GraphicRaycaster를 두고, 형제 순서(앞뒤)에 맞춰 sortingOrder를 직접 매깁니다.
    /// 그래야 한 창의 메시 재구성이 다른 창으로 번지지 않으면서도 클릭 판정(레이캐스트)이 화면에 보이는 앞뒤 순서와 같아집니다
    /// (Phase 2에서 정렬 재정의 없이 넣었을 때 깨졌던 부분).
    ///
    /// 정렬 순서 배치: 팝업 레이어(툴팁·색 선택 팝업) = 32767(Unity 최대값), 맨 앞 창 = 32766, 뒤 창일수록 1씩 낮춤.
    /// 창은 내용을 잘라 내므로(ClipContent) 창 밖으로 나가야 하는 팝업은 팝업 레이어에 둡니다. 같은 sortingOrder끼리는
    /// 레이캐스트 앞뒤가 정해지지 않으므로 팝업과 창은 다른 값을 씁니다.
    /// 참고: Screen Space Overlay에서는 레이캐스트가 sortingOrder를 정렬 레이어보다 먼저 비교하므로, 다른 모드가 32767로 띄운
    /// 전체 화면 차단막(예: UMM 창이 열려 있을 때의 "UMM blocking UI")이 있으면 그동안은 그 차단막이 클릭을 받습니다
    /// (O5Kit 기본값 32767을 쓰던 Phase 2에서도 같은 값끼리 비겨 차단막이 앞섰습니다).
    /// </summary>
    internal sealed class WindowLayers {
        public const int MaxOrder = 32767;
        /// <summary>맨 앞 창의 sortingOrder (팝업 레이어 바로 아래).</summary>
        public const int FrontWindowOrder = MaxOrder - 1;
        /// <summary>격리하지 않은 창(힌트 false)이 남는 루트 Canvas. 격리된 창보다 항상 뒤입니다.</summary>
        public const int RootOrder = MaxOrder - 2000;

        public RectTransform Popups { get; }
        private readonly List<O5Window> _order = new List<O5Window>();

        public WindowLayers(O5Canvas canvas) {
            canvas.Canvas.sortingOrder = RootOrder;
            var go = new GameObject("EMUI.Popups", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas.Root.transform, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var c = go.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = MaxOrder;
            O5ColorSpace.EnableGammaVertexColors(c);
            go.AddComponent<UnityEngine.UI.GraphicRaycaster>(); // 색 선택 팝업 클릭용 (툴팁은 blocksRaycasts = false)
            Popups = rt;
        }

        /// <summary>창 루트에 정렬 재정의 Canvas를 붙입니다. 정렬 순서는 <see cref="Restack"/>에서 매깁니다.</summary>
        public static void Isolate(O5Window w) {
            var go = w.Rect.gameObject;
            if (go.GetComponent<Canvas>() != null) return;
            var c = go.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = FrontWindowOrder;
            O5ColorSpace.EnableGammaVertexColors(c);
            go.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        }

        /// <summary>
        /// 형제 순서대로 맨 앞 창 = 32766, 그 뒤로 1씩 낮춥니다. 바뀐 게 없으면 아무것도 하지 않습니다.
        /// </summary>
        public bool Restack(IEnumerable<O5Window> windows) {
            _order.Clear();
            foreach (var w in windows) if (!w.IsDisposed && w.Rect != null && w.Rect.GetComponent<Canvas>() != null) _order.Add(w);
            _order.Sort((a, b) => a.Rect.GetSiblingIndex().CompareTo(b.Rect.GetSiblingIndex()));
            bool changed = false;
            int n = _order.Count;
            for (int i = 0; i < n; i++) {
                var c = _order[i].Rect.GetComponent<Canvas>();
                int want = FrontWindowOrder - (n - 1 - i);
                if (c.sortingOrder != want) { c.sortingOrder = want; changed = true; }
            }
            if (Popups.GetSiblingIndex() != Popups.parent.childCount - 1) Popups.SetAsLastSibling();
            return changed;
        }
    }
}
