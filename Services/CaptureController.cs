using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using CaptureMate.Views;

namespace CaptureMate.Services;

public static class CaptureController
{
    public static readonly (CaptureMode Mode, string Title, string Desc)[] Modes =
    {
        (CaptureMode.Region, "영역 캡처", "드래그하거나 창을 클릭"),
        (CaptureMode.FullScreen, "전체 화면", "마우스가 있는 모니터"),
        (CaptureMode.ActiveWindow, "활성 창", "지금 사용 중인 창"),
        (CaptureMode.Scroll, "스크롤 캡처", "긴 페이지를 한 장으로"),
        (CaptureMode.Pin, "화면 고정", "영역을 항상 위에 띄우기"),
        (CaptureMode.ColorPicker, "색상 추출", "스포이트 · HEX 복사"),
        (CaptureMode.Ocr, "텍스트 추출", "영역의 글자를 복사 (OCR)"),
    };

    static bool _busy;

    public static async void Start(CaptureMode mode)
    {
        if (_busy) return;
        _busy = true;
        var hidden = new List<Window>();
        try
        {
            await RunAsync(mode, hidden);
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            App.Instance.Notify("CaptureMate", "캡처 중 오류가 발생했습니다: " + ex.Message);
        }
        finally
        {
            Restore(hidden);
            _busy = false;
        }
    }

    static async Task RunAsync(CaptureMode mode, List<Window> hidden)
    {
        var s = App.Settings;
        hidden.AddRange(HideWindows());
        await Task.Delay(s.DelaySeconds * 1000 + 220);

        switch (mode)
        {
            case CaptureMode.FullScreen:
            {
                var shot = ScreenGrabber.CaptureVirtualScreen(s.IncludeCursor);
                var mon = ScreenGrabber.MonitorUnderCursor();
                var r = ClipToShot(shot, mon);
                if (r == null) return;
                var img = ImageUtil.Crop(shot.Image, r.Value);
                Restore(hidden);
                Deliver(img);
                break;
            }
            case CaptureMode.ActiveWindow:
            {
                var shot = ScreenGrabber.CaptureVirtualScreen(s.IncludeCursor);
                var win = WindowEnumerator.FindActiveWindow();
                if (win == null)
                {
                    App.Instance.Notify("CaptureMate", "캡처할 활성 창을 찾지 못했습니다.");
                    return;
                }
                var r = ClipToShot(shot, win.Rect);
                if (r == null) return;
                var img = ImageUtil.Crop(shot.Image, r.Value);
                Restore(hidden);
                Deliver(img);
                break;
            }
            case CaptureMode.ColorPicker:
            {
                var shot = ScreenGrabber.CaptureVirtualScreen(false);
                var r = SelectorWindow.Pick(shot, SelectorMode.Color);
                if (r == null) return;
                var px = new byte[4];
                shot.Image.CopyPixels(new Int32Rect(r.Value.X, r.Value.Y, 1, 1), px, 4, 0);
                string hex = $"#{px[2]:X2}{px[1]:X2}{px[0]:X2}";
                ImageUtil.CopyText(hex);
                App.Instance.Notify("색상 복사됨", $"{hex}  (RGB {px[2]}, {px[1]}, {px[0]})");
                break;
            }
            case CaptureMode.Scroll:
            {
                var shot = ScreenGrabber.CaptureVirtualScreen(false);
                var r = SelectorWindow.Pick(shot, SelectorMode.Region);
                if (r == null) return;
                var screenRect = new Int32Rect(r.Value.X + shot.X, r.Value.Y + shot.Y, r.Value.Width, r.Value.Height);
                await Task.Delay(300);

                using var cts = new CancellationTokenSource();
                int escId = App.Instance.Hotkeys.Register(0, NativeMethods.VK_ESCAPE, () => cts.Cancel());
                BitmapSource? img;
                try
                {
                    img = await ScrollCapture.CaptureAsync(screenRect, cts.Token);
                }
                finally
                {
                    App.Instance.Hotkeys.Unregister(escId);
                }
                if (img == null)
                {
                    App.Instance.Notify("스크롤 캡처", "영역이 너무 작아 캡처할 수 없습니다.");
                    return;
                }
                Restore(hidden);
                Deliver(img);
                break;
            }
            default: // Region, Pin, Ocr
            {
                var shot = ScreenGrabber.CaptureVirtualScreen(s.IncludeCursor);
                var r = SelectorWindow.Pick(shot, SelectorMode.Region);
                if (r == null) return;
                var img = ImageUtil.Crop(shot.Image, r.Value);
                Restore(hidden);

                if (mode == CaptureMode.Pin)
                {
                    var at = new Int32Rect(r.Value.X + shot.X, r.Value.Y + shot.Y, r.Value.Width, r.Value.Height);
                    new PinWindow(img, at).Show();
                }
                else if (mode == CaptureMode.Ocr)
                {
                    await RunOcrAsync(img);
                }
                else
                {
                    Deliver(img);
                }
                break;
            }
        }
    }

    static async Task RunOcrAsync(BitmapSource img)
    {
        try
        {
            string text = await OcrService.RecognizeAsync(img);
            if (string.IsNullOrWhiteSpace(text))
            {
                App.Instance.Notify("텍스트 추출", "인식된 글자가 없습니다.");
                return;
            }
            ImageUtil.CopyText(text);
            new OcrResultWindow(text).Show();
        }
        catch (Exception ex)
        {
            App.Instance.Notify("텍스트 추출 실패", ex.Message);
        }
    }

    public static void Deliver(BitmapSource img)
    {
        var s = App.Settings;
        string? path = null;

        if (s.CopyToClipboard) ImageUtil.CopyToClipboard(img);
        if (s.AutoSave)
        {
            path = ImageUtil.NextAutoPath();
            ImageUtil.Save(img, path);
        }

        if (s.OpenEditor || (!s.CopyToClipboard && !s.AutoSave))
        {
            var editor = new EditorWindow(img, path);
            editor.Show();
            editor.Activate();
        }
        else
        {
            var parts = new List<string>();
            if (s.CopyToClipboard) parts.Add("클립보드에 복사");
            if (path != null) parts.Add("파일로 저장");
            App.Instance.Notify("캡처 완료", string.Join(" · ", parts) + $" ({img.PixelWidth}×{img.PixelHeight})");
        }
    }

    /// <summary>Intersects a screen rect with the screenshot and converts to image coordinates.</summary>
    static Int32Rect? ClipToShot(ScreenShot shot, Int32Rect screenRect)
    {
        int x0 = Math.Max(screenRect.X, shot.X) - shot.X;
        int y0 = Math.Max(screenRect.Y, shot.Y) - shot.Y;
        int x1 = Math.Min(screenRect.X + screenRect.Width, shot.X + shot.Width) - shot.X;
        int y1 = Math.Min(screenRect.Y + screenRect.Height, shot.Y + shot.Height) - shot.Y;
        if (x1 - x0 < 1 || y1 - y0 < 1) return null;
        return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }

    static List<Window> HideWindows()
    {
        var list = new List<Window>();
        foreach (Window w in Application.Current.Windows)
        {
            if (w.IsVisible && w is not PinWindow && w is not SelectorWindow)
            {
                list.Add(w);
                w.Hide();
            }
        }
        return list;
    }

    static void Restore(List<Window> hidden)
    {
        foreach (var w in hidden)
        {
            try { w.Show(); } catch { /* window may have been closed */ }
        }
        hidden.Clear();
    }
}
