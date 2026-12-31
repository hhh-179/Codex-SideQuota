using System;
using System.Windows;
using System.Windows.Media;

namespace DeepSeekQuotaBar
{
    /// <summary>
    /// 北京时间一整天的峰谷色带 + 当前时刻指针。
    /// 绿色 = 空闲，红色 = 高峰；指针按时刻在 00:00→24:00 的轨道上移动。
    /// 视觉规格取自 rannist/balance-dsh 的新版侧栏刻度条（1px 中性描边、内缩 2px 色带、2px 指针）。
    /// </summary>
    public sealed class TimelineBar : FrameworkElement
    {
        private SolidColorBrush _greenBrush;
        private SolidColorBrush _redBrush;
        private SolidColorBrush _pointerBrush;
        private Pen _borderPen;
        private bool[] _peakHours;
        private double _pointerFraction;

        public TimelineBar()
        {
            SnapsToDevicePixels = true;
            IsHitTestVisible = false;
            SetPalette(ThemePalette.Light);
        }

        public void Update(bool[] peakHours, double pointerFraction)
        {
            _peakHours = peakHours;
            _pointerFraction = pointerFraction;
            InvalidateVisual();
        }

        /// <summary>切换调色板：浅色指针为黑色，深色指针为浅色，描边和色带同步取主题色。</summary>
        internal void SetPalette(ThemePalette palette)
        {
            if (palette == null) palette = ThemePalette.Light;
            _greenBrush = palette.TimelineGreen;
            _redBrush = palette.TimelineRed;
            _pointerBrush = palette.TimelinePointer;
            _borderPen = new Pen(palette.TimelineBorder, 1.0);
            _borderPen.Freeze();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            const double inset = 2.0;
            double bandWidth = Math.Max(0.0, w - 2.0 * inset);
            double bandHeight = Math.Max(0.0, h - 2.0 * inset);
            Rect bandRect = new Rect(inset, inset, bandWidth, bandHeight);

            // 色带裁剪在圆角内，和描边之间保留一圈空隙。
            dc.PushClip(new RectangleGeometry(bandRect, bandHeight / 2.0, bandHeight / 2.0));
            int i = 0;
            while (i < 24)
            {
                bool peak = _peakHours != null && _peakHours.Length == 24 && _peakHours[i];
                int j = i + 1;
                while (j < 24)
                {
                    bool nextPeak = _peakHours != null && _peakHours.Length == 24 && _peakHours[j];
                    if (nextPeak != peak) break;
                    j++;
                }
                double x0 = inset + bandWidth * (i / 24.0);
                double x1 = inset + bandWidth * (j / 24.0);
                dc.DrawRectangle(peak ? _redBrush : _greenBrush, null, new Rect(x0, inset, x1 - x0, bandHeight));
                i = j;
            }
            dc.Pop();

            // 中性灰 1px 外描边（深色主题使用在深底上可见的中灰）。
            double radius = Math.Max(0.0, (h - 1.0) / 2.0);
            dc.DrawRoundedRectangle(null, _borderPen, new Rect(0.5, 0.5, Math.Max(0.0, w - 1.0), Math.Max(0.0, h - 1.0)), radius, radius);

            // 2px 指针，两端与轨道外缘平齐；颜色由主题决定。
            double fraction = _pointerFraction;
            if (Double.IsNaN(fraction) || fraction < 0) fraction = 0;
            if (fraction > 1) fraction = 1;
            double center = inset + fraction * bandWidth;
            dc.DrawRectangle(_pointerBrush, null, new Rect(center - 1.0, 0.0, 2.0, h));
        }
    }
}
