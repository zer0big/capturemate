using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GdiImaging = System.Drawing.Imaging;
using Drawing = System.Drawing;

namespace CaptureMate.Services;

public static class ImageUtil
{
    public static BitmapSource FromBitmap(Drawing.Bitmap bmp)
    {
        var rect = new Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, GdiImaging.ImageLockMode.ReadOnly, GdiImaging.PixelFormat.Format32bppRgb);
        try
        {
            var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null,
                data.Scan0, data.Stride * bmp.Height, data.Stride);
            src.Freeze();
            return src;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    public static BitmapSource ToBgr32(BitmapSource src)
    {
        if (src.Format == PixelFormats.Bgr32 && src.IsFrozen) return src;
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgr32, null, 0);
        int stride = conv.PixelWidth * 4;
        var buf = new byte[stride * conv.PixelHeight];
        conv.CopyPixels(buf, stride, 0);
        var result = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Bgr32, null, buf, stride);
        result.Freeze();
        return result;
    }

    /// <summary>Copies a region into an independent bitmap.</summary>
    public static BitmapSource Crop(BitmapSource src, Int32Rect r)
    {
        var bgr = ToBgr32(src);
        int stride = r.Width * 4;
        var buf = new byte[stride * r.Height];
        bgr.CopyPixels(r, buf, stride, 0);
        var result = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, buf, stride);
        result.Freeze();
        return result;
    }

    public static void CopyToClipboard(BitmapSource img)
    {
        var bgr = ToBgr32(img);
        for (int i = 0; i < 8; i++)
        {
            try
            {
                Clipboard.SetImage(bgr);
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(80);
            }
        }
    }

    public static void CopyText(string text)
    {
        for (int i = 0; i < 8; i++)
        {
            try
            {
                Clipboard.SetText(text);
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(80);
            }
        }
    }

    public static string NextAutoPath()
    {
        var s = App.Settings;
        Directory.CreateDirectory(s.SaveFolder);
        string ext = s.ImageFormat == "jpg" ? "jpg" : "png";
        string name = $"CaptureMate_{DateTime.Now:yyyyMMdd_HHmmss}";
        string path = System.IO.Path.Combine(s.SaveFolder, name + "." + ext);
        int i = 1;
        while (File.Exists(path))
            path = System.IO.Path.Combine(s.SaveFolder, $"{name}_{i++}.{ext}");
        return path;
    }

    public static void Save(BitmapSource img, string path)
    {
        string? dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        BitmapEncoder enc = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = Math.Clamp(App.Settings.JpegQuality, 10, 100) },
            ".bmp" => new BmpBitmapEncoder(),
            _ => new PngBitmapEncoder()
        };
        enc.Frames.Add(BitmapFrame.Create(img));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static BitmapSource Load(string path)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bi.UriSource = new Uri(path);
        bi.EndInit();
        bi.Freeze();
        return ToBgr32(bi);
    }
}
