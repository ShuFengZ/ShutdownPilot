using System;
using System.Runtime.InteropServices;

namespace ShutdownPilot.Services
{
    internal static class NativeMethods
    {
        /// <summary>
        /// 释放 GetHicon 创建的图标句柄。托盘图标每分钟重绘一次，不释放会稳定泄漏 GDI 句柄。
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }
}
