using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShutdownPilot.Models;
using ShutdownPilot.Services;

namespace ShutdownPilot
{
    public partial class MainWindow : Window
    {
        /// <summary>和 XAML 里 ComboRemind 的选项一一对应。</summary>
        private static readonly int[] RemindAheadOptions = { 0, 5, 10, 15, 30 };

        /// <summary>倒计时小时数上限（365 天），和 shutdown /t 的秒数上限对齐。</summary>
        private const int MaxCountdownHours = 8760;

        /// <summary>ComboQuick 里「自定义」项的下标。</summary>
        private const int QuickCustomIndex = 5;

        /// <summary>Windows 里是否真的存在每日关机计划任务（以查询系统为准，不看本地记录）。</summary>
        private bool _dailyTaskExists;

        /// <summary>正在由程序（而不是用户）填写倒计时输入框，此时不去动快捷项。</summary>
        private bool _syncingCountdownInput;

        /// <summary>上一次刷新界面时的计划方式，用来识别「计划被程序自己清空」这个变化。</summary>
        private ScheduleMode _shownMode;

        /// <summary>本次运行期间是否已经提示过「窗口已收到托盘」。</summary>
        private bool _trayHintShown;

        /// <summary>正在按状态文件恢复界面，此时控件变动不该触发「立即保存」。</summary>
        private bool _restoring;

        public MainWindow()
        {
            // XAML 解析时 Text="1" / Text="0" 也会触发 TextChanged，
            // 这段时间不能把它当成用户手动输入而把快捷项改成「自定义」。
            _syncingCountdownInput = true;
            InitializeComponent();
            _syncingCountdownInput = false;
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            App.Instance.Schedule.Changed += OnScheduleChanged;
            RestoreFromState();
            RefreshStatus();
            await RefreshDailyTaskStatusAsync();
        }

        private void OnScheduleChanged()
        {
            if (Dispatcher.CheckAccess())
            {
                RefreshStatus();
                return;
            }

            Dispatcher.BeginInvoke(new Action(RefreshStatus));
        }

        private void RefreshStatus()
        {
            var state = App.Instance.Store.State;
            var schedule = App.Instance.Schedule;

            // 计划被程序自己清空（到点但电脑没关、托盘里点了取消）时，表单同步清空选中，
            // 否则状态区说「未设置关机计划」而单选钮还停在旧模式。
            // 只在方式发生变化的这一次重置；之后用户再点选单选钮就是在设新计划，不能打断。
            if (state.Mode == ScheduleMode.None && _shownMode != ScheduleMode.None)
            {
                RadioCountdown.IsChecked = false;
                RadioOnceAt.IsChecked = false;
                RadioDaily.IsChecked = false;
                RadioWeekly.IsChecked = false;
                UpdateModePanels();
            }

            _shownMode = state.Mode;

            if (_dailyTaskExists && state.Mode != ScheduleMode.Daily && state.Mode != ScheduleMode.Weekly)
            {
                // Windows 里留着计划任务，本地却没有记录 —— 必须如实提示，
                // 否则界面显示"未设置关机计划"而电脑其实仍会按计划关机。
                // 查询接口分不出任务是每日还是每周，文案不妄断。
                StatusText.Text = "存在自动关机计划任务";
                StatusDetail.Text = "Windows 计划任务程序里仍有 ShutdownPilot 的关机任务（每日或每周），但本程序没有它的记录。"
                                    + "可到「每天固定时刻」或「每周固定时刻」中查看并删除。";
            }
            else
            {
                StatusText.Text = schedule.GetStatusText();
                StatusDetail.Text = schedule.GetStatusDetail();
            }

            // 取消关机始终可点：系统里可能残留本地状态没记录的计划，
            // 这条命令本身幂等（没有待执行关机时 shutdown /a 返回 1116，按成功处理）。
            ButtonCancel.IsEnabled = true;
        }

