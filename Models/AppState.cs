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
        Daily = 3,

        /// <summary>每周固定时刻：同样由 Windows 计划任务驱动，只在选定的星期几触发。</summary>
        Weekly = 4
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

        /// <summary>每日/每周模式共用的关机时刻（小时）。字段名保留 Daily* 以兼容旧状态文件。</summary>
        [DataMember]
        public int DailyHour { get; set; } = 23;

        /// <summary>每日/每周模式共用的关机时刻（分钟）。</summary>
        [DataMember]
        public int DailyMinute { get; set; } = 30;

        /// <summary>每周模式选定的星期几。每日模式忽略此字段。</summary>
        [DataMember]
        public DayOfWeek WeeklyDay { get; set; } = DayOfWeek.Friday;

        /// <summary>
        /// DataContractJsonSerializer 反序列化时不执行属性初始化器：
        /// 旧状态文件里没有 WeeklyDay 时会得到 0（周日）而不是周五，这里补上默认值。
        /// 回调先于成员填充执行，文件里已有的值仍会覆盖它。
        /// </summary>
        [OnDeserializing]
        private void OnDeserializingDefaults(StreamingContext context)
        {
            WeeklyDay = DayOfWeek.Friday;
        }

        /// <summary>提前多少分钟弹出提醒。0 表示不提醒。</summary>
        [DataMember]
        public int RemindAheadMinutes { get; set; } = 5;

        /// <summary>本轮计划的提醒是否已弹出，避免每秒重复弹。</summary>
        [DataMember]
        public bool ReminderShown { get; set; }

        /// <summary>
        /// 每日/每周模式最近一次弹出提醒的本地日期，用来保证一天只提醒一次
        /// （每周模式的提醒窗口不超过 30 分钟且只在目标星期几出现，一天一次即一周一次）。
        /// 必须是可空类型：默认值若用 DateTime.MinValue（0001-01-01），
        /// DataContractJsonSerializer 按本地时区转 UTC 时会减去时区偏移，
        /// 结果超出 DateTime 下界并抛异常，导致整个状态文件写不进去。
        /// </summary>
        [DataMember]
        public DateTime? DailyReminderDate { get; set; }
    }
}
