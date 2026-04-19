using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Clipcat.Services;

internal static class WindowChromeSizingHelper
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int MonitorDefaultToNearest = 2;

    internal static void AttachTaskbarAwareMaximize(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        };
    }

    private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            var source = HwndSource.FromHwnd(hwnd);
            var window = source?.RootVisual as Window;

            if (window is not null)
            {
                var transform = source?.CompositionTarget?.TransformToDevice;
                var dpiX = transform?.M11 ?? 1.0;
                var dpiY = transform?.M22 ?? 1.0;

                if (window.MinWidth > 0)
                {
                    mmi.ptMinTrackSize.x = Math.Max(mmi.ptMinTrackSize.x, (int)Math.Ceiling(window.MinWidth * dpiX));
                }

                if (window.MinHeight > 0)
                {
                    mmi.ptMinTrackSize.y = Math.Max(mmi.ptMinTrackSize.y, (int)Math.Ceiling(window.MinHeight * dpiY));
                }

                if (!double.IsInfinity(window.MaxWidth) && window.MaxWidth > 0)
                {
                    mmi.ptMaxTrackSize.x = Math.Min(mmi.ptMaxTrackSize.x == 0 ? int.MaxValue : mmi.ptMaxTrackSize.x, (int)Math.Ceiling(window.MaxWidth * dpiX));
                }

                if (!double.IsInfinity(window.MaxHeight) && window.MaxHeight > 0)
                {
                    mmi.ptMaxTrackSize.y = Math.Min(mmi.ptMaxTrackSize.y == 0 ? int.MaxValue : mmi.ptMaxTrackSize.y, (int)Math.Ceiling(window.MaxHeight * dpiY));
                }
            }

            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new MONITORINFO();
                if (GetMonitorInfo(monitor, monitorInfo))
                {
                    var workArea = monitorInfo.rcWork;
                    var monitorArea = monitorInfo.rcMonitor;

                    mmi.ptMaxPosition.x = Math.Abs(workArea.left - monitorArea.left);
                    mmi.ptMaxPosition.y = Math.Abs(workArea.top - monitorArea.top);
                    mmi.ptMaxSize.x = Math.Abs(workArea.right - workArea.left);
                    mmi.ptMaxSize.y = Math.Abs(workArea.bottom - workArea.top);

                    Marshal.StructureToPtr(mmi, lParam, fDeleteOld: true);
                    handled = true;
                }
            }
        }

        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MONITORINFO
    {
        public int cbSize = Marshal.SizeOf<MONITORINFO>();
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);
}