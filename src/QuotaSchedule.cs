using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeepSeekQuotaBar
{
    internal enum PricingPeriod
    {
        OffPeak,
        Peak
    }

    internal sealed class PeriodSpan
    {
        public PricingPeriod Kind;
        public long StartMs;
        public long EndMs;
        public long RemainMs;
    }

    /// <summary>
    /// DeepSeek 峰谷时段（北京时间）：工作日 09:00–12:00、14:00–18:00 为高峰；
    /// 其余时间、周末及法定节假日全天空闲。调休上班的周末也按空闲处理。
    /// 规则与 rannist/balance-dsh（MIT）的 currentPeriod / periodSpan / formatRemain 同口径。
    /// </summary>
    internal static class QuotaSchedule
    {
        private const long HourMs = 3600000L;
        private const long DayMs = 24L * HourMs;
        private const long BeijingOffsetMs = 8L * HourMs;

        // 2026、2027 年中国大陆法定节假日（只用于判断全天空闲；调休上班日不改变周末口径）。
        private static readonly HashSet<string> Holidays = new HashSet<string>(new[]
        {
            // 2026
            "2026-01-01", "2026-01-02", "2026-01-03",
            "2026-02-15", "2026-02-16", "2026-02-17", "2026-02-18", "2026-02-19", "2026-02-20", "2026-02-21", "2026-02-22", "2026-02-23",
            "2026-04-04", "2026-04-05", "2026-04-06",
            "2026-05-01", "2026-05-02", "2026-05-03", "2026-05-04", "2026-05-05",
            "2026-06-19", "2026-06-20", "2026-06-21",
            "2026-09-25", "2026-09-26", "2026-09-27",
            "2026-10-01", "2026-10-02", "2026-10-03", "2026-10-04", "2026-10-05", "2026-10-06", "2026-10-07",
            // 2027
            "2027-01-01", "2027-01-02", "2027-01-03",
            "2027-02-05", "2027-02-06", "2027-02-07", "2027-02-08", "2027-02-09", "2027-02-10", "2027-02-11", "2027-02-12", "2027-02-13",
            "2027-04-03", "2027-04-04", "2027-04-05",
            "2027-05-01", "2027-05-02", "2027-05-03", "2027-05-04", "2027-05-05",
            "2027-06-09",
            "2027-09-15",
            "2027-10-01", "2027-10-02", "2027-10-03", "2027-10-04", "2027-10-05", "2027-10-06", "2027-10-07"
        }, StringComparer.Ordinal);

        public static PricingPeriod CurrentPeriod(long atMs)
        {
            DateTime beijing = DateTimeOffset.FromUnixTimeMilliseconds(atMs).UtcDateTime.AddHours(8);
            string dateKey = beijing.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (Holidays.Contains(dateKey)) return PricingPeriod.OffPeak;
            int weekday = (int)beijing.DayOfWeek; // 0=周日 … 6=周六
            int hour = beijing.Hour;
            bool weekdayPeak = weekday >= 1 && weekday <= 5;
            bool inWindow = (hour >= 9 && hour < 12) || (hour >= 14 && hour < 18);
            return weekdayPeak && inWindow ? PricingPeriod.Peak : PricingPeriod.OffPeak;
        }

        /// <summary>当前时段区间与距离下一次切换的剩余毫秒数。</summary>
        public static PeriodSpan GetSpan(long nowMs)
        {
            PricingPeriod kind = CurrentPeriod(nowMs);
            long dayStart = DayStartMs(nowMs);
            long start = 0;
            long end = 0;
            if (kind == PricingPeriod.Peak)
            {
                long hour = (nowMs - dayStart) / HourMs;
                if (hour >= 9 && hour < 12)
                {
                    start = dayStart + 9 * HourMs;
                    end = dayStart + 12 * HourMs;
                }
                else
                {
                    start = dayStart + 14 * HourMs;
                    end = dayStart + 18 * HourMs;
                }
            }
            else
            {
                // 空闲：向前找上一个高峰结束，向后找下一个高峰开始（最多回看 60 天，覆盖长假）。
                long t = (nowMs / HourMs) * HourMs;
                for (int i = 0; i < 24 * 60; i++)
                {
                    long probe = t - HourMs;
                    if (CurrentPeriod(probe) == PricingPeriod.Peak) { start = t; break; }
                    t = probe;
                }
                t = (nowMs / HourMs) * HourMs;
                for (int i = 0; i < 24 * 60; i++)
                {
                    long probe = t + HourMs;
                    if (CurrentPeriod(probe) == PricingPeriod.Peak) { end = probe; break; }
                    t = probe;
                }
            }
            if (start == 0 || end == 0 || end <= start) return null;
            return new PeriodSpan { Kind = kind, StartMs = start, EndMs = end, RemainMs = end - nowMs };
        }

        /// <summary>把剩余毫秒压成「45m」「3h12m」「2d7h」这种短文案（与参考实现一致）。</summary>
        public static string FormatRemain(long remainMs)
        {
            long totalMin = (long)Math.Round(Math.Max(0L, remainMs) / 60000.0, MidpointRounding.AwayFromZero);
            long h = totalMin / 60;
            long m = totalMin % 60;
            if (h <= 0) return m.ToString(CultureInfo.InvariantCulture) + "m";
            if (h < 24) return m == 0 ? h.ToString(CultureInfo.InvariantCulture) + "h" : h.ToString(CultureInfo.InvariantCulture) + "h" + m.ToString(CultureInfo.InvariantCulture) + "m";
            long d = h / 24;
            long rh = h % 24;
            if (rh == 0) return m == 0 ? d.ToString(CultureInfo.InvariantCulture) + "d" : d.ToString(CultureInfo.InvariantCulture) + "d" + m.ToString(CultureInfo.InvariantCulture) + "m";
            return d.ToString(CultureInfo.InvariantCulture) + "d" + rh.ToString(CultureInfo.InvariantCulture) + "h";
        }

        /// <summary>北京时间当天 00:00 的 Unix 毫秒时间戳。</summary>
        public static long DayStartMs(long nowMs)
        {
            long shifted = nowMs + BeijingOffsetMs;
            long startShifted = (shifted / DayMs) * DayMs;
            return startShifted - BeijingOffsetMs;
        }

        /// <summary>此刻在一整天（北京时间 00:00→24:00）里的比例，0…1。</summary>
        public static double PointerFraction(long nowMs)
        {
            double fraction = (nowMs - DayStartMs(nowMs)) / (double)DayMs;
            if (fraction < 0) return 0;
            if (fraction > 1) return 1;
            return fraction;
        }

        /// <summary>北京时间当天 24 个整点小时的峰谷分布，true = 高峰（红），false = 空闲（绿）。</summary>
        public static bool[] GetPeakHours(long nowMs)
        {
            bool[] hours = new bool[24];
            long dayStart = DayStartMs(nowMs);
            for (int i = 0; i < 24; i++)
                hours[i] = CurrentPeriod(dayStart + i * HourMs) == PricingPeriod.Peak;
            return hours;
        }

        private static long BeijingMs(int year, int month, int day, int hour, int minute)
        {
            DateTime utc = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-8);
            return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        internal static bool SelfTest()
        {
            try
            {
                long workdayMorning = BeijingMs(2026, 12, 30, 8, 59);
                PeriodSpan s = GetSpan(workdayMorning);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "1m") return false;

                long peakStart = BeijingMs(2026, 12, 30, 9, 0);
                s = GetSpan(peakStart);
                if (s == null || s.Kind != PricingPeriod.Peak || FormatRemain(s.RemainMs) != "3h") return false;

                long peakEndMinus = BeijingMs(2026, 12, 30, 11, 59);
                s = GetSpan(peakEndMinus);
                if (s == null || s.Kind != PricingPeriod.Peak || FormatRemain(s.RemainMs) != "1m") return false;

                long noonBreak = BeijingMs(2026, 12, 30, 12, 0);
                s = GetSpan(noonBreak);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "2h") return false;

                long noonLater = BeijingMs(2026, 12, 30, 12, 30);
                s = GetSpan(noonLater);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "1h30m") return false;

                long afternoon = BeijingMs(2026, 12, 30, 14, 0);
                s = GetSpan(afternoon);
                if (s == null || s.Kind != PricingPeriod.Peak || FormatRemain(s.RemainMs) != "4h") return false;

                long evening = BeijingMs(2026, 12, 30, 18, 0);
                s = GetSpan(evening);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "15h") return false;

                long referenceMoment = BeijingMs(2026, 12, 30, 18, 25);
                s = GetSpan(referenceMoment);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "14h35m") return false;

                bool[] hours = GetPeakHours(referenceMoment);
                int peakCount = 0;
                for (int i = 0; i < 24; i++) { if (hours[i]) peakCount++; }
                if (peakCount != 5 || !hours[9] || !hours[11] || hours[12] || !hours[14] || !hours[17] || hours[18]) return false;

                // 2026-12-31 18:30 → 元旦假期 → 周末 → 2027-01-04 周一 09:00
                long newYearEve = BeijingMs(2026, 12, 31, 18, 30);
                s = GetSpan(newYearEve);
                if (s == null || s.Kind != PricingPeriod.OffPeak || FormatRemain(s.RemainMs) != "3d14h") return false;

                long newYearDay = BeijingMs(2027, 1, 1, 10, 0);
                if (CurrentPeriod(newYearDay) != PricingPeriod.OffPeak) return false;
                s = GetSpan(newYearDay);
                if (s == null || FormatRemain(s.RemainMs) != "2d23h") return false;
                bool[] holidayHours = GetPeakHours(newYearDay);
                for (int i = 0; i < 24; i++) { if (holidayHours[i]) return false; }

                // 调休上班的周六仍按空闲处理（与官方定价原文及参考实现一致）。
                long makeupSaturday = BeijingMs(2026, 10, 10, 10, 0);
                if (CurrentPeriod(makeupSaturday) != PricingPeriod.OffPeak) return false;

                // 周末全天空闲。
                long saturday = BeijingMs(2027, 1, 2, 10, 0);
                if (CurrentPeriod(saturday) != PricingPeriod.OffPeak) return false;

                return true;
            }
            catch { return false; }
        }
    }
}
