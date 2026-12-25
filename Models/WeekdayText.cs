using System;

namespace ShutdownPilot.Models
{
    /// <summary>
    /// 星期几的中文文案与界面下标换算。
    /// 界面 ComboBox 按中文习惯排周一..周日，而 DayOfWeek 是周日=0，两边需要换算。
    /// </summary>
    internal static class WeekdayText
    {
        /// <summary>下标 = (int)DayOfWeek（周日=0）。</summary>
        private static readonly string[] Names = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public static string Chinese(DayOfWeek day)
        {
            return Names[((int)day % 7 + 7) % 7];
        }

        /// <summary>DayOfWeek → ComboBox 下标（周一=0 .. 周日=6）。</summary>
        public static int ToComboIndex(DayOfWeek day)
        {
            return ((int)day + 6) % 7;
        }

        /// <summary>ComboBox 下标（周一=0 .. 周日=6）→ DayOfWeek。</summary>
        public static DayOfWeek FromComboIndex(int index)
        {
            return (DayOfWeek)((index + 1) % 7);
        }
    }
}
