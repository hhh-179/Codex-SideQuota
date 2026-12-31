using System.Windows.Media;

namespace DeepSeekQuotaBar
{
    /// <summary>
    /// 浅色 / 深色两套界面调色板。浅色值保持 v2.1.0 已验证的配色；
    /// 深色值按 balance-dsh 在 DSH 深色主题下的变量口径换算（成功/警告/错误半透明底色叠加在 #1B1B1C 上）。
    /// </summary>
    internal sealed class ThemePalette
    {
        public bool IsDark;
        public SolidColorBrush Surface;
        public SolidColorBrush MutedText;
        public SolidColorBrush OffPeakText;
        public SolidColorBrush PeakText;
        public SolidColorBrush HealthyText;
        public SolidColorBrush HealthyBack;
        public SolidColorBrush HealthyHoverBack;
        public SolidColorBrush LowText;
        public SolidColorBrush LowBack;
        public SolidColorBrush LowHoverBack;
        public SolidColorBrush DepletedText;
        public SolidColorBrush DepletedBack;
        public SolidColorBrush DepletedHoverBack;
        public SolidColorBrush TimelineGreen;
        public SolidColorBrush TimelineRed;
        public SolidColorBrush TimelineBorder;
        public SolidColorBrush TimelinePointer;

        public static readonly ThemePalette Light = CreateLight();
        public static readonly ThemePalette Dark = CreateDark();

        private static SolidColorBrush MakeBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static ThemePalette CreateLight()
        {
            ThemePalette p = new ThemePalette();
            p.IsDark = false;
            p.Surface = MakeBrush(249, 250, 252);          // #F9FAFC
            p.MutedText = MakeBrush(130, 133, 137);        // #828589
            p.OffPeakText = MakeBrush(34, 197, 94);        // #22C55E
            p.PeakText = MakeBrush(229, 72, 77);           // #E5484D
            p.HealthyText = MakeBrush(34, 197, 94);
            p.HealthyBack = MakeBrush(218, 242, 228);      // rgba(34,197,94,.15) over #F9FAFC
            p.HealthyHoverBack = MakeBrush(202, 238, 217);
            p.LowText = MakeBrush(217, 119, 6);            // #D97706
            p.LowBack = MakeBrush(244, 230, 215);
            p.LowHoverBack = MakeBrush(242, 221, 198);
            p.DepletedText = MakeBrush(229, 72, 77);
            p.DepletedBack = MakeBrush(246, 223, 226);
            p.DepletedHoverBack = MakeBrush(244, 207, 210);
            p.TimelineGreen = MakeBrush(2, 240, 82);       // #02F052
            p.TimelineRed = MakeBrush(254, 4, 4);          // #FE0404
            p.TimelineBorder = MakeBrush(165, 167, 170);   // #A5A7AA
            p.TimelinePointer = MakeBrush(0, 0, 0);
            return p;
        }

        private static ThemePalette CreateDark()
        {
            ThemePalette p = new ThemePalette();
            p.IsDark = true;
            p.Surface = MakeBrush(27, 27, 28);             // #1B1B1C（DSH 深色侧栏底色）
            p.MutedText = MakeBrush(154, 157, 163);        // #9A9DA3
            p.OffPeakText = MakeBrush(34, 197, 94);        // #22C55E
            p.PeakText = MakeBrush(229, 72, 77);           // #E5484D
            p.HealthyText = MakeBrush(34, 197, 94);
            p.HealthyBack = MakeBrush(28, 52, 38);         // #1C3426
            p.HealthyHoverBack = MakeBrush(29, 64, 43);    // #1D402B
            p.LowText = MakeBrush(217, 119, 6);            // #D97706
            p.LowBack = MakeBrush(56, 41, 25);             // #382919
            p.LowHoverBack = MakeBrush(69, 47, 23);        // #452F17
            p.DepletedText = MakeBrush(229, 72, 77);
            p.DepletedBack = MakeBrush(57, 34, 35);        // #392223
            p.DepletedHoverBack = MakeBrush(75, 38, 40);   // #4B2628
            p.TimelineGreen = MakeBrush(2, 240, 82);       // #02F052 保持高饱和
            p.TimelineRed = MakeBrush(254, 4, 4);          // #FE0404
            p.TimelineBorder = MakeBrush(116, 118, 122);   // #74767A
            p.TimelinePointer = MakeBrush(230, 230, 232);  // #E6E6E8 深色下改为浅色指针
            return p;
        }
    }
}
