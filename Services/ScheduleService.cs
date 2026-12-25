using System;
using System.Windows.Threading;
using ShutdownPilot.Models;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 调度核心。
    /// 倒计时和指定时刻在设置的那一刻就已经把秒数交给了 shutdown /t，
    /// 真正关机由系统负责，本程序关掉也不影响；这里只负责显示剩余时间、
    /// 到期前的提醒，以及状态自愈。
    /// </summary>
    internal sealed class ScheduleService : IDisposable
    {
        private readonly StateStore _store;
        private readonly DispatcherTimer _timer;

        public ScheduleService(StateStore store)
        {
            _store = store;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += OnTimerTick;
        }

        /// <summary>状态变化，界面需要刷新（每秒至少触发一次以更新倒计时）。</summary>
        public event Action? Changed;

        /// <summary>需要弹关机提醒，参数是剩余时间。</summary>
        public event Action<TimeSpan>? ReminderDue;

        public void Start()
        {
            // 每日/每周模式的自愈：计划任务被用户在任务计划程序里手动删掉时补回来。
            var state = _store.State;
            if (IsRecurring(state.Mode) && !DailyTaskService.Exists())
            {
                if (state.Mode == ScheduleMode.Daily)
                    DailyTaskService.Create(state.DailyHour, state.DailyMinute);
                else
                    DailyTaskService.CreateWeekly(state.WeeklyDay, state.DailyHour, state.DailyMinute);
            }

            _timer.Start();
            Tick();
        }

        /// <summary>设置倒计时。</summary>
        public (bool Ok, string Message) ApplyCountdown(TimeSpan span)
        {
            if (span < TimeSpan.FromMinutes(1))
                return (false, "倒计时至少需要 1 分钟。");

            // 必须先在 double 上做范围检查，再转 int。
            // 直接 (int) 一个超出 int 范围的 double，得到的是不确定值（x64 上是 int.MinValue），
            // 会被 ShutdownService.Schedule 当成 <= 0，结果变成「立即强制关机」。
            var totalSeconds = Math.Ceiling(span.TotalSeconds);
            if (totalSeconds > MaxScheduleSeconds)
                return (false, $"倒计时最多 {MaxScheduleSeconds / 86400} 天。");

            if (!DropDailyTaskIfAny())
                return (false, "原来的每日/每周计划任务删除失败，请到「任务计划程序」中手动删除。");

            var seconds = (int)totalSeconds;
            var code = ShutdownService.Schedule(seconds);
            if (code != 0)
                return (false, $"调用 Windows 关机命令失败（退出码 {code}）。");

            var state = _store.State;
            state.Mode = ScheduleMode.Countdown;
            state.DeadlineUtc = DateTime.UtcNow.AddSeconds(seconds);
            state.ReminderShown = false;
            _store.Save();

            return (true, $"已设置：{FormatSpan(span)} 后关机。");
        }

        /// <summary>设置指定时刻关机，只执行一次。</summary>
        public (bool Ok, string Message) ApplyOnceAt(int hour, int minute)
        {
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59)
                return (false, "时间格式不正确。");

            if (!DropDailyTaskIfAny())
                return (false, "原来的每日/每周计划任务删除失败，请到「任务计划程序」中手动删除。");

            var now = DateTime.Now;
            var target = now.Date.AddHours(hour).AddMinutes(minute);
            if (target <= now) target = target.AddDays(1);

            var span = target - now;
            var seconds = (int)Math.Ceiling(span.TotalSeconds);
            if (seconds > MaxScheduleSeconds)
                return (false, "目标时间太远，超出了 Windows 允许的范围。");

            var code = ShutdownService.Schedule(seconds);
            if (code != 0)
                return (false, $"调用 Windows 关机命令失败（退出码 {code}）。");

            var state = _store.State;
            state.Mode = ScheduleMode.OnceAt;
            state.DeadlineUtc = DateTime.UtcNow.AddSeconds(seconds);
            state.ReminderShown = false;
            _store.Save();

            return (true, $"已设置：{target:MM 月 dd 日 HH:mm} 关机。");
        }

        /// <summary>设置每天固定时刻关机（由计划任务执行）。</summary>
        public (bool Ok, string Message) ApplyDaily(int hour, int minute)
        {
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59)
                return (false, "时间格式不正确。");

            // 从倒计时/指定时刻切过来时，把还在跑的系统倒计时取消掉。
            // 必须先取消、再建任务：反过来一旦取消失败，每日任务已经建成却不记入状态，
            // 电脑会每天关机而界面毫不知情 —— 正是自愈机制想避免的那种不一致。
            var pending = ShutdownService.Abort();
            if (pending != 0 && pending != ShutdownService.ErrorNoShutdownInProgress)
                return (false, "取消原来的倒计时失败，请手动执行 shutdown /a。");

            if (!DailyTaskService.Create(hour, minute))
            {
                // 走到这里倒计时已经取消，而每日任务没建成：
                // 把原来的倒计时排回去，别让用户在毫不知情的情况下丢掉已经设好的关机。
                RestoreCountdown();
                return (false, "创建 Windows 计划任务失败，请确认 schtasks.exe 可用。");
            }

            var state = _store.State;
            state.Mode = ScheduleMode.Daily;
            state.DailyHour = hour;
            state.DailyMinute = minute;
            state.DeadlineUtc = null;
            state.ReminderShown = false;
            state.DailyReminderDate = null;
            _store.Save();

            var (triggerHour, triggerMinute) = DailyTaskService.GetTriggerTime(hour, minute);
            return (true, $"已设置：每天 {hour:00}:{minute:00} 关机，Windows 会在 {triggerHour:00}:{triggerMinute:00} 弹出系统提示。");
        }

        /// <summary>设置每周固定时刻关机（由计划任务执行，只在选定的星期几触发）。</summary>
        public (bool Ok, string Message) ApplyWeekly(DayOfWeek day, int hour, int minute)
        {
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59)
                return (false, "时间格式不正确。");
            if ((int)day < 0 || (int)day > 6)
                return (false, "星期选择不正确。");

            // 与 ApplyDaily 相同的顺序：先取消还在跑的系统倒计时，再建任务。
            // 反过来一旦取消失败，任务已建成却不记入状态，界面会毫不知情。
            var pending = ShutdownService.Abort();
            if (pending != 0 && pending != ShutdownService.ErrorNoShutdownInProgress)
                return (false, "取消原来的倒计时失败，请手动执行 shutdown /a。");

            if (!DailyTaskService.CreateWeekly(day, hour, minute))
            {
                // 倒计时已取消而任务没建成：把原来的倒计时排回去（本地没有记录时是空操作）。
                RestoreCountdown();
                return (false, "创建 Windows 计划任务失败，请确认 schtasks.exe 可用。");
            }

            var state = _store.State;
            state.Mode = ScheduleMode.Weekly;
            state.DailyHour = hour;
            state.DailyMinute = minute;
            state.WeeklyDay = day;
            state.DeadlineUtc = null;
            state.ReminderShown = false;
            state.DailyReminderDate = null;
            _store.Save();

            var (triggerHour, triggerMinute) = DailyTaskService.GetTriggerTime(hour, minute);
            // 目标在 00:00~00:04 时触发星期会回退一天，文案里如实说明
            var triggerDay = DailyTaskService.GetTriggerDayOfWeek(day, hour, minute);
            return (true, $"已设置：每周{WeekdayText.Chinese(day)} {hour:00}:{minute:00} 关机，"
                          + $"Windows 会在每周{WeekdayText.Chinese(triggerDay)} {triggerHour:00}:{triggerMinute:00} 弹出系统提示。");
        }

        /// <summary>
        /// 取消一切：既撤销系统里待执行的关机，也删除每日计划任务。
        /// 不依赖本地状态记录 —— 哪怕 state.json 丢了，只要系统里还有东西就能清掉。
        /// </summary>
        public (bool Ok, string Message) Abort()
        {
            var cancelled = new List<string>();

            // 1) 系统级待执行的关机（倒计时/指定时刻），顺带也能撤销别的程序设的关机。
            //    1116 表示本来就没有待执行的关机，属于正常情况。
            var code = ShutdownService.Abort();
            if (code == 0)
            {
                cancelled.Add("已取消待执行的关机");
            }
            else if (code != ShutdownService.ErrorNoShutdownInProgress)
            {
                return (false, $"取消系统关机失败（退出码 {code}），请手动执行 shutdown /a。");
            }

            // 2) 每日计划任务
            if (DailyTaskService.Exists())
            {
                if (!DailyTaskService.Delete())
                    return (false, "删除每日计划任务失败，请到「任务计划程序」中手动删除。");

                cancelled.Add("已删除每日/每周关机计划任务");
            }

            ClearPlan();

            if (cancelled.Count == 0)
                return (true, "当前没有任何关机计划。");

            return (true, string.Join("；", cancelled) + "。");
        }

        /// <summary>
        /// 删除 Windows 里的每日/每周关机计划任务。
        /// 不依赖本地状态记录 —— 即使 state.json 丢了，也能把残留的任务清掉。
        /// </summary>
        public (bool Ok, string Message) DeleteDailyTask()
        {
            if (!DailyTaskService.Delete())
                return (false, "删除计划任务失败：任务可能已不存在，或 schtasks.exe 不可用。");

            if (IsRecurring(_store.State.Mode))
                ClearPlan();

            return (true, "已删除 Windows 计划任务，不再按每日/每周计划自动关机。");
        }

        /// <summary>延后若干分钟。每日模式下由计划任务执行，无法延后。</summary>
        public (bool Ok, string Message) Snooze(int minutes)
        {
            var state = _store.State;
            if (state.Mode != ScheduleMode.Countdown && state.Mode != ScheduleMode.OnceAt)
                return (false, "当前没有可以延后的倒计时。");

            var code = ShutdownService.Abort();
            if (code != 0 && code != ShutdownService.ErrorNoShutdownInProgress)
                return (false, $"延后失败（退出码 {code}）。");

            var seconds = Math.Max(1, minutes) * 60;
            var reschedule = ShutdownService.Schedule(seconds);
            if (reschedule != 0)
                return (false, $"重新设置失败（退出码 {reschedule}）。");

            state.DeadlineUtc = DateTime.UtcNow.AddSeconds(seconds);
            state.ReminderShown = false;
            _store.Save();

            return (true, $"已延后 {minutes} 分钟。");
        }

        /// <summary>界面上显示的主状态文字。</summary>
        public string GetStatusText()
        {
            var state = _store.State;

            switch (state.Mode)
            {
                case ScheduleMode.Countdown:
                case ScheduleMode.OnceAt:
                    if (state.DeadlineUtc.HasValue)
                    {
                        var remain = state.DeadlineUtc.Value - DateTime.UtcNow;
                        if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
                        return FormatCountdown(remain);
                    }
                    break;

                case ScheduleMode.Daily:
                    return $"每天 {state.DailyHour:00}:{state.DailyMinute:00}";

                case ScheduleMode.Weekly:
                    return $"每周{WeekdayText.Chinese(state.WeeklyDay)} {state.DailyHour:00}:{state.DailyMinute:00}";
            }

            return "未设置关机计划";
        }

        /// <summary>倒计时文字。超过一天时带上天数，否则 3 天的倒计时会显示成 72:00:00。</summary>
        private static string FormatCountdown(TimeSpan remain)
        {
            return remain.Days > 0
                ? $"{remain.Days} 天 {remain.Hours:00}:{remain.Minutes:00}:{remain.Seconds:00}"
                : $"{remain.Hours:00}:{remain.Minutes:00}:{remain.Seconds:00}";
        }

        /// <summary>界面上显示的补充说明。</summary>
        public string GetStatusDetail()
        {
            var state = _store.State;

            switch (state.Mode)
            {
                case ScheduleMode.Countdown:
                case ScheduleMode.OnceAt:
                    if (state.DeadlineUtc.HasValue)
                    {
                        var local = state.DeadlineUtc.Value.ToLocalTime();
                        return $"将于 {local:MM 月 dd 日 HH:mm:ss} 关机。关机由 Windows 执行，关闭本程序依然有效。";
                    }
                    break;

                case ScheduleMode.Daily:
                {
                    // 下次执行的时刻：今天的还没过就是今天，否则是明天。
                    var now = DateTime.Now;
                    var today = GetTodayTarget(state, now);
                    var isToday = today > now;
                    var next = isToday ? today : today.AddDays(1);
                    var until = next - now;

                    var remainText = until.TotalHours >= 1
                        ? $"{(int)until.TotalHours} 小时 {until.Minutes} 分"
                        : $"{Math.Max(1, (int)Math.Ceiling(until.TotalMinutes))} 分钟";

                    return $"下次：{(isToday ? "今天" : "明天")} {next:HH:mm}，约 {remainText} 后。"
                           + $"由 Windows 计划任务执行，本程序未运行时同样有效；到点前 {DailyTaskService.LeadMinutes} 分钟 Windows 会弹出系统提示。";
                }

                case ScheduleMode.Weekly:
                {
                    var now = DateTime.Now;
                    var next = GetNextWeeklyTarget(state, now);
                    var until = next - now;

                    // 每周的下次可能远在 ~7 天后，剩余时间文字要有「天」档
                    var remainText = until.Days >= 1
                        ? $"{until.Days} 天 {until.Hours} 小时"
                        : until.TotalHours >= 1
                            ? $"{(int)until.TotalHours} 小时 {until.Minutes} 分"
                            : $"{Math.Max(1, (int)Math.Ceiling(until.TotalMinutes))} 分钟";

                    var dayText = next.Date == now.Date
                        ? "今天"
                        : $"{next:MM 月 dd 日}（{WeekdayText.Chinese(next.DayOfWeek)}）";

                    return $"下次：{dayText} {next:HH:mm}，约 {remainText} 后。"
                           + $"由 Windows 计划任务执行，本程序未运行时同样有效；到点前 {DailyTaskService.LeadMinutes} 分钟 Windows 会弹出系统提示。";
                }

                case ScheduleMode.None:
                    return "设置后，关机由 Windows 执行，关闭本程序也不会打断倒计时。";
            }

            return string.Empty;
        }

        /// <summary>托盘悬停提示用的一句话。</summary>
        public string GetTrayText()
        {
            var state = _store.State;

            switch (state.Mode)
            {
                case ScheduleMode.Countdown:
                case ScheduleMode.OnceAt:
                    if (state.DeadlineUtc.HasValue)
                    {
                        var remain = state.DeadlineUtc.Value - DateTime.UtcNow;
                        if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
                        if (remain.Days > 0)
                            return $"ShutdownPilot - {remain.Days} 天 {remain.Hours} 小时后关机";

                        var hours = remain.Hours;
                        var minutes = remain.Minutes;
                        return hours > 0
                            ? $"ShutdownPilot - {hours} 小时 {minutes} 分后关机"
                            : $"ShutdownPilot - {minutes} 分 {remain.Seconds} 秒后关机";
                    }
                    break;

                case ScheduleMode.Daily:
                    return $"ShutdownPilot - 每天 {state.DailyHour:00}:{state.DailyMinute:00} 关机";

                case ScheduleMode.Weekly:
                    return $"ShutdownPilot - 每周{WeekdayText.Chinese(state.WeeklyDay)} {state.DailyHour:00}:{state.DailyMinute:00} 关机";
            }

            return "ShutdownPilot - 未设置关机计划";
        }

        /// <summary>托盘图标上显示的短文字（分钟数或符号）。</summary>
        public string GetTrayIconText()
        {
            var state = _store.State;

            if ((state.Mode == ScheduleMode.Countdown || state.Mode == ScheduleMode.OnceAt)
                && state.DeadlineUtc.HasValue)
            {
                var remain = state.DeadlineUtc.Value - DateTime.UtcNow;
                if (remain <= TimeSpan.Zero) return "0";

                var minutes = (int)Math.Ceiling(remain.TotalMinutes);
                return minutes < 60 ? minutes.ToString() : $"{minutes / 60}h";
            }

            if (state.Mode == ScheduleMode.Daily) return "日";
            if (state.Mode == ScheduleMode.Weekly) return "周";

            return "电";
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            Tick();
        }

        /// <summary>shutdown /t 允许的最大秒数（31,536,000 秒 = 365 天）。</summary>
        private const int MaxScheduleSeconds = 31536000;

        private void Tick()
        {
            var state = _store.State;
            var changed = false;

            if (state.Mode == ScheduleMode.Countdown || state.Mode == ScheduleMode.OnceAt)
            {
                if (state.DeadlineUtc.HasValue)
                {
                    var remain = state.DeadlineUtc.Value - DateTime.UtcNow;

                    if (remain <= TimeSpan.Zero)
                    {
                        // 到点但本程序还活着，说明系统倒计时已被 shutdown /a 取消，或关机被其它程序阻止。
                        // 清掉计划，免得界面一直停在 00:00。
                        ClearPlan();
                        changed = true;
                    }
                    else if (!state.ReminderShown && ShouldRemind(remain))
                    {
                        state.ReminderShown = true;
                        _store.Save();
                        ReminderDue?.Invoke(remain);
                        changed = true;
                    }
                }
            }
            else if (IsRecurring(state.Mode))
            {
                var now = DateTime.Now;

                // 每周模式只在目标星期几提醒。必须用「今天的时刻」而不是「下次发生时刻」：
                // 提醒窗口跨午夜时（目标 00:0x、提前 30 分钟），下次发生时刻的算法
                // 会因日期守卫在午夜翻转而弹两次。
                if (state.Mode == ScheduleMode.Daily || now.DayOfWeek == state.WeeklyDay)
                {
                    var target = GetTodayTarget(state, now);

                    if (state.DailyReminderDate != now.Date
                        && now >= target.AddMinutes(-state.RemindAheadMinutes)
                        && now < target)
                    {
                        state.DailyReminderDate = now.Date;
                        _store.Save();
                        ReminderDue?.Invoke(target - now);
                        changed = true;
                    }
                }
            }

            if (changed) _store.Save();
            Changed?.Invoke();
        }

        /// <summary>今天对应的重复关机时刻。Tick 的提醒判断和界面的「下次」文字共用，避免两边算法不一致。</summary>
        private static DateTime GetTodayTarget(AppState state, DateTime now)
        {
            return now.Date.AddHours(state.DailyHour).AddMinutes(state.DailyMinute);
        }

        /// <summary>
        /// 下次每周关机时刻（仅供界面显示，Tick 的提醒判断不能用它）。
        /// 今天星期匹配且时刻未过就是今天，否则是下一个匹配的星期几。
        /// </summary>
        private static DateTime GetNextWeeklyTarget(AppState state, DateTime now)
        {
            var today = GetTodayTarget(state, now);
            if (now.DayOfWeek == state.WeeklyDay && today > now) return today;

            var days = ((int)state.WeeklyDay - (int)now.DayOfWeek + 7) % 7;
            if (days == 0) days = 7; // 今天星期匹配但时刻已过 → 下周
            return now.Date.AddDays(days).AddHours(state.DailyHour).AddMinutes(state.DailyMinute);
        }

        /// <summary>每日/每周都是由计划任务驱动的重复模式，多处逻辑共用。</summary>
        private static bool IsRecurring(ScheduleMode mode)
        {
            return mode == ScheduleMode.Daily || mode == ScheduleMode.Weekly;
        }

        private bool ShouldRemind(TimeSpan remain)
        {
            var ahead = _store.State.RemindAheadMinutes;
            return ahead > 0 && remain <= TimeSpan.FromMinutes(ahead);
        }

        /// <summary>当前是每日/每周模式时删掉计划任务；其它模式直接返回 true。</summary>
        private bool DropDailyTaskIfAny()
        {
            return !IsRecurring(_store.State.Mode) || DailyTaskService.Delete();
        }

        /// <summary>
        /// 建每日计划任务失败后的补救：把刚取消掉的倒计时重新排回系统。
        /// 只认本地记录的到期时刻，本地没有记录或已经到点时不做任何事。
        /// 排不回去就清空本地状态 —— 界面不能继续显示一个系统里已经不存在的倒计时。
        /// </summary>
        private void RestoreCountdown()
        {
            var state = _store.State;

            if (state.Mode != ScheduleMode.Countdown && state.Mode != ScheduleMode.OnceAt) return;
            if (!state.DeadlineUtc.HasValue) return;

            var remain = state.DeadlineUtc.Value - DateTime.UtcNow;
            if (remain <= TimeSpan.Zero) return;

            var seconds = (int)Math.Ceiling(remain.TotalSeconds);
            if (ShutdownService.Schedule(seconds) != 0) ClearPlan();
        }

        private void ClearPlan()
        {
            var state = _store.State;
            state.Mode = ScheduleMode.None;
            state.DeadlineUtc = null;
            state.ReminderShown = false;
            state.DailyReminderDate = null;
            _store.Save();
        }

        private static string FormatSpan(TimeSpan span)
        {
            var hours = (int)span.TotalHours;
            var minutes = span.Minutes;
            if (hours > 0) return $"{hours} 小时 {minutes} 分钟";
            return $"{minutes} 分钟";
        }
    }
}
