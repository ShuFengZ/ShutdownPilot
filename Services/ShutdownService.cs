using System;
using System.Diagnostics;
using System.IO;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 关机命令封装。
    /// 一律走 %SystemRoot%\System32 下的绝对路径而不依赖 PATH，避免被同名的恶意 shutdown.exe 抢先。
    /// </summary>
    internal static class ShutdownService
    {
        /// <summary>shutdown /a 在没有待执行关机时的退出码（ERROR_NO_SHUTDOWN_IN_PROGRESS）。</summary>
        public const int ErrorNoShutdownInProgress = 1116;

        private static string ShutdownExe
        {
            get
            {
                var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
                return Path.Combine(systemDir, "shutdown.exe");
            }
        }

        /// <summary>
        /// 安排关机。注意：seconds 大于 0 时 Windows 会隐含 /f，
        /// 即强制关闭所有程序，未保存的文档会丢失 —— 这是系统行为，无法绕开。
        /// </summary>
        public static int Schedule(int seconds)
        {
            // 绝不把负值悄悄夹成 0 —— 那等于「立即强制关机」，宁可报错。
            if (seconds < 0) return -1;

            return Run($"/s /t {seconds} /c \"ShutdownPilot 计划关机\"");
        }

        /// <summary>取消待执行的关机。</summary>
        public static int Abort()
        {
            return Run("/a");
        }

        /// <summary>执行 shutdown.exe 并返回退出码，启动失败返回 -1。</summary>
        private static int Run(string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = ShutdownExe,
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
                Debug.WriteLine("执行 shutdown.exe 失败: " + ex.Message);
                return -1;
            }
        }
    }
}
