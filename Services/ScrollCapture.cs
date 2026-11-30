using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CaptureMate.Services;

/// <summary>
/// Scroll capture: wheel-scrolls the content under the selected region and stitches the frames
/// by locating the vertical shift between consecutive frames.
/// </summary>
public static class ScrollCapture
{
    const int MaxFrames = 120;
    const int MaxRows = 18000;

    sealed class Frame
    {
        public byte[] Pixels = Array.Empty<byte>();
        public int[] RowHash = Array.Empty<int>();
    }

    public static async Task<BitmapSource?> CaptureAsync(Int32Rect region, CancellationToken ct)
    {
        int w = region.Width, h = region.Height, stride = w * 4;
        if (w < 20 || h < 60) return null;

        NativeMethods.SetCursorPos(region.X + w / 2, region.Y + h / 2);
        await SafeDelay(250, ct);

        var prev = await GrabStableAsync(region, ct);
        var chunks = new List<byte[]> { prev.Pixels };
        int totalRows = h;
        int notches = h >= 700 ? 3 : h >= 350 ? 2 : 1;
        int hint = -1;

        for (int i = 0; i < MaxFrames && !ct.IsCancellationRequested && totalRows < MaxRows; i++)
        {
            for (int n = 0; n < notches; n++) NativeMethods.SendWheel(-120);
            await SafeDelay(380, ct);
            if (ct.IsCancellationRequested) break;

            var next = await GrabStableAsync(region, ct);

            // Nothing moved -> reached the end.
            if (SameRatio(prev.RowHash, next.RowHash, h) > 0.995) break;

            int d = FindShift(prev.RowHash, next.RowHash, h, hint, out double ratio);
            if (d <= 0 || ratio < 0.6) break;

            var chunk = new byte[d * stride];
            Buffer.BlockCopy(next.Pixels, (h - d) * stride, chunk, 0, chunk.Length);
            chunks.Add(chunk);
            totalRows += d;
            hint = d;
            prev = next;
        }

        var all = new byte[totalRows * stride];
        int offset = 0;
        foreach (var c in chunks)
        {
            Buffer.BlockCopy(c, 0, all, offset, c.Length);
            offset += c.Length;
        }

        var bmp = BitmapSource.Create(w, totalRows, 96, 96, PixelFormats.Bgr32, null, all, stride);
        bmp.Freeze();
        return bmp;
    }

    static async Task SafeDelay(int ms, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct); }
        catch (TaskCanceledException) { }
    }

    /// <summary>Captures until two consecutive grabs match (handles smooth-scroll animation).</summary>
    static async Task<Frame> GrabStableAsync(Int32Rect region, CancellationToken ct)
    {
        var a = MakeFrame(region);
        for (int i = 0; i < 4 && !ct.IsCancellationRequested; i++)
        {
            await SafeDelay(110, ct);
            var b = MakeFrame(region);
            if (SameRatio(a.RowHash, b.RowHash, region.Height) > 0.9999) return b;
            a = b;
        }
        return a;
    }

    static Frame MakeFrame(Int32Rect region)
    {
        int w = region.Width, h = region.Height;
        var px = ScreenGrabber.GrabPixels(region);
        var hash = new int[h];
        // Ignore the right-most columns: scrollbars change while scrolling.
        int usable = w > 220 ? w - 20 : w;
        for (int y = 0; y < h; y++)
        {
            uint v = 2166136261;
            int rowStart = y * w * 4;
            for (int x = 0; x < usable; x += 2)
            {
                int o = rowStart + x * 4;
                v = (v ^ (uint)(px[o] | (px[o + 1] << 8) | (px[o + 2] << 16))) * 16777619;
            }
            hash[y] = (int)v;
        }
        return new Frame { Pixels = px, RowHash = hash };
    }

    static double SameRatio(int[] a, int[] b, int h)
    {
        int m = 0;
        for (int y = 0; y < h; y++) if (a[y] == b[y]) m++;
        return (double)m / h;
    }

    /// <summary>
    /// Finds d such that next[y] == prev[y + d] for most rows (content moved up by d pixels).
    /// </summary>
    static int FindShift(int[] prev, int[] next, int h, int hint, out double ratio)
    {
        int minOverlap = Math.Max(24, h / 8);
        int best = -1;
        double bestRatio = -1;

        for (int d = 1; d <= h - minOverlap; d++)
        {
            int overlap = h - d, m = 0;
            for (int y = 0; y < overlap; y++)
                if (next[y] == prev[y + d]) m++;

            double r = (double)m / overlap;
            bool better = r > bestRatio + 1e-9;
            bool tie = Math.Abs(r - bestRatio) <= 1e-9 && hint > 0 && best > 0 && Math.Abs(d - hint) < Math.Abs(best - hint);
            if (better || tie)
            {
                best = d;
                bestRatio = r;
            }
        }

        ratio = bestRatio;
        return best;
    }
}
