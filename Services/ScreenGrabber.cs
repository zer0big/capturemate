using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using GdiImaging = System.Drawing.Imaging;

namespace CaptureMate.Services;

/// <summary>A frozen snapshot of the whole virtual desktop. X/Y is the virtual screen origin (physical px).</summary>
public sealed class ScreenShot
{
    public ScreenShot(BitmapSource image, int x, int y)
    {
        Image = image; X = x; Y = y;
    }

    public BitmapSource Image { get; }
    public int X { get; }
    public int Y { get; }
    public int Width => Image.PixelWidth;
    public int Height => Image.PixelHeight;
}

public sealed record WinInfo(IntPtr Hwnd, Int32Rect Rect, string Class, string Title)
{
    public bool Contains(int x, int y) =>
        x >= Rect.X && y >= Rect.Y && x < Rect.X + Rect.Width && y < Rect.Y + Rect.Height;
}

public static class ScreenGrabber
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

    const int SRCCOPY = 0x00CC0020;
    const int CAPTUREBLT = 0x40000000;

    // System.Drawing rejects SourceCopy|CaptureBlt, so call BitBlt directly.
    static void CopyScreen(Drawing.Graphics g, int x, int y, int w, int h)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr dest = g.GetHdc();
        try
        {
            if (!BitBlt(dest, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT) &&
                !BitBlt(dest, 0, 0, w, h, screen, x, y, SRCCOPY))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            g.ReleaseHdc(dest);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public static ScreenShot CaptureVirtualScreen(bool includeCursor)
    {
        int x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        using var bmp = new Drawing.Bitmap(w, h, GdiImaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            CopyScreen(g, x, y, w, h);
            if (includeCursor) DrawCursor(g, x, y);
        }
        return new ScreenShot(ImageUtil.FromBitmap(bmp), x, y);
    }

    /// <summary>Raw BGRA pixels of a screen region (used by scroll capture).</summary>
    public static byte[] GrabPixels(Int32Rect r)
    {
        using var bmp = new Drawing.Bitmap(r.Width, r.Height, GdiImaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            CopyScreen(g, r.X, r.Y, r.Width, r.Height);
        }
        var data = bmp.LockBits(new Drawing.Rectangle(0, 0, r.Width, r.Height),
            GdiImaging.ImageLockMode.ReadOnly, GdiImaging.PixelFormat.Format32bppRgb);
        try
        {
            var buf = new byte[r.Width * 4 * r.Height];
            if (data.Stride == r.Width * 4)
            {
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            }
            else
            {
                for (int row = 0; row < r.Height; row++)
                    Marshal.Copy(data.Scan0 + row * data.Stride, buf, row * r.Width * 4, r.Width * 4);
            }
            return buf;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    static void DrawCursor(Drawing.Graphics g, int originX, int originY)
    {
        var ci = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
        if (!NativeMethods.GetCursorInfo(ref ci) || (ci.flags & 1) == 0) return;

        int hx = 0, hy = 0;
        if (NativeMethods.GetIconInfo(ci.hCursor, out var ii))
        {
            hx = ii.xHotspot; hy = ii.yHotspot;
            if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
        }

        IntPtr hdc = g.GetHdc();
        try
        {
            NativeMethods.DrawIconEx(hdc, ci.ptScreenPos.X - originX - hx, ci.ptScreenPos.Y - originY - hy,
                ci.hCursor, 0, 0, 0, IntPtr.Zero, 3);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
    }

    /// <summary>Bounds (physical px) of the monitor containing the mouse cursor.</summary>
    public static Int32Rect MonitorUnderCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        var b = System.Windows.Forms.Screen.FromPoint(new Drawing.Point(pt.X, pt.Y)).Bounds;
        return new Int32Rect(b.X, b.Y, b.Width, b.Height);
    }
}

public static class WindowEnumerator
{
    static readonly HashSet<string> AlwaysShown = new() { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman" };

    /// <summary>Visible top-level windows in z-order (topmost first).</summary>
    public static List<WinInfo> GetWindows(bool skipOwnProcess)
    {
        var result = new List<WinInfo>();
        uint myPid = (uint)Environment.ProcessId;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;

            if (NativeMethods.DwmGetWindowAttributeInt(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
                && cloaked != 0) return true;

            if ((NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TRANSPARENT) != 0)
                return true;

            if (skipOwnProcess)
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == myPid) return true;
            }

            var cls = new StringBuilder(128);
            NativeMethods.GetClassName(hwnd, cls, cls.Capacity);
            var title = new StringBuilder(256);
            NativeMethods.GetWindowText(hwnd, title, title.Capacity);
            string c = cls.ToString(), t = title.ToString();
            if (t.Length == 0 && !AlwaysShown.Contains(c)) return true;

            NativeMethods.RECT rc;
            if (NativeMethods.DwmGetWindowAttributeRect(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out rc,
                    Marshal.SizeOf<NativeMethods.RECT>()) != 0)
            {
                if (!NativeMethods.GetWindowRect(hwnd, out rc)) return true;
            }

            int w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
            if (w < 8 || h < 8) return true;

            result.Add(new WinInfo(hwnd, new Int32Rect(rc.Left, rc.Top, w, h), c, t));
            return true;
        }, IntPtr.Zero);

        return result;
    }

    public static bool IsShellWindow(WinInfo w) =>
        w.Class is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW";

    /// <summary>The window that should be captured in "active window" mode.</summary>
    public static WinInfo? FindActiveWindow()
    {
        var wins = GetWindows(skipOwnProcess: true);
        IntPtr fg = NativeMethods.GetForegroundWindow();
        var match = wins.Find(w => w.Hwnd == fg && !IsShellWindow(w));
        return match ?? wins.Find(w => !IsShellWindow(w));
    }
}
