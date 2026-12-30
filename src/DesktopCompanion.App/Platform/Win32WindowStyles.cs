using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DesktopCompanion.App.Platform;

/// <summary>
/// Minimal Win32 extended window style and monitor work-area helper for the desktop companion overlay window.
/// Supports click-through (WS_EX_TRANSPARENT), hiding from Alt+Tab (WS_EX_TOOLWINDOW), and taskbar-aware snapping.
/// </summary>
internal static class Win32WindowStyles
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;

    public static void SetClickThrough(nint hwnd, bool enabled)
    {
        if (hwnd == 0)
        {
            return;
        }

        UpdateExtendedStyle(hwnd, WsExTransparent, enabled);
    }

    public static void SetToolWindow(nint hwnd, bool enabled)
    {
        if (hwnd == 0)
        {
            return;
        }

        UpdateExtendedStyle(hwnd, WsExToolWindow, enabled);
    }

    private static void UpdateExtendedStyle(nint hwnd, long flag, bool enabled)
    {
        var currentStyle = GetWindowLongPtrCompatible(hwnd, GwlExStyle);
        var updatedStyle = enabled ? (currentStyle | flag) : (currentStyle & ~flag);

        if (updatedStyle != currentStyle)
        {
            SetWindowLongPtrCompatible(hwnd, GwlExStyle, updatedStyle);
        }
    }

    private static long GetWindowLongPtrCompatible(nint hwnd, int index) =>
        Environment.Is64BitProcess
            ? GetWindowLongPtr64(hwnd, index)
            : GetWindowLong32(hwnd, index);

    private static void SetWindowLongPtrCompatible(nint hwnd, int index, long newValue)
    {
        if (Environment.Is64BitProcess)
        {
            SetWindowLongPtr64(hwnd, index, newValue);
        }
        else
        {
            SetWindowLong32(hwnd, index, (int)newValue);
        }
    }

    public static bool TryGetCursorScreenPosition(out int x, out int y)
    {
        if (GetCursorPos(out var point))
        {
            x = point.X;
            y = point.Y;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    public static Rect GetMonitorWorkAreaDip(
        Window window,
        double leftDip,
        double topDip,
        double widthDip,
        double heightDip)
    {
        try
        {
            if (PresentationSource.FromVisual(window) is not null)
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                var scaleX = dpi.DpiScaleX > 0.01 ? dpi.DpiScaleX : 1.0;
                var scaleY = dpi.DpiScaleY > 0.01 ? dpi.DpiScaleY : 1.0;

                var centerPixelX = (int)Math.Round((leftDip + (widthDip * 0.5)) * scaleX);
                var centerPixelY = (int)Math.Round((topDip + (heightDip * 0.5)) * scaleY);
                var screen = Forms.Screen.FromPoint(new Drawing.Point(centerPixelX, centerPixelY));
                var wa = screen.WorkingArea;

                return new Rect(
                    wa.Left / scaleX,
                    wa.Top / scaleY,
                    wa.Width / scaleX,
                    wa.Height / scaleY);
            }
        }
        catch
        {
            // Fall back to primary monitor work area if screen lookup fails.
        }

        return SystemParameters.WorkArea;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern long GetWindowLongPtr64(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern long SetWindowLongPtr64(nint hWnd, int nIndex, long dwNewLong);
}
