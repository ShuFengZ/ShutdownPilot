using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace ShutdownPilot.Services
{
    /// <summary>开机自启：写 HKCU 的 Run 键，不需要管理员权限。</summary>
    internal static class AutoStartService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ShutdownPilot";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                {
                    return key != null && key.GetValue(ValueName) != null;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("读取开机自启状态失败: " + ex.Message);
                return false;
            }
        }

        public static void Set(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
                {
                    if (key == null) return;

                    if (enable)
                        key.SetValue(ValueName, $"\"{ExePath}\"", RegistryValueKind.String);
                    else
                        key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("写入开机自启失败: " + ex.Message);
            }
        }

        private static string ExePath
        {
            get
            {
                try
                {
                    return Process.GetCurrentProcess().MainModule?.FileName
                           ?? string.Empty;
                }
                catch
                {
                    return string.Empty;
                }
            }
        }
    }
}
