using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SplitSteam;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    delegate bool ScreenCallback(IntPtr monitor, IntPtr dc, ref Bounds bounds, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, ScreenCallback callback, IntPtr data);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    void MonitorOptions(ContextMenu menu)
    {
        var displays = menu.Item("모니터로 이동");
        var handle = new WindowInteropHelper(this).Handle;
        int i = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Visit, IntPtr.Zero);
        bool Visit(IntPtr monitor, IntPtr dc, ref Bounds bounds, IntPtr data)
        {
            var target = bounds;
            int width = target.Right - target.Left, height = target.Bottom - target.Top;
            displays.Item($"{++i} · {width} × {height}", () =>
            {
                var state = WindowState;
                WindowState = WindowState.Normal;
                // Keep the current z-order and move in physical pixels.
                SetWindowPos(handle, IntPtr.Zero, target.Left + width / 16, target.Top + height / 16,
                    width * 7 / 8, height * 7 / 8, 0x0004);
                WindowState = state;
            }, MonitorFromWindow(handle, 2) == monitor);
            return true;
        }
    }
}