        /// <summary>查询 Windows 里计划任务的真实状态。schtasks 要起进程，放后台线程避免卡界面。</summary>
        private async Task RefreshDailyTaskStatusAsync()
        {
            DailyTaskStatusText.Text = "计划任务状态：正在检查…";
            ButtonDeleteDailyTask.IsEnabled = false;

            var exists = await Task.Run(() => DailyTaskService.Exists());
            _dailyTaskExists = exists;

            if (exists)
            {
                DailyTaskStatusText.Text = "计划任务状态：已存在";
                DailyTaskStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x36));
            }
            else
            {
                DailyTaskStatusText.Text = "计划任务状态：未创建";
                DailyTaskStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x9A, 0x90));
            }

            ButtonDeleteDailyTask.IsEnabled = exists;
            RefreshStatus();
        }

        private async void OnDeleteDailyTask(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "确定删除 Windows 计划任务吗？删除后将不再按每日/每周计划自动关机。",
                "ShutdownPilot", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            var (ok, message) = App.Instance.Schedule.DeleteDailyTask();
            MessageBox.Show(message, "ShutdownPilot", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            RefreshStatus();
            await RefreshDailyTaskStatusAsync();
        }

        private void RestoreFromState()
        {
            // 恢复过程中改动控件会触发「改动立即保存」的处理器，这里先挡掉
            _restoring = true;

            try
            {
                var state = App.Instance.Store.State;

                switch (state.Mode)
                {
                    // None：一个都不选。刚打开就要求用户明确选一种方式，不预选任何会排关机的选项。
                    case ScheduleMode.Countdown:
                        RadioCountdown.IsChecked = true;
                        // 把剩余时间填进输入框：状态区显示的是真实剩余时间，输入框却停在默认的 1 小时，
                        // 用户随手点【应用】就会把计划无声地重置。
                        if (state.DeadlineUtc.HasValue)
                        {
                            var remain = state.DeadlineUtc.Value - DateTime.UtcNow;
                            if (remain < TimeSpan.Zero) remain = TimeSpan.Zero;
                            SetCountdownInput((int)remain.TotalHours, remain.Minutes);
                            ComboQuick.SelectedIndex = QuickCustomIndex;
                        }
                        break;

                    case ScheduleMode.OnceAt:
                        RadioOnceAt.IsChecked = true;
                        if (state.DeadlineUtc.HasValue)
                            TextOnceAt.Text = state.DeadlineUtc.Value.ToLocalTime().ToString("HH:mm");
                        break;

                    case ScheduleMode.Daily:
                        RadioDaily.IsChecked = true;
                        TextDaily.Text = $"{state.DailyHour:00}:{state.DailyMinute:00}";
                        break;

                    case ScheduleMode.Weekly:
                        RadioWeekly.IsChecked = true;
                        TextWeekly.Text = $"{state.DailyHour:00}:{state.DailyMinute:00}";
                        ComboWeekday.SelectedIndex = WeekdayText.ToComboIndex(state.WeeklyDay);
                        break;
                }

                var index = Array.IndexOf(RemindAheadOptions, state.RemindAheadMinutes);
                ComboRemind.SelectedIndex = index >= 0 ? index : 1;

                _shownMode = state.Mode;
            }
            finally
            {
                _restoring = false;
            }
        }

        private void OnModeChanged(object sender, RoutedEventArgs e)
        {
            // 从每日切到每周时把共用的时刻带过去，免得用户重填（恢复状态时不做）
            if (!_restoring && TextWeekly != null && RadioWeekly.IsChecked == true
                && App.Instance.Store.State.Mode == ScheduleMode.Daily)
            {
                var state = App.Instance.Store.State;
                TextWeekly.Text = $"{state.DailyHour:00}:{state.DailyMinute:00}";
            }

            UpdateModePanels();
        }

        /// <summary>按当前选中的方式显示对应的面板；一个都没选中时全部收起。</summary>
        private void UpdateModePanels()
        {
            // XAML 解析过程中 Checked 会先于面板创建触发，这里必须判空。
            if (PanelCountdown == null || PanelWeekly == null || PanelTaskStatus == null) return;

            PanelCountdown.Visibility = RadioCountdown.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelOnceAt.Visibility = RadioOnceAt.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelDaily.Visibility = RadioDaily.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelWeekly.Visibility = RadioWeekly.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            // 每日/每周共用同一条计划任务，状态区在两种模式下都显示
            PanelTaskStatus.Visibility = RadioDaily.IsChecked == true || RadioWeekly.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnQuickChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TextHours == null) return;

            switch (ComboQuick.SelectedIndex)
            {
                case 0: SetCountdownInput(0, 30); break;
                case 1: SetCountdownInput(1, 0); break;
                case 2: SetCountdownInput(1, 30); break;
                case 3: SetCountdownInput(2, 0); break;
                case 4: SetCountdownInput(3, 0); break;
                default: break; // 「自定义」保留用户当前输入
            }
        }

        private void SetCountdownInput(int hours, int minutes)
        {
            // 这是程序在填，不是用户在改，填完后快捷项要保持原样。
            _syncingCountdownInput = true;
            TextHours.Text = hours.ToString();
            TextMinutes.Text = minutes.ToString();
            _syncingCountdownInput = false;
        }

        /// <summary>用户手动改了小时或分钟：快捷项不再对应输入值，切到「自定义」。</summary>
        private void OnCountdownInputChanged(object sender, TextChangedEventArgs e)
        {
            // XAML 解析过程中 ComboQuick 可能还没创建。
            if (_syncingCountdownInput || ComboQuick == null) return;

            ComboQuick.SelectedIndex = QuickCustomIndex;
        }

        private async void OnApply(object sender, RoutedEventArgs e)
        {
            var schedule = App.Instance.Schedule;

            // 先校验输入并准备好确认框的文字，用户确认后才真正去排关机任务。
            string confirmText;
            Func<(bool Ok, string Message)> apply;

            if (RadioCountdown.IsChecked == true)
            {
                if (!TryReadNumber(TextHours.Text, out var hours)
                    || !TryReadNumber(TextMinutes.Text, out var minutes))
                {
                    ShowError("倒计时的小时和分钟请填写非负整数。");
                    return;
                }

                if (hours > MaxCountdownHours || minutes > 59)
                {
                    ShowError($"小时最多 {MaxCountdownHours}，分钟最多 59。");
                    return;
                }

                var span = new TimeSpan(hours, minutes, 0);
                confirmText = hours > 0
                    ? $"将在 {hours} 小时 {minutes} 分钟后关机。"
                    : $"将在 {minutes} 分钟后关机。";
                apply = () => schedule.ApplyCountdown(span);
            }
            else if (RadioOnceAt.IsChecked == true)
            {
                if (!TryParseTime(TextOnceAt.Text, out var hour, out var minute))
                {
                    ShowError("时间格式应为 HH:mm，例如 23:30。");
                    return;
                }

                confirmText = $"将在 {hour:00}:{minute:00} 关机（该时刻今天已过则按明天算）。";
                apply = () => schedule.ApplyOnceAt(hour, minute);
            }
            else if (RadioDaily.IsChecked == true)
            {
                if (!TryParseTime(TextDaily.Text, out var hour, out var minute))
                {
                    ShowError("时间格式应为 HH:mm，例如 23:30。");
                    return;
                }

                confirmText = $"将创建 Windows 计划任务，每天 {hour:00}:{minute:00} 关机。";
                apply = () => schedule.ApplyDaily(hour, minute);
            }
            else if (RadioWeekly.IsChecked == true)
            {
                if (!TryParseTime(TextWeekly.Text, out var hour, out var minute))
                {
                    ShowError("时间格式应为 HH:mm，例如 23:30。");
                    return;
                }

                var day = WeekdayText.FromComboIndex(Math.Max(0, ComboWeekday.SelectedIndex));
                confirmText = $"将创建 Windows 计划任务，每周{WeekdayText.Chinese(day)} {hour:00}:{minute:00} 关机。";
                apply = () => schedule.ApplyWeekly(day, hour, minute);
            }
            else
            {
                ShowError("请先选择一种定时方式。");
                return;
            }

            // 确认框是防误触的最后一道闸：默认按钮为【否】，随手一回车不会排下关机任务。
            var confirm = MessageBox.Show(confirmText + "\n\n确定要安排关机吗？", "ShutdownPilot",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            var result = apply();
            if (!result.Ok)
            {
                ShowError(result.Message);
                return;
            }

            RefreshStatus();

            // 每日/每周模式刚改过计划任务，重新查一次真实状态
            if (RadioDaily.IsChecked == true || RadioWeekly.IsChecked == true)
                await RefreshDailyTaskStatusAsync();

            MessageBox.Show(result.Message, "ShutdownPilot", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>「关机前提醒」改动后立即保存，不需要点【应用】。</summary>
        private void OnRemindChanged(object sender, SelectionChangedEventArgs e)
        {
            // XAML 解析和恢复状态时控件也会变动，那两次不是用户操作
            if (!IsLoaded || _restoring) return;

            var index = ComboRemind.SelectedIndex;
            if (index < 0) return;

            var state = App.Instance.Store.State;
            state.RemindAheadMinutes = RemindAheadOptions[index];
            App.Instance.Store.Save();
        }

        private async void OnCancelShutdown(object sender, RoutedEventArgs e)
        {
            var (ok, message) = App.Instance.Schedule.Abort();

            MessageBox.Show(message, "ShutdownPilot", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            RefreshStatus();
            await RefreshDailyTaskStatusAsync();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // 点右上角叉只是收到托盘，真正退出走托盘菜单的「退出」。
            if (!App.Instance.IsExiting)
            {
                e.Cancel = true;
                Hide();

                // 第一次收到托盘时说一声，否则容易以为程序已经退出了。
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    App.Instance.Tray.ShowInfo("ShutdownPilot", "程序已收到托盘继续运行。右键托盘图标可打开主窗口或退出。");
                }
                return;
            }

            base.OnClosing(e);
        }

        private static bool TryReadNumber(string text, out int value)
        {
            return int.TryParse((text ?? string.Empty).Trim(), out value) && value >= 0;
        }

        private static bool TryParseTime(string text, out int hour, out int minute)
        {
            hour = 0;
            minute = 0;

            // 中文输入法下很容易敲出全角冒号，统一归一化成半角再拆分
            var normalized = (text ?? string.Empty).Replace('：', ':');
            var parts = normalized.Split(':');
            if (parts.Length != 2) return false;

            if (!int.TryParse(parts[0].Trim(), out hour)) return false;
            if (!int.TryParse(parts[1].Trim(), out minute)) return false;

            return hour >= 0 && hour <= 23 && minute >= 0 && minute <= 59;
        }

        private void ShowError(string message)
        {
            MessageBox.Show(message, "ShutdownPilot", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
