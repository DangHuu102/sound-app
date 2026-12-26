using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace soundapp
{
    public partial class App : System.Windows.Application
    {
        private const string SingleInstanceMutexName = "Local\\SoundStudio_SingleInstance_Mutex_v3";
        private const string WakeupEventName = "Local\\SoundStudio_Wakeup_Event_v3";

        private Mutex? _instanceMutex;
        private EventWaitHandle? _wakeupEvent;
        private CancellationTokenSource? _wakeupCts;

        public static User? CurrentUser { get; set; }
        public static string[] StartupAudioFiles { get; private set; } = Array.Empty<string>();
        public static bool BypassSingleInstanceForTests { get; set; } = false;

        public static string[] ConsumeStartupAudioFiles()
        {
            var files = StartupAudioFiles;
            StartupAudioFiles = Array.Empty<string>();
            return files;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            // Bắt ngoại lệ toàn cục trên UI thread để ngăn ứng dụng tự tắt đột ngột do lỗi COM/Audio/I/O nhất thời
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            if (e.Args != null && e.Args.Length > 0)
                StartupAudioFiles = e.Args;

            if (!BypassSingleInstanceForTests)
            {
                bool createdNew;
                try
                {
                    _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);
                }
                catch
                {
                    createdNew = true;
                }

                if (!createdNew)
                {
                    // Đánh thức cửa sổ Sound Studio đang chạy thay vì mở thêm bản sao thứ 2
                    try
                    {
                        using var existingEvt = EventWaitHandle.OpenExisting(WakeupEventName);
                        existingEvt.Set();
                    }
                    catch { }

                    Shutdown(0);
                    return;
                }

                StartWakeupListener();
            }

            base.OnStartup(e);
            try
            {
                DatabaseManager.InitializeDatabase();
                CurrentUser = DatabaseManager.LoadRememberedUser();
            }
            catch { }
        }

        private void StartWakeupListener()
        {
            try
            {
                _wakeupEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeupEventName);
                _wakeupCts = new CancellationTokenSource();
                var token = _wakeupCts.Token;

                _ = Task.Run(() =>
                {
                    var handles = new WaitHandle[] { _wakeupEvent, token.WaitHandle };
                    while (!token.IsCancellationRequested)
                    {
                        int idx = WaitHandle.WaitAny(handles);
                        if (idx != 0 || token.IsCancellationRequested) break;

                        try
                        {
                            if (!Dispatcher.HasShutdownStarted)
                            {
                                _ = Dispatcher.InvokeAsync(() =>
                                {
                                    if (MainWindow is MainWindow mw)
                                        mw.BringToForegroundFromExternalSignal();
                                });
                            }
                        }
                        catch { }
                    }
                }, token);
            }
            catch { }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "soundstudio_error.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n---\n");
            }
            catch { }

            // Chặn văng app cho các lỗi không nghiêm trọng ở lớp UI/COM
            if (e.Exception is not OutOfMemoryException and not StackOverflowException)
            {
                e.Handled = true;
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _wakeupCts?.Cancel(); } catch { }
            try { _wakeupEvent?.Dispose(); } catch { }
            try
            {
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
            catch { }
            base.OnExit(e);
        }
    }
}
