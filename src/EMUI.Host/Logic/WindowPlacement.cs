// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace EMUI.Host.Logic {
    /// <summary>캔버스 좌표의 사각형. 중심(<see cref="X"/>,<see cref="Y"/>) 기준이며 원점은 캔버스 중앙(O5Window 좌표계).</summary>
    public struct WinRect {
        public WinRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
        public float X, Y, W, H;
        public float Left => X - W / 2f;
        public float Right => X + W / 2f;
        public float Bottom => Y - H / 2f;
        public float Top => Y + H / 2f;
        public bool Contains(float px, float py) => px >= Left && px <= Right && py >= Bottom && py <= Top;
        public override string ToString() => $"({X:0},{Y:0} {W:0}x{H:0})";
    }

    /// <summary>창 배치 계산 (스마트 캐스케이드, 경계 클램핑, 계단식/바둑판 정렬).</summary>
    public static class WindowPlacement {
        public const float CascadeStep = 32f;

        /// <summary>창 전체가 캔버스 안에 들어오도록 중심을 옮깁니다. 창이 캔버스보다 크면 상단·왼쪽을 맞춥니다.</summary>
        public static WinRect Clamp(WinRect r, float canvasW, float canvasH) {
            float halfW = canvasW / 2f, halfH = canvasH / 2f;
            r.X = r.W >= canvasW ? -halfW + r.W / 2f : Math.Max(-halfW + r.W / 2f, Math.Min(halfW - r.W / 2f, r.X));
            r.Y = r.H >= canvasH ? halfH - r.H / 2f : Math.Max(-halfH + r.H / 2f, Math.Min(halfH - r.H / 2f, r.Y));
            return r;
        }

        /// <summary>
        /// 새 창 위치 (Windows의 새 창처럼): 기준 창(<paramref name="anchor"/>, 보통 런처나 방금 쓰던 창)의 왼쪽 위 모서리에서
        /// 오른쪽 아래로 한 칸 비켜 연 뒤, 기존 창과 왼쪽 위 모서리가 겹치지 않을 때까지 한 칸씩 더 비키고 화면 안으로 클램핑합니다.
        /// 기준 창이 없으면 화면 중앙에서 시작합니다.
        /// </summary>
        public static WinRect PlaceNew(float w, float h, IReadOnlyList<WinRect> existing, float canvasW, float canvasH, WinRect? anchor = null) {
            var start = anchor is WinRect a
                ? new WinRect(a.Left + CascadeStep + w / 2f, a.Top - CascadeStep - h / 2f, w, h)
                : new WinRect(0f, 0f, w, h);
            for (int i = 0; i < 64; i++) {
                var c = Clamp(new WinRect(start.X + i * CascadeStep, start.Y - i * CascadeStep, w, h), canvasW, canvasH);
                bool taken = false;
                foreach (var e in existing) {
                    if (Math.Abs(e.Left - c.Left) < CascadeStep / 2f && Math.Abs(e.Top - c.Top) < CascadeStep / 2f) { taken = true; break; }
                }
                if (!taken) return c;
            }
            return Clamp(start, canvasW, canvasH);
        }

        /// <summary>계단식 정렬: 왼쪽 위에서부터 CascadeStep씩 내려가며 배치합니다.</summary>
        public static List<WinRect> Cascade(IReadOnlyList<WinRect> windows, float canvasW, float canvasH) {
            var result = new List<WinRect>();
            float margin = 24f;
            for (int i = 0; i < windows.Count; i++) {
                var w = windows[i];
                float left = -canvasW / 2f + margin + i * CascadeStep;
                float top = canvasH / 2f - margin - i * CascadeStep;
                result.Add(Clamp(new WinRect(left + w.W / 2f, top - w.H / 2f, w.W, w.H), canvasW, canvasH));
            }
            return result;
        }

        /// <summary>바둑판 정렬: 창 수에 맞는 격자로 캔버스를 나눠 각 칸에 맞춥니다(최소 크기는 존중).</summary>
        public static List<WinRect> Tile(IReadOnlyList<WinRect> windows, IReadOnlyList<(float minW, float minH)> minSizes, float canvasW, float canvasH) {
            var result = new List<WinRect>();
            int n = windows.Count;
            if (n == 0) return result;
            int cols = (int)Math.Ceiling(Math.Sqrt(n));
            int rows = (int)Math.Ceiling(n / (double)cols);
            float gap = 8f;
            float cellW = (canvasW - gap * (cols + 1)) / cols;
            float cellH = (canvasH - gap * (rows + 1)) / rows;
            for (int i = 0; i < n; i++) {
                int c = i % cols, r = i / cols;
                float w = Math.Max(cellW, minSizes[i].minW);
                float h = Math.Max(cellH, minSizes[i].minH);
                float x = -canvasW / 2f + gap + c * (cellW + gap) + w / 2f;
                float y = canvasH / 2f - gap - r * (cellH + gap) - h / 2f;
                result.Add(Clamp(new WinRect(x, y, w, h), canvasW, canvasH));
            }
            return result;
        }
    }
}
