using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace soundapp
{
    /// <summary>
    /// Đăng ký phím Media phần cứng toàn cục của Windows (Play/Pause, Next, Prev, Stop)
    /// để người dùng điều khiển Sound Studio ngay cả khi cửa sổ đang ẩn dưới nền hoặc đang chơi game.
    /// </summary>
    public sealed class GlobalMediaKeyService : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_NOREPEAT = 0x4000;

        private const uint VK_MEDIA_NEXT_TRACK = 0xB0;
        private const uint VK_MEDIA_PREV_TRACK = 0xB1;
        private const uint VK_MEDIA_STOP = 0xB2;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3;

        private const int IdPlayPause = 0x5301;
        private const int IdNext = 0x5302;
        private const int IdPrev = 0x5303;
        private const int IdStop = 0x5304;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private HwndSource? _source;
        private IntPtr _hwnd;
        private bool _registeredPlayPause;
        private bool _registeredNext;
        private bool _registeredPrev;
        private bool _registeredStop;
        private bool _disposed;

        public event Action? PlayPausePressed;
        public event Action? NextPressed;
        public event Action? PreviousPressed;
        public event Action? StopPressed;

        public bool Attach(Window window)
        {
            if (_disposed) return false;
            try
            {
                var helper = new WindowInteropHelper(window);
                _hwnd = helper.Handle;
                if (_hwnd == IntPtr.Zero) return false;

                _source = HwndSource.FromHwnd(_hwnd);
                if (_source == null) return false;

                _source.AddHook(WndProc);
                _registeredPlayPause = RegisterHotKey(_hwnd, IdPlayPause, MOD_NOREPEAT, VK_MEDIA_PLAY_PAUSE);
                _registeredNext = RegisterHotKey(_hwnd, IdNext, MOD_NOREPEAT, VK_MEDIA_NEXT_TRACK);
                _registeredPrev = RegisterHotKey(_hwnd, IdPrev, MOD_NOREPEAT, VK_MEDIA_PREV_TRACK);
                _registeredStop = RegisterHotKey(_hwnd, IdStop, MOD_NOREPEAT, VK_MEDIA_STOP);

                return _registeredPlayPause || _registeredNext || _registeredPrev;
            }
            catch
            {
                return false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == IdPlayPause) { PlayPausePressed?.Invoke(); handled = true; }
                else if (id == IdNext) { NextPressed?.Invoke(); handled = true; }
                else if (id == IdPrev) { PreviousPressed?.Invoke(); handled = true; }
                else if (id == IdStop) { StopPressed?.Invoke(); handled = true; }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_hwnd != IntPtr.Zero)
                {
                    if (_registeredPlayPause) UnregisterHotKey(_hwnd, IdPlayPause);
                    if (_registeredNext) UnregisterHotKey(_hwnd, IdNext);
                    if (_registeredPrev) UnregisterHotKey(_hwnd, IdPrev);
                    if (_registeredStop) UnregisterHotKey(_hwnd, IdStop);
                }
                _source?.RemoveHook(WndProc);
            }
            catch { }
        }
    }
}
