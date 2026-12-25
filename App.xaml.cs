using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ShutdownPilot.Models;
using ShutdownPilot.Services;

namespace ShutdownPilot
{
    // UseWindowsForms 会隐式引入 System.Windows.Forms，这里必须写全名避免 Application 歧义。
    public partial class App : System.Windows.Application
    {
        private const string MutexName = @"Local\ShutdownPilot.SingleInstance.9D4B2C71";
        private const int SnoozeMinutes = 10;
        private const int MaxErrorDialogs = 3;

        private int _unhandledErrorCount;

        // 单实例互斥体，进程存活期间必须一直持有，所以要放在字段上。
        private Mutex? _mutex;

        // 字段按声明顺序初始化，_store 必须排在 _schedule 前面。
        private readonly StateStore _store = new StateStore();
        private readonly ScheduleService _schedule;
        private readonly TrayService _tray = new TrayService();

        public static App Instance => (App)System.Windows.Application.Current;

        /// <summary>正在退出。主窗口据此决定是隐藏到托盘还是真的关闭。</summary>
        public bool IsExiting { get; private set; }

        internal StateStore Store => _store;
        internal ScheduleService Schedule => _schedule;
        internal TrayService Tray => _tray;

        public App()
        {
            _schedule = new ScheduleService(_store);
            // 兜底：托盘程序挂在后台，任何线程上的异常都不该让进程带着系统错误框死掉。
            DispatcherUnhandledException += OnDispatcherUnhandledException;
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // 每秒一次的计时器若持续抛异常，会变成每秒弹一个模态框把界面锁死，所以设个上限。
            _unhandledErrorCount++;

            if (_unhandledErrorCount <= MaxErrorDialogs)
            {
                MessageBox.Show("发生未处理的错误：\n\n" + e.Exception.Message, "ShutdownPilot",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            e.Handled = true;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            // 单实例：第二个实例直接退出，避免两份程序同时操作同一个关机计划。
            _mutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                MessageBox.Show("ShutdownPilot 已经在运行，请在任务栏右侧的托盘图标里找它。",
                    "ShutdownPilot", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            base.OnStartup(e);

            // 关窗口不结束进程，托盘继续跑；只有托盘菜单的「退出」才真正结束。
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _schedule.ReminderDue += OnReminderDue;
            _schedule.Changed += OnScheduleChanged;

            _tray.OpenRequested += ShowMainWindow;
            _tray.SnoozeRequested += OnSnoozeRequested;
            _tray.AbortRequested += OnAbortRequested;
            _tray.ExitRequested += ExitApplication;
            _tray.Show();

            _schedule.Start();
        }

        private void OnScheduleChanged()
        {
            var state = _store.State;
            var canSnooze = state.Mode == ScheduleMode.Countdown || state.Mode == ScheduleMode.OnceAt;
            _tray.Update(_schedule.GetTrayIconText(), _schedule.GetTrayText(), canSnooze);
        }

        private void OnReminderDue(TimeSpan remaining)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
            var state = _store.State;

            string text;
            if (state.Mode == ScheduleMode.Daily)
                text = $"电脑将在 {minutes} 分钟后按每日计划关机（{state.DailyHour:00}:{state.DailyMinute:00}）。不想关机就右键托盘图标取消。";
            else if (state.Mode == ScheduleMode.Weekly)
                text = $"电脑将在 {minutes} 分钟后按每周计划关机（每周{WeekdayText.Chinese(state.WeeklyDay)} {state.DailyHour:00}:{state.DailyMinute:00}）。不想关机就右键托盘图标取消。";
            else
                text = $"电脑将在约 {minutes} 分钟后关机，未保存的内容请及时保存。";

            _tray.ShowReminder("ShutdownPilot 关机提醒", text);
        }

        private void OnSnoozeRequested()
        {
            var (ok, message) = _schedule.Snooze(SnoozeMinutes);
            ShowResult(ok, message);
        }

        private void OnAbortRequested()
        {
            var (ok, message) = _schedule.Abort();
            ShowResult(ok, message);
        }

        private void ShowResult(bool ok, string message)
        {
            if (ok)
                _tray.ShowInfo("ShutdownPilot", message);
            else
                MessageBox.Show(message, "ShutdownPilot", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ShowMainWindow()
        {
            var window = MainWindow ?? new ShutdownPilot.MainWindow();
            MainWindow = window;

            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private void ExitApplication()
        {
            // 退出前确认：还有计划在生效时提醒一声，
            // 避免把「每天自动关机」这类东西遗留在别人的电脑上。
            var active = DescribeActivePlan();
            if (active.Length > 0)
            {
                // 默认按钮设为【否】：直接回车会保留计划，避免顺手一回车就把每日关机取消了。
                var choice = MessageBox.Show(
                    active + "\n\n是否在退出前一并取消？\n选【否】会保留计划，电脑仍将按计划关机。",
                    "ShutdownPilot", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);

                if (choice == MessageBoxResult.Cancel) return;

                if (choice == MessageBoxResult.Yes)
                {
                    var (ok, message) = _schedule.Abort();
                    if (!ok)
                    {
                        MessageBox.Show(message + "\n\n请先处理掉这个问题再退出。",
                            "ShutdownPilot", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }

            IsExiting = true;
            _tray.Dispose();
            _schedule.Dispose();
            Shutdown();
        }

        /// <summary>还在生效中的计划的描述；没有则返回空字符串。</summary>
        private string DescribeActivePlan()
        {
            var state = _store.State;

            if (state.Mode == ScheduleMode.Daily)
            {
                return "Windows 计划任务程序里还留着每天自动关机的任务"
                       + $"（{state.DailyHour:00}:{state.DailyMinute:00}）。";
            }

            if (state.Mode == ScheduleMode.Weekly)
            {
                return "Windows 计划任务程序里还留着每周自动关机的任务"
                       + $"（每周{WeekdayText.Chinese(state.WeeklyDay)} {state.DailyHour:00}:{state.DailyMinute:00}）。";
            }

            if (DailyTaskService.Exists())
            {
                // 本地没有记录：任务是每日还是每周、具体时刻都不可信（可能只是默认值），不妄断
                return "Windows 计划任务程序里还留着 ShutdownPilot 的自动关机任务。";
            }

            if (state.Mode == ScheduleMode.Countdown || state.Mode == ScheduleMode.OnceAt)
            {
                return "系统里还有一个待执行的关机计划（" + _schedule.GetStatusText() + "）。";
            }

            return string.Empty;
        }
    }
}
