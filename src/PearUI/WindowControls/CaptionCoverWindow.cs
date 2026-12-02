using System.Runtime.InteropServices;
using System.Windows.Media;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.WindowControls;

/// <summary>
/// Covers the Windows caption buttons of the active window when the app draws them itself
/// (Chrome, Edge, VS Code, File Explorer, Store apps…), painted in the title bar's own color so the
/// title bar looks clean. Clicks on the hidden buttons are blocked; use the macOS buttons instead.
/// </summary>
public sealed class CaptionCoverWindow : OverlayWindow
{
    /// <summary>Standard Windows 11 caption buttons: 3 × 46 DIP wide, ~32 DIP tall.</summary>
    private const double CoverW = 140, CoverH = 31;
    private const int CaptionButtonBounds = 5;
    private const long LayoutRtl = 0x00400000;

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Win32.POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

    // The border rounds the outer corner to match the target window.
    private readonly System.Windows.Controls.Border _fill = new();
    private Color _color;

    public CaptionCoverWindow()
    {
        Title = "PearUI Caption Cover";
        Width = CoverW;
        Height = CoverH;
        Background = Brushes.Transparent;
        WrapContent = false;
        Content = _fill;
    }

    internal static bool? ButtonsOnRight(IntPtr target, double scale, out Win32.RECT bounds)
    {
        bounds = default;
        bool mirrored = (Win32.GetWindowLongPtr(target, Win32.GWL_EXSTYLE).ToInt64() & LayoutRtl) != 0;
        if (Win32.DwmGetWindowAttribute(target, CaptionButtonBounds, out Win32.RECT buttons, Marshal.SizeOf<Win32.RECT>()) == 0
            && Win32.GetWindowRect(target, out var window)
            && buttons.Width > 0 && buttons.Width < window.Width && buttons.Height > 0 && buttons.Top >= 0
            && buttons.Left >= 0 && buttons.Right <= window.Width && buttons.Bottom <= 64 * scale)
        {
            int leftGap = buttons.Left, rightGap = window.Width - buttons.Right;
            if (Math.Min(leftGap, rightGap) > 24 * scale || leftGap == rightGap) return null;
            // DWM sometimes reports an unmirrored rectangle for a window with WS_EX_LAYOUTRTL.
            if (mirrored && rightGap < leftGap)
            {
                buttons.Right = window.Width - leftGap;
                buttons.Left = rightGap;
            }
            bounds = new Win32.RECT(window.Left + buttons.Left, window.Top + buttons.Top,
                window.Left + buttons.Right, window.Top + buttons.Bottom);
            return !mirrored && rightGap < leftGap;
        }

        // Custom LTR title bars such as Chromium's may provide no DWM bounds. Retain their right-hand layout.
        if (!mirrored) return true;
        // Windows-managed mirrored frames can report no bounds while their caption is hidden or being created.
        if (Win32.GetClass(target) is "ApplicationFrameWindow" or "CabinetWClass") return false;
        return null;
    }

    /// <summary>Positions over the target's caption buttons and repaints with the sampled title-bar color.</summary>
    public bool Cover(Win32.RECT frame, double scale, IntPtr target, bool right, Win32.RECT bounds, bool resetColor)
    {
        int w = (int)Math.Ceiling(CoverW * scale), h = (int)Math.Ceiling(CoverH * scale);
        int y = frame.Top + 1;
        if (bounds.Width > 0 && (!right || Win32.GetClass(target) is "ApplicationFrameWindow" or "CabinetWClass"))
        {
            w = Math.Max(w, right ? frame.Right - bounds.Left : bounds.Right - frame.Left);
            h = Math.Max(h, bounds.Bottom - y);
        }
        int x = right ? frame.Right - w : frame.Left;

        // Sample just inside the cover's inner edge, where the actual title bar is still visible.
        int inset = (int)(6 * scale);
        int sx = right ? x - inset : x + w + inset, sy = y + (int)(4 * scale);
        bool onTop = Win32.GetAncestor(WindowFromPoint(new Win32.POINT { X = sx, Y = sy }), 2 /*GA_ROOT*/) == target;
        if (onTop && Sample(sx, sy) is Color color) _color = color;
        else if (resetColor) _color = PearUI.Themes.ThemeManager.IsDark ? Color.FromRgb(32, 32, 32) : Color.FromRgb(243, 243, 243);
        _fill.Background = new SolidColorBrush(_color);
        double radius = Win32.IsZoomed(target) ? 0 : 8;
        _fill.CornerRadius = new System.Windows.CornerRadius(right ? 0 : radius, right ? radius : 0, 0, 0);
        if (!IsVisible) Show();
        PlacePx(x, y, w, h);
        return onTop;
    }

    private static Color? Sample(int x, int y)
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try
        {
            uint p = GetPixel(dc, x, y);
            if (p == 0xFFFFFFFF) return null; // CLR_INVALID
            return Color.FromRgb((byte)(p & 0xFF), (byte)((p >> 8) & 0xFF), (byte)((p >> 16) & 0xFF));
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }
}
