using System.Runtime.InteropServices;
using EtaBar.Core;
using WinForms = System.Windows.Forms;

namespace EtaBar.App;

public sealed record MonitorDescriptor(
    string DeviceId,
    DipRect WorkAreaDip,
    DipRect BoundsDip,
    double Scale,
    int WorkLeftPx,
    int WorkTopPx,
    int WorkWidthPx,
    int WorkHeightPx,
    bool IsPrimary);

/// <summary>
/// PerMonitorV2-aware monitor enumeration and physical-pixel to DIP coordinate conversion.
/// </summary>
public static class MonitorHelper
{
    private const int MdtEffectiveDpi = 0;
    private const uint MonitorDefaultToNearest = 2;

    public static IReadOnlyList<MonitorDescriptor> GetConnectedMonitors()
    {
        var list = new List<MonitorDescriptor>();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdc, ref RECT lprcMonitor, IntPtr dwData) =>
        {
            if (TryDescribeMonitor(hMonitor, out var descriptor) && descriptor is not null)
            {
                list.Add(descriptor);
            }
            return true;
        }, IntPtr.Zero);

        if (list.Count == 0)
        {
            foreach (var screen in WinForms.Screen.AllScreens)
            {
                var work = screen.WorkingArea;
                var bounds = screen.Bounds;
                list.Add(new MonitorDescriptor(
                    DeviceId: screen.DeviceName,
                    WorkAreaDip: new DipRect(work.Left, work.Top, work.Width, work.Height),
                    BoundsDip: new DipRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
                    Scale: 1.0,
                    WorkLeftPx: work.Left,
                    WorkTopPx: work.Top,
                    WorkWidthPx: work.Width,
                    WorkHeightPx: work.Height,
                    IsPrimary: screen.Primary));
            }
        }

        return list;
    }

    public static MonitorDescriptor? GetMonitorAtPhysicalPoint(int xPx, int yPx)
    {
        var hMonitor = MonitorFromPoint(new POINT { X = xPx, Y = yPx }, MonitorDefaultToNearest);
        if (hMonitor != IntPtr.Zero && TryDescribeMonitor(hMonitor, out var descriptor) && descriptor is not null)
        {
            return descriptor;
        }
        return GetPrimaryOrFirstMonitor();
    }

    public static MonitorDescriptor? GetMonitorForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return GetPrimaryOrFirstMonitor();
        }
        var hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (hMonitor != IntPtr.Zero && TryDescribeMonitor(hMonitor, out var descriptor) && descriptor is not null)
        {
            return descriptor;
        }
        return GetPrimaryOrFirstMonitor();
    }

    public static MonitorDescriptor? GetPrimaryOrFirstMonitor()
    {
        var all = GetConnectedMonitors();
        return all.FirstOrDefault(m => m.IsPrimary) ?? all.FirstOrDefault();
    }

    private static bool TryDescribeMonitor(IntPtr hMonitor, out MonitorDescriptor? descriptor)
    {
        var info = new MONITORINFOEX
        {
            cbSize = Marshal.SizeOf<MONITORINFOEX>()
        };
        if (!GetMonitorInfo(hMonitor, ref info))
        {
            descriptor = null;
            return false;
        }

        double scale = 1.0;
        try
        {
            if (GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX >= 48)
            {
                scale = dpiX / 96.0;
            }
        }
        catch
        {
            scale = 1.0;
        }

        var work = info.rcWork;
        var bounds = info.rcMonitor;
        var workW = Math.Max(1, work.Right - work.Left);
        var workH = Math.Max(1, work.Bottom - work.Top);
        var boundsW = Math.Max(1, bounds.Right - bounds.Left);
        var boundsH = Math.Max(1, bounds.Bottom - bounds.Top);

        descriptor = new MonitorDescriptor(
            DeviceId: info.szDevice,
            WorkAreaDip: new DipRect(work.Left / scale, work.Top / scale, workW / scale, workH / scale),
            BoundsDip: new DipRect(bounds.Left / scale, bounds.Top / scale, boundsW / scale, boundsH / scale),
            Scale: scale,
            WorkLeftPx: work.Left,
            WorkTopPx: work.Top,
            WorkWidthPx: workW,
            WorkHeightPx: workH,
            IsPrimary: (info.dwFlags & 1) != 0);
        return true;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }
}
