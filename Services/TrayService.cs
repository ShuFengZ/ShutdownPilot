using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 托盘图标。图标上直接画出剩余时间（分钟数），不用点开就能看到还剩多久。
    /// </summary>
    internal sealed class TrayService : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _openItem;
        private readonly ToolStripMenuItem _snoozeItem;
        private readonly ToolStripMenuItem _abortItem;
        private readonly ToolStripMenuItem _exitItem;

        public event Action? OpenRequested;
        public event Action? SnoozeRequested;
        public event Action? AbortRequested;
        public event Action? ExitRequested;

        public TrayService()
        {
            // 先隐藏，等单实例检查通过后再 Show()，避免第二个实例闪一下图标。
            // 图标句柄统一由 _icon 持有，Dispose 时才释放得掉。
            _icon = CreateIcon("电");
            _lastIconText = "电";

            _notifyIcon = new NotifyIcon
            {
                Icon = _icon,
                Text = "ShutdownPilot",
                Visible = false
            };

            _openItem = new ToolStripMenuItem("打开主窗口");
            _snoozeItem = new ToolStripMenuItem("延后 10 分钟");
            _abortItem = new ToolStripMenuItem("取消关机");
            _exitItem = new ToolStripMenuItem("退出 ShutdownPilot");

            _openItem.Click += (sender, args) => OpenRequested?.Invoke();
            _snoozeItem.Click += (sender, args) => SnoozeRequested?.Invoke();
            _abortItem.Click += (sender, args) => AbortRequested?.Invoke();
            _exitItem.Click += (sender, args) => ExitRequested?.Invoke();

            _menu = new ContextMenuStrip();
            _menu.Items.Add(_openItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_snoozeItem);
            _menu.Items.Add(_abortItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_exitItem);

            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.DoubleClick += (sender, args) => OpenRequested?.Invoke();
            _notifyIcon.BalloonTipClicked += (sender, args) => OpenRequested?.Invoke();
        }

        /// <summary>显示托盘图标（单实例检查通过后调用）。</summary>
        public void Show()
        {
            _notifyIcon.Visible = true;
        }

        private string? _lastIconText;
        private Icon? _icon;

        /// <summary>更新托盘图标上的文字和悬停提示。</summary>
        public void Update(string iconText, string toolTipText, bool canSnooze)
        {
            // 图标文字通常每分钟才变一次，没必要每秒重绘 GDI 图标。
            if (iconText != _lastIconText)
            {
                var icon = CreateIcon(iconText);
                var old = _icon;
                _icon = icon;
                _notifyIcon.Icon = icon;
                old?.Dispose();
                _lastIconText = iconText;
            }

            // NotifyIcon.Text 上限 63 个字符，超了会抛异常。
            _notifyIcon.Text = toolTipText.Length <= 63 ? toolTipText : toolTipText.Substring(0, 63);

            _snoozeItem.Enabled = canSnooze;

            // 「取消关机」始终可用：系统里可能残留本地状态没记录的计划
            // （状态文件丢失、或别的程序设的关机），这条命令本身是幂等的。
        }

        public void ShowReminder(string title, string text)
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = text;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Warning;
            _notifyIcon.ShowBalloonTip(15000);
        }

        public void ShowInfo(string title, string text)
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = text;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(5000);
        }

        public void Dispose()
        {
            // 顺序很重要：NotifyIcon 在 Visible = false 和 Dispose() 内部都会访问 Icon.Handle，
            // 必须先把 NotifyIcon 收起并释放，最后才能释放自己绘制的那个 Icon。
            // 反过来写会抛 ObjectDisposedException（"无法访问已释放的对象"）。
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _icon?.Dispose();
        }

        /// <summary>
        /// 用 GDI+ 画一个圆角底 + 居中文字的图标。
        /// GetHicon 产生的句柄必须用 DestroyIcon 释放，这里克隆一份后立刻还回去。
        /// </summary>
        private static Icon CreateIcon(string text)
        {
            const int size = 32;

            using (var bitmap = new Bitmap(size, size))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                graphics.Clear(Color.Transparent);

                using (var brush = new SolidBrush(Color.FromArgb(0xFF, 0x2E, 0x7D, 0x4F)))
                using (var path = CreateRoundedRectangle(new Rectangle(0, 0, size - 1, size - 1), 7))
                {
                    graphics.FillPath(brush, path);
                }

                var fontSize = text.Length >= 3 ? 10F : text.Length == 2 ? 12F : 15F;
                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point))
                using (var format = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                })
                {
                    var rect = new RectangleF(0, 1, size, size);
                    graphics.DrawString(text, font, Brushes.White, rect, format);
                }

                var handle = bitmap.GetHicon();
                try
                {
                    using (var fromHandle = Icon.FromHandle(handle))
                    {
                        return (Icon)fromHandle.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(handle);
                }
            }
        }

        private static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = radius * 2;

            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();

            return path;
        }
    }
}
