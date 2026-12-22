using System;
using System.Runtime.Serialization;

namespace ShutdownPilot.Models
{
    /// <summary>定时方式。名称避开 ShutdownMode，以免和 System.Windows.ShutdownMode 撞名。</summary>
    public enum ScheduleMode
    {
        /// <summary>未设置计划。</summary>
        None = 0,

        /// <summary>倒计时：从现在起 N 小时 N 分后关机。</summary>
        Countdown = 1,

        /// <summary>指定时刻：到某个时间点关机，只执行一次。</summary>
        OnceAt = 2,

        /// <summary>每天固定时刻：由 Windows 计划任务驱动，本程序不在也能生效。</summary>
        Daily = 3
    }

    /// <summary>
    /// 持久化到 %LocalAppData%\ShutdownPilot\state.json 的全部状态。
    /// 倒计时和指定时刻共用 DeadlineUtc —— 两者本质相同，都是把秒数交给 shutdown /t。
    /// </summary>
    [DataContract]
    public sealed class AppState
    {
        [DataMember]
        public ScheduleMode Mode { get; set; } = ScheduleMode.None;

        /// <summary>倒计时/指定时刻的绝对到期时刻（UTC），到点后系统开始关机。</summary>
        [DataMember]
        public DateTime? DeadlineUtc { get; set; }

        [DataMember]
        public int DailyHour { get; set; } = 23;

        [DataMember]
        public int DailyMinute { get; set; } = 30;

        /// <summary>提前多少分钟弹出提醒。0 表示不提醒。</summary>
        [DataMember]
        public int RemindAheadMinutes { get; set; } = 5;

        [DataMember]
        public bool AutoStart { get; set; }

        /// <summary>本轮计划的提醒是否已弹出，避免每秒重复弹。</summary>
        [DataMember]
        public bool ReminderShown { get; set; }

        /// <summary>
        /// 每日模式最近一次弹出提醒的本地日期，用来保证一天只提醒一次。
        /// 必须是可空类型：默认值若用 DateTime.MinValue（0001-01-01），
        /// DataContractJsonSerializer 按本地时区转 UTC 时会减去时区偏移，
        /// 结果超出 DateTime 下界并抛异常，导致整个状态文件写不进去。
        /// </summary>
        [DataMember]
        public DateTime? DailyReminderDate { get; set; }
    }
}
