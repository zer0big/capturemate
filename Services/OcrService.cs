using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using WpfBitmap = System.Windows.Media.Imaging.BitmapSource;

namespace CaptureMate.Services;

public static class OcrService
{
    public static async Task<string> RecognizeAsync(WpfBitmap image)
    {
        // Small captures recognise much better when enlarged.
        WpfBitmap src = image;
        if (image.PixelWidth < 900 && image.PixelHeight < 900)
        {
            var scaled = new TransformedBitmap(image, new ScaleTransform(2, 2));
            scaled.Freeze();
            src = scaled;
        }

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        ms.Position = 0;

        using var ras = ms.AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
        using var sb = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? throw new InvalidOperationException(
                         "OCR 엔진을 만들 수 없습니다. Windows 설정 > 시간 및 언어에서 언어 팩(OCR)을 설치해 주세요.");

        var result = await engine.RecognizeAsync(sb);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }
}
