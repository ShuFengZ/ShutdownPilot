using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using ShutdownPilot.Models;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 每日关机用 Windows 计划任务实现：由系统在指定时刻执行，
    /// 即使本程序没运行、甚至中途重启过电脑，依然有效。
    /// 任务比目标时刻提前 LeadMinutes 触发，并带同样长度的倒计时，
    /// 让 Windows 自己弹出系统级的关机提示 —— 这层提醒不依赖本程序是否在运行。
    /// 任务通过 XML 定义注册（而不是 schtasks 的命令行参数），
    /// 因为「到点唤醒电脑」和电池相关的设置命令行根本设不了。
    /// 登录类型为 S4U（不管用户是否登录都要运行、不存储密码；关机是本地操作，
    /// 不受 S4U「只能访问本地资源」的限制），并以最高权限运行。
    /// 实测：非提权进程注册 S4U 或 HighestAvailable 都会「拒绝访问」，
    /// 所以程序在 app.manifest 里声明 requireAdministrator，启动时提权一次。
    /// 每日/每周共用同一条任务（同名 /Create /F 覆盖）：每周模式把 ScheduleByDay
    /// 换成 ScheduleByWeek，其余设置完全相同。
    /// </summary>
    internal static class DailyTaskService
    {
        /// <summary>
        /// 任务名放在计划任务根目录，建子文件夹在某些系统上需要额外权限。
        /// 名字里的 Daily 是历史原因：每日/每周共用这一条任务，保持不变以免升级后旧任务变成孤儿。
        /// </summary>
        private const string TaskName = "ShutdownPilot-DailyShutdown";

        /// <summary>任务比目标时刻提前多少分钟触发，同时也是 shutdown /t 倒计时的长度。</summary>
        public const int LeadMinutes = 5;

        /// <summary>显示在 Windows 关机提示框里的说明（每日模式）。</summary>
        private const string DailyShutdownComment = "ShutdownPilot 每日计划关机，打开 ShutdownPilot 可取消";

        /// <summary>显示在 Windows 关机提示框里的说明（每周模式）。</summary>
        private const string WeeklyShutdownComment = "ShutdownPilot 每周计划关机，打开 ShutdownPilot 可取消";

        private static string SchtasksExe
        {
            get
            {
                var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
                return Path.Combine(systemDir, "schtasks.exe");
            }
        }

        /// <summary>创建每日任务。失败返回 false。</summary>
        public static bool Create(int hour, int minute)
        {
            return Create(TaskName, hour, minute, null);
        }

        /// <summary>按任务名创建每日任务。测试时可以传别的名字，不碰真实任务。</summary>
        internal static bool Create(string taskName, int hour, int minute)
        {
            return Create(taskName, hour, minute, null);
        }

        /// <summary>创建每周任务：只在选定的星期几触发。失败返回 false。</summary>
        public static bool CreateWeekly(DayOfWeek day, int hour, int minute)
        {
            return Create(TaskName, hour, minute, day);
        }

        /// <summary>按任务名创建每周任务。测试时可以传别的名字，不碰真实任务。</summary>
        internal static bool CreateWeekly(string taskName, DayOfWeek day, int hour, int minute)
        {
            return Create(taskName, hour, minute, day);
        }

        private static bool Create(string taskName, int hour, int minute, DayOfWeek? weekday)
        {
            // 状态文件里的枚举值可能越界（DCJS 不做范围检查），写 XML 前先挡住
            if (weekday.HasValue && ((int)weekday.Value < 0 || (int)weekday.Value > 6))
                return false;

            var xml = BuildTaskXml(hour, minute, weekday);
            var path = Path.Combine(Path.GetTempPath(), "ShutdownPilot-Task.xml");

            try
            {
                // 任务计划程序自己导出的 XML 就是 UTF-16，照这个编码写最稳
                File.WriteAllText(path, xml, Encoding.Unicode);
                return Run($"/Create /TN \"{taskName}\" /XML \"{path}\" /F") == 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("写入任务 XML 失败: " + ex.Message);
                return false;
            }
            finally
            {
                try { File.Delete(path); }
                catch { /* 临时文件删不掉也无妨，下次会被覆盖 */ }
            }
        }

        /// <summary>
        /// 任务的 XML 定义。<Settings> 子元素的顺序必须和任务计划程序导出的一致，
        /// 顺序错了 /Create /XML 会报「格式不正确」。
        /// 只写非默认项。StartWhenAvailable 保持默认的 false 很重要：
        /// 错过的触发不能补跑，否则电脑一开机就可能被关机。
        /// weekday 为 null 是每日任务（ScheduleByDay），否则是每周任务（ScheduleByWeek）。
        /// </summary>
        private static string BuildTaskXml(int hour, int minute, DayOfWeek? weekday)
        {
            var (triggerHour, triggerMinute) = GetTriggerTime(hour, minute);
            var startBoundary = $"{DateTime.Today:yyyy-MM-dd}T{triggerHour:00}:{triggerMinute:00}:00";
            var userId = $@"{Environment.UserDomainName}\{Environment.UserName}";

            string scheduleBlock;
            string description;
            string comment;
            if (weekday.HasValue)
            {
                var triggerDay = GetTriggerDayOfWeek(weekday.Value, hour, minute);
                scheduleBlock = $@"<ScheduleByWeek>
        <DaysOfWeek>
          <{DayElementNames[(int)triggerDay]} />
        </DaysOfWeek>
        <WeeksInterval>1</WeeksInterval>
      </ScheduleByWeek>";
                description = $"ShutdownPilot 每周关机：每周{WeekdayText.Chinese(weekday.Value)} {hour:00}:{minute:00} 关机（由 ShutdownPilot 创建，到点前 {LeadMinutes} 分钟提醒）";
                comment = WeeklyShutdownComment;
            }
            else
            {
                scheduleBlock = @"<ScheduleByDay>
        <DaysInterval>1</DaysInterval>
      </ScheduleByDay>";
                description = $"ShutdownPilot 每日关机：每天 {hour:00}:{minute:00} 关机（由 ShutdownPilot 创建，到点前 {LeadMinutes} 分钟提醒）";
                comment = DailyShutdownComment;
            }

            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{Xml(userId)}</Author>
    <Description>{Xml(description)}</Description>
  </RegistrationInfo>
  <Triggers>
    <CalendarTrigger>
      <StartBoundary>{startBoundary}</StartBoundary>
      <Enabled>true</Enabled>
      {scheduleBlock}
    </CalendarTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{Xml(userId)}</UserId>
      <LogonType>S4U</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <WakeToRun>true</WakeToRun>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{Xml(ShutdownExePath)}</Command>
      <Arguments>/s /t {LeadMinutes * 60} /c ""{Xml(comment)}""</Arguments>
    </Exec>
  </Actions>
</Task>";
        }

        /// <summary>转义 XML 文本节点里的特殊字符（&amp; &lt; &gt; 引号等）。</summary>
        private static string Xml(string value)
        {
            return SecurityElement.Escape(value) ?? string.Empty;
        }

        /// <summary>
        /// 计划任务实际触发的时刻 = 目标时刻减去提前量。
        /// 目标在 00:00~00:04 时会绕到前一天，但「每天 23:55」和「每天 00:00 提前 5 分钟」
        /// 是同一件事，所以对一天取模即可，不用碰日期。
        /// </summary>
        public static (int Hour, int Minute) GetTriggerTime(int hour, int minute)
        {
            var total = (hour * 60 + minute - LeadMinutes + 1440) % 1440;
            return (total / 60, total % 60);
        }

        /// <summary>
        /// 每周任务实际触发的星期几。目标在 00:00~00:04 时提前量绕到前一天，
        /// 星期也要回退一天（周一 00:03 → 周日 23:58 触发），否则关机会落在错误的星期。
        /// 每日任务没有星期概念，不受影响。
        /// </summary>
        public static DayOfWeek GetTriggerDayOfWeek(DayOfWeek targetDay, int hour, int minute)
        {
            var wraps = hour * 60 + minute < LeadMinutes;
            return wraps ? (DayOfWeek)(((int)targetDay + 6) % 7) : targetDay;
        }

        /// <summary>下标 = (int)DayOfWeek（周日=0）。任务 XML 的星期元素名是英文，与系统区域无关。</summary>
        private static readonly string[] DayElementNames =
            { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

        /// <summary>删除每日任务（不存在时也会返回 false）。</summary>
        public static bool Delete()
        {
            return Run($"/Delete /TN \"{TaskName}\" /F") == 0;
        }

        public static bool Exists()
        {
            return Run($"/Query /TN \"{TaskName}\"") == 0;
        }

        private static string ShutdownExePath
        {
            get
            {
                var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
                return Path.Combine(systemDir, "shutdown.exe");
            }
        }

        private static int Run(string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = SchtasksExe,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (var process = Process.Start(startInfo))
                {
                    if (process == null) return -1;
                    if (!process.WaitForExit(15000))
                    {
                        process.Kill();
                        return -1;
                    }
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("执行 schtasks.exe 失败: " + ex.Message);
                return -1;
            }
        }
    }
}
