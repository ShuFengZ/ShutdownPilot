using System;
using System.Diagnostics;
using System.IO;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 每日关机用 Windows 计划任务实现：由系统在指定时刻执行，
    /// 即使本程序没运行、甚至中途重启过电脑，依然有效。
    /// 任务比目标时刻提前 LeadMinutes 触发，并带同样长度的倒计时，
    /// 让 Windows 自己弹出系统级的关机提示 —— 这层提醒不依赖本程序是否在运行。
    /// </summary>
    internal static class DailyTaskService
    {
        /// <summary>任务名放在计划任务根目录，建子文件夹在某些系统上需要额外权限。</summary>
        private const string TaskName = "ShutdownPilot-DailyShutdown";

        /// <summary>任务比目标时刻提前多少分钟触发，同时也是 shutdown /t 倒计时的长度。</summary>
        public const int LeadMinutes = 5;

        /// <summary>显示在 Windows 关机提示框里的说明。</summary>
        private const string ShutdownComment = "ShutdownPilot 每日计划关机，打开 ShutdownPilot 可取消";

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
            var (triggerHour, triggerMinute) = GetTriggerTime(hour, minute);

            // /TR 的值必须是「完整命令行」：引号要同时包住 exe 路径和它的参数。
            // 只引 exe 的话，/s /t 300 会被 schtasks 当成它自己的参数，
            // 报「无效参数/选项 - '300'」并创建失败。
            // /c 的说明自带一层引号，在外层引号里要写成 \"，
            // schtasks 按命令行规则解析后会把它还原成字面引号传给 shutdown.exe。
            var arguments = $"/Create /TN \"{TaskName}\" /TR \"{ShutdownExePath} /s /t {LeadMinutes * 60} /c \\\"{ShutdownComment}\\\"\" /SC DAILY /ST {triggerHour:00}:{triggerMinute:00} /F";

            return Run(arguments) == 0;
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
