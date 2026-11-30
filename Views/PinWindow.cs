using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CaptureMate.Services;
using Microsoft.Win32;

namespace CaptureMate.Views;

/// <summary>Borderless always-on-top picture: drag to move, wheel to zoom, Ctrl+wheel for opacity.</summary>
public sealed class PinWindow : Window
{
    readonly BitmapSource _img;
    readonly Image _view;
    readonly Int32Rect? _screenRect;
    double _zoom = 1;

    public PinWindow(BitmapSource img, Int32Rect? screenRect = null)
    {
        _img = img;
        _screenRect = screenRect;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        Title = "CaptureMate 고정 이미지";

        _view = new Image { Source = img, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_view, BitmapScalingMode.HighQuality);

        Content = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Accent"),
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            Child = _view,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35
            },
            Margin = new Thickness(8)
        };

        ContextMenu = BuildMenu();
        UpdateSize();
    }

    ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => action();
            return mi;
        }

        menu.Items.Add(Item("복사", () => ImageUtil.CopyToClipboard(_img)));
        menu.Items.Add(Item("편집기에서 열기", () =>
        {
            var ed = new EditorWindow(_img);
            ed.Show();
        }));
        menu.Items.Add(Item("다른 이름으로 저장...", Save));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("원본 크기 (100%)", () => { _zoom = 1; UpdateSize(); }));
        menu.Items.Add(Item("투명도 100%", () => Opacity = 1));
        menu.Items.Add(Item("투명도 60%", () => Opacity = 0.6));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("닫기", Close));
        return menu;
    }

    void Save()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "PNG|*.png|JPEG|*.jpg|BMP|*.bmp",
            FileName = "CaptureMate_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"),
            InitialDirectory = App.Settings.SaveFolder
        };
        if (dlg.ShowDialog(this) == true) ImageUtil.Save(_img, dlg.FileName);
    }

    void UpdateSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _view.Width = _img.PixelWidth * _zoom / dpi.DpiScaleX;
        _view.Height = _img.PixelHeight * _zoom / dpi.DpiScaleY;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (_screenRect is { } r)
        {
            // Appear exactly where the capture was taken (compensate for margin + border = 9 DIPs).
            var dpi = VisualTreeHelper.GetDpi(this);
            int offset = (int)Math.Round(9 * dpi.DpiScaleX);
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, r.X - offset, r.Y - offset, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateSize();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2) Close();
        else DragMove();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Opacity = Math.Clamp(Opacity + (e.Delta > 0 ? 0.05 : -0.05), 0.2, 1.0);
        }
        else
        {
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1), 0.1, 8);
            UpdateSize();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) ImageUtil.CopyToClipboard(_img);
    }
}
