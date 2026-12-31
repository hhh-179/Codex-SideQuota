using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeepSeekQuotaBar
{
    /// <summary>
    /// 离屏渲染真实窗口 XAML，用于设计稿核对（--render-preview &lt;png&gt; [scale] [light|dark] [widthDip]）。
    /// 样例值取自参考截图：2026-12-30 18:25 北京时间、今日 ¥1.74、余额 10.62 CNY。
    /// </summary>
    internal static class PreviewRenderer
    {
        public static int Render(string outputPath, double scale, string themeName, double widthDip)
        {
            try
            {
                if (scale <= 0 || scale > 8) scale = 1.0;
                if (widthDip < 200 || widthDip > 1200) widthDip = 267.0;
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream stream = assembly.GetManifestResourceStream("DeepSeekQuotaBar.MainWindow.xaml"))
                {
                    if (stream == null) return 2;
                    using (StreamReader reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                    {
                        Window window = (Window)System.Windows.Markup.XamlReader.Parse(reader.ReadToEnd());
                        Border surface = (Border)window.FindName("Surface");
                        TextBlock todayLabel = (TextBlock)window.FindName("TodayLabel");
                        TextBlock today = (TextBlock)window.FindName("TodayText");
                        TextBlock monthLabel = (TextBlock)window.FindName("MonthLabel");
                        TextBlock month = (TextBlock)window.FindName("MonthText");
                        TextBlock period = (TextBlock)window.FindName("PeriodText");
                        TextBlock remain = (TextBlock)window.FindName("RemainText");
                        TextBlock balance = (TextBlock)window.FindName("BalanceText");
                        Border balancePill = (Border)window.FindName("BalancePill");
                        TimelineBar timeline = (TimelineBar)window.FindName("TimelineBar");
                        ThemePalette palette = String.Equals(themeName, "dark", StringComparison.OrdinalIgnoreCase)
                            ? ThemePalette.Dark : ThemePalette.Light;

                        surface.Background = palette.Surface;
                        todayLabel.Foreground = palette.MutedText;
                        monthLabel.Foreground = palette.MutedText;
                        today.Foreground = palette.MutedText;
                        month.Foreground = palette.MutedText;
                        remain.Foreground = palette.MutedText;
                        balancePill.Background = palette.HealthyBack;
                        balance.Foreground = palette.HealthyText;
                        timeline.SetPalette(palette);

                        // 2026-12-30 18:25（北京时间）= 10:25 UTC
                        long sampleMs = (long)(new DateTime(2026, 12, 30, 10, 25, 0, DateTimeKind.Utc)
                            - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                        PeriodSpan span = QuotaSchedule.GetSpan(sampleMs);
                        today.Text = "¥1.74";
                        month.Text = "¥10.38";
                        period.Text = span != null && span.Kind == PricingPeriod.Peak ? "高峰" : "空闲";
                        period.Foreground = span != null && span.Kind == PricingPeriod.Peak ? palette.PeakText : palette.OffPeakText;
                        remain.Text = span == null ? "" : "剩 " + QuotaSchedule.FormatRemain(span.RemainMs);
                        balance.Text = "10.62 CNY";
                        timeline.Update(QuotaSchedule.GetPeakHours(sampleMs), QuotaSchedule.PointerFraction(sampleMs));

                        surface.Width = widthDip;
                        surface.Measure(new Size(widthDip, 73));
                        surface.Arrange(new Rect(0, 0, widthDip, 73));
                        surface.UpdateLayout();

                        int width = (int)Math.Round(widthDip * scale);
                        int height = (int)Math.Round(73 * scale);
                        RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
                        bitmap.Render(surface);
                        PngBitmapEncoder encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        string dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                        if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        using (FileStream file = File.Create(outputPath)) encoder.Save(file);
                        return 0;
                    }
                }
            }
            catch (Exception ex)
            {
                try { Console.Error.WriteLine(ex.ToString()); } catch { }
                return 3;
            }
        }
    }
}
