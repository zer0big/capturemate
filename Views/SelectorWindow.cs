using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using CaptureMate.Services;

namespace CaptureMate.Views;

public enum SelectorMode { Region, Color }

/// <summary>
/// Full-desktop overlay showing a frozen screenshot. Drag to select a region, click to pick the
/// window under the cursor. Works in physical pixels so it behaves on mixed-DPI multi-monitor setups.
/// </summary>
public sealed class SelectorWindow : Window
{
    const int LoupeCells = 15;
    const int CellPx = 8;

    static readonly Brush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x19, 0xC3, 0xD6)));
    static readonly Brush DimBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)));

    readonly ScreenShot _shot;
    readonly SelectorMode _mode;
    readonly List<WinInfo> _wins;

    readonly Grid _root = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Canvas _canvas = new();
    readonly System.Windows.Shapes.Path _dim = new() { Fill = DimBrush, IsHitTestVisible = false };
    readonly Rectangle _border = new()
    {
        Stroke = AccentBrush,
        StrokeThickness = 2,
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false
    };
    readonly Border _label = new()
    {
        Background = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x22, 0x2A))),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(7, 3, 7, 3),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false
    };
    readonly TextBlock _labelText = new() { Foreground = Brushes.White, FontSize = 13, FontFamily = new FontFamily("Segoe UI, Malgun Gothic") };
    readonly Border _hint = new()
    {
        Background = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x22, 0x2A))),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(14, 8, 14, 8),
        IsHitTestVisible = false
    };
    readonly Border _loupe = new()
    {
        Background = Freeze(new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x22, 0x2A))),
        BorderBrush = AccentBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(4),
        IsHitTestVisible = false
    };
    readonly ImageBrush _loupeBrush = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    readonly TextBlock _loupeText = new()
    {
        Foreground = Brushes.White,
        FontSize = 12,
        FontFamily = new FontFamily("Consolas, Segoe UI"),
        Margin = new Thickness(2, 4, 2, 0)
    };

    Point? _down;
    bool _dragging;
    Int32Rect? _hover;
    Int32Rect? _result;

    SelectorWindow(ScreenShot shot, SelectorMode mode)
    {
        _shot = shot;
        _mode = mode;
        _wins = mode == SelectorMode.Region ? WindowEnumerator.GetWindows(skipOwnProcess: false) : new List<WinInfo>();

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        _canvas.Width = shot.Width;
        _canvas.Height = shot.Height;
        _canvas.ClipToBounds = true;
        _canvas.Background = Brushes.Transparent;

        var bg = new Image
        {
            Source = shot.Image,
            Width = shot.Width,
            Height = shot.Height,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(bg, BitmapScalingMode.NearestNeighbor);
        _canvas.Children.Add(bg);
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_border);

        _label.Child = _labelText;
        _canvas.Children.Add(_label);

        BuildHint();
        _canvas.Children.Add(_hint);

        BuildLoupe();
        _canvas.Children.Add(_loupe);

        _loupeBrush.ImageSource = shot.Image;

        _root.Children.Add(_canvas);
        Content = _root;
        UpdateDim(null);
    }

    public static Int32Rect? Pick(ScreenShot shot, SelectorMode mode)
    {
        var w = new SelectorWindow(shot, mode);
        w.ShowDialog();
        return w._result;
    }

    static T Freeze<T>(T f) where T : System.Windows.Freezable
    {
        f.Freeze();
        return f;
    }

    void BuildHint()
    {
        string text = _mode == SelectorMode.Region
            ? "드래그: 영역 선택   ·   클릭: 창 선택   ·   방향키: 1px 이동   ·   Esc / 우클릭: 취소"
            : "클릭: 색상 복사   ·   방향키: 1px 이동   ·   Esc / 우클릭: 취소";
        _hint.Child = new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = 14,
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic")
        };
        _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double primaryW = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN);
        Canvas.SetLeft(_hint, -_shot.X + (primaryW - _hint.DesiredSize.Width) / 2);
        Canvas.SetTop(_hint, -_shot.Y + 28);
    }

    void BuildLoupe()
    {
        double size = LoupeCells * CellPx;
        var view = new Rectangle { Width = size, Height = size, Fill = _loupeBrush };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.NearestNeighbor);

        int c = LoupeCells / 2;
        var marker = new Rectangle
        {
            Width = CellPx + 2,
            Height = CellPx + 2,
            Stroke = Brushes.White,
            StrokeThickness = 1,
            Fill = Brushes.Transparent
        };
        var markerInner = new Rectangle { Width = CellPx, Height = CellPx, Stroke = Brushes.Black, StrokeThickness = 1 };
        Canvas.SetLeft(marker, c * CellPx - 1);
        Canvas.SetTop(marker, c * CellPx - 1);
        Canvas.SetLeft(markerInner, c * CellPx);
        Canvas.SetTop(markerInner, c * CellPx);

        var viewHost = new Canvas { Width = size, Height = size, Background = Brushes.Black };
        viewHost.Children.Add(view);
        viewHost.Children.Add(marker);
        viewHost.Children.Add(markerInner);

        var panel = new StackPanel();
        panel.Children.Add(viewHost);
        panel.Children.Add(_loupeText);
        _loupe.Child = panel;
        _loupe.Visibility = Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyDpiAndBounds();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyDpiAndBounds();
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        ApplyDpiAndBounds();
        Activate();
        Focus();
    }

    /// <summary>Make one WPF layout unit equal one physical pixel and cover the whole virtual desktop.</summary>
    void ApplyDpiAndBounds()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _root.LayoutTransform = new ScaleTransform(1.0 / dpi.DpiScaleX, 1.0 / dpi.DpiScaleY);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, _shot.X, _shot.Y, _shot.Width, _shot.Height,
                NativeMethods.SWP_NOACTIVATE);
        }
    }

    // ---------- input ----------

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(_canvas);

        if (_down is { } d && !_dragging && _mode == SelectorMode.Region &&
            (Math.Abs(p.X - d.X) > 3 || Math.Abs(p.Y - d.Y) > 3))
        {
            _dragging = true;
            _hint.Visibility = Visibility.Collapsed;
        }

        if (_mode == SelectorMode.Region && !_dragging)
            _hover = FindWindowAt(p);

        Refresh(p);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _down = e.GetPosition(_canvas);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        var p = e.GetPosition(_canvas);

        if (_mode == SelectorMode.Color)
        {
            var (x, y) = ClampPoint(p);
            Finish(new Int32Rect(x, y, 1, 1));
            return;
        }

        if (_dragging && _down is { } d)
        {
            var r = Normalize(d, p);
            if (r.Width >= 1 && r.Height >= 1)
            {
                Finish(r);
                return;
            }
        }
        else if (_hover is { } hv)
        {
            Finish(hv);
            return;
        }

        _down = null;
        _dragging = false;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        int dx = 0, dy = 0;
        switch (e.Key)
        {
            case Key.Escape: Close(); return;
            case Key.Left: dx = -step; break;
            case Key.Right: dx = step; break;
            case Key.Up: dy = -step; break;
            case Key.Down: dy = step; break;
            default: return;
        }
        NativeMethods.GetCursorPos(out var pt);
        NativeMethods.SetCursorPos(pt.X + dx, pt.Y + dy);
        e.Handled = true;
    }

    void Finish(Int32Rect r)
    {
        _result = r;
        Close();
    }

    // ---------- geometry helpers ----------

    (int x, int y) ClampPoint(Point p) =>
        (Math.Clamp((int)Math.Floor(p.X), 0, _shot.Width - 1), Math.Clamp((int)Math.Floor(p.Y), 0, _shot.Height - 1));

    Int32Rect Normalize(Point a, Point b)
    {
        var (ax, ay) = ClampPoint(a);
        var (bx, by) = ClampPoint(b);
        int x = Math.Min(ax, bx), y = Math.Min(ay, by);
        return new Int32Rect(x, y, Math.Abs(ax - bx), Math.Abs(ay - by));
    }

    Int32Rect? FindWindowAt(Point p)
    {
        var (x, y) = ClampPoint(p);
        int sx = x + _shot.X, sy = y + _shot.Y;
        foreach (var w in _wins)
        {
            if (!w.Contains(sx, sy)) continue;
            int x0 = Math.Max(w.Rect.X - _shot.X, 0);
            int y0 = Math.Max(w.Rect.Y - _shot.Y, 0);
            int x1 = Math.Min(w.Rect.X + w.Rect.Width - _shot.X, _shot.Width);
            int y1 = Math.Min(w.Rect.Y + w.Rect.Height - _shot.Y, _shot.Height);
            if (x1 - x0 < 2 || y1 - y0 < 2) continue;
            return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        }
        return null;
    }

    // ---------- rendering ----------

    void Refresh(Point p)
    {
        Rect? sel = null;
        if (_mode == SelectorMode.Region)
        {
            if (_dragging && _down is { } d)
            {
                var r = Normalize(d, p);
                sel = new Rect(r.X, r.Y, r.Width, r.Height);
            }
            else if (_hover is { } hv)
            {
                sel = new Rect(hv.X, hv.Y, hv.Width, hv.Height);
            }
        }

        UpdateDim(sel);
        UpdateSelectionVisuals(sel);
        UpdateLoupe(p, sel);
    }

    void UpdateDim(Rect? sel)
    {
        var full = new RectangleGeometry(new Rect(0, 0, _shot.Width, _shot.Height));
        _dim.Data = sel is { } r && r.Width > 0 && r.Height > 0
            ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r))
            : full;
    }

    void UpdateSelectionVisuals(Rect? sel)
    {
        if (sel is not { } r || r.Width <= 0 || r.Height <= 0)
        {
            _border.Visibility = Visibility.Collapsed;
            _label.Visibility = Visibility.Collapsed;
            return;
        }

        _border.Visibility = Visibility.Visible;
        Canvas.SetLeft(_border, r.X - 1);
        Canvas.SetTop(_border, r.Y - 1);
        _border.Width = r.Width + 2;
        _border.Height = r.Height + 2;

        _labelText.Text = $"{(int)r.Width} × {(int)r.Height}";
        _label.Visibility = Visibility.Visible;
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double ly = r.Y - _label.DesiredSize.Height - 6;
        double lx = r.X;
        if (ly < 0) { ly = r.Y + 6; lx = r.X + 6; }
        Canvas.SetLeft(_label, lx);
        Canvas.SetTop(_label, ly);
    }

    void UpdateLoupe(Point p, Rect? sel)
    {
        var (x, y) = ClampPoint(p);
        int half = LoupeCells / 2;
        _loupeBrush.Viewbox = new Rect(
            (x - half) / (double)_shot.Width, (y - half) / (double)_shot.Height,
            LoupeCells / (double)_shot.Width, LoupeCells / (double)_shot.Height);

        var px = new byte[4];
        _shot.Image.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        string hex = $"#{px[2]:X2}{px[1]:X2}{px[0]:X2}";
        _loupeText.Text = $"({x + _shot.X}, {y + _shot.Y})  {hex}";

        _loupe.Visibility = Visibility.Visible;
        _loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _loupe.DesiredSize.Width, h = _loupe.DesiredSize.Height;
        double lx = p.X + 24, ly = p.Y + 24;
        if (lx + w > _shot.Width) lx = p.X - 24 - w;
        if (ly + h > _shot.Height) ly = p.Y - 24 - h;
        Canvas.SetLeft(_loupe, lx);
        Canvas.SetTop(_loupe, ly);
    }
}
