using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization.Json;
using ShutdownPilot.Models;

namespace ShutdownPilot.Services
{
    /// <summary>
    /// 状态读写。所有调用都发生在 UI 线程，不做加锁。
    /// 写入时先落临时文件再替换，避免写一半崩溃留下损坏的 json。
    /// </summary>
    internal sealed class StateStore
    {
        private static readonly string DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShutdownPilot");

        private static readonly string FilePath = Path.Combine(DirectoryPath, "state.json");

        public AppState State { get; }

        public StateStore()
        {
            State = Load() ?? new AppState();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);

                var tempPath = FilePath + ".tmp";
                var serializer = new DataContractJsonSerializer(typeof(AppState));

                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(stream, State);
                }

                // 用 File.Replace 原子替换。原来的 Delete + Move 两步之间如果崩溃，
                // state.json 就没了 —— 而它正是「重启后还能显示剩余时间」的唯一依据。
                if (File.Exists(FilePath))
                {
                    try
                    {
                        File.Replace(tempPath, FilePath, null);
                    }
                    catch (IOException)
                    {
                        // FAT32 等不支持 Replace 的文件系统上退回两步替换
                        File.Delete(FilePath);
                        File.Move(tempPath, FilePath);
                    }
                }
                else
                {
                    File.Move(tempPath, FilePath);
                }
            }
            catch (Exception ex)
            {
                // 存盘失败不该让程序崩掉，但也绝不能完全静默：
                // 状态写不进去意味着重启后界面不再显示还在跑的倒计时，用户会不知道电脑将要关机。
                Debug.WriteLine("保存状态失败: " + ex.Message);
                TryLogError(ex);
            }
        }

        /// <summary>把存盘失败记到 error.log，记录本身再失败就算了。</summary>
        private static void TryLogError(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                var line = DateTime.Now.ToString("s") + "  " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine;
                File.AppendAllText(Path.Combine(DirectoryPath, "error.log"), line);
            }
            catch
            {
                // 记日志失败无处可去，忽略
            }
        }

        private static AppState? Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;

                var serializer = new DataContractJsonSerializer(typeof(AppState));
                using (var stream = File.OpenRead(FilePath))
                {
                    var state = serializer.ReadObject(stream) as AppState;

                    // DCJS 不校验枚举范围，手改/损坏的文件可能给出越界的星期值
                    if (state != null && ((int)state.WeeklyDay < 0 || (int)state.WeeklyDay > 6))
                        state.WeeklyDay = DayOfWeek.Friday;

                    return state;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("读取状态失败: " + ex.Message);
                return null;
            }
        }
    }
}
