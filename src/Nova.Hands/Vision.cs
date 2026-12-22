using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Nova.Hands;

/// <summary>A captured screen image sent to live vision, plus the exact physical desktop rectangle it covers.</summary>
public sealed record ScreenFrame(byte[] Jpeg, int Left, int Top, int Width, int Height, DateTime At, byte[] Thumb)
{
    /// <summary>Maps normalized 0..1000 coordinates from the vision model onto exact physical screen pixels.</summary>
    public (int X, int Y) ToScreen(double normX, double normY) =>
        (Left + Math.Clamp((int)Math.Round(normX / 1000.0 * Width), 0, Math.Max(0, Width - 1)),
         Top + Math.Clamp((int)Math.Round(normY / 1000.0 * Height), 0, Math.Max(0, Height - 1)));

    public (int X, int Y, int W, int H) ToScreenBox(double normX, double normY, double normW, double normH)
    {
        int pw = Math.Max(16, (int)Math.Round(Math.Clamp(normW, 1, 1000) / 1000.0 * Width));
        int ph = Math.Max(16, (int)Math.Round(Math.Clamp(normH, 1, 1000) / 1000.0 * Height));
        var (cx, cy) = ToScreen(normX, normY);
        return (cx - pw / 2, cy - ph / 2, pw, ph);
    }
}

/// <summary>
/// Live screen capture for real-time multimodal vision. Captures the active monitor (including tabs, hover bars,
/// context menus, canvas apps, and games), computes a tiny change-detection thumbnail, and encodes a compact JPEG.
/// Nothing is saved to disk.
/// </summary>
public static class Vision
{
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint h, uint f);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point p, uint f);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint m, ref MonitorInfo i);
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Box All, Work; public uint Flags; }

    /// <summary>Gets the physical rectangle of the monitor holding the active window (or cursor/primary screen).</summary>
    public static Box ActiveMonitor(nint? window = null)
    {
        nint mon = 0;
        if (window is { } h && h != 0 && Win.IsWindow(h)) mon = MonitorFromWindow(h, 2);
        else if (Win.GetCursorPos(out var pt)) mon = MonitorFromPoint(pt, 2);
        if (mon != 0)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(mon, ref info) && info.All.W >= 64 && info.All.H >= 64) return info.All;
        }
        return new Box { Left = 0, Top = 0, Right = Math.Max(64, Win.GetSystemMetrics(0)), Bottom = Math.Max(64, Win.GetSystemMetrics(1)) };
    }

    /// <summary>Computes a compact 16x16 RGB sample (768 bytes) for fast frame-diff checks.</summary>
    public static byte[] Thumbnail(byte[] bgra, int w, int h)
    {
        const int g = 16;
        var t = new byte[g * g * 3];
        int k = 0;
        for (int gy = 0; gy < g; gy++)
        {
            int sy = Math.Clamp((int)((gy + 0.5) * h / g), 0, h - 1);
            for (int gx = 0; gx < g; gx++)
            {
                int sx = Math.Clamp((int)((gx + 0.5) * w / g), 0, w - 1);
                int o = (sy * w + sx) * 4;
                t[k++] = bgra[o + 2]; // R
                t[k++] = bgra[o + 1]; // G
                t[k++] = bgra[o];     // B
            }
        }
        return t;
    }

    /// <summary>Mean absolute RGB difference between two thumbnails (0..255).</summary>
    public static double ThumbDiff(byte[]? a, byte[]? b)
    {
        if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 255;
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    /// <summary>Top-level window located directly under a physical screen point (handles popups & context menus).</summary>
    public static nint WindowAt(int x, int y)
    {
        var hit = Win.WindowFromPoint(new Point { X = x, Y = y });
        return hit == 0 ? 0 : Win.GetAncestor(hit, 2);
    }

    /// <summary>Captures the active monitor as a resized JPEG ready for Gemini Live.</summary>
    public static async Task<ScreenFrame?> Capture(nint? window = null, int maxDim = 1024, double quality = 0.68, CancellationToken c = default)
    {
        var box = ActiveMonitor(window);
        if (box.W < 64 || box.H < 64) return null;

        var raw = await Task.Run(() =>
        {
            var px = Ocr.Grab(box.Left, box.Top, box.W, box.H);
            return (Px: px, Thumb: Thumbnail(px, box.W, box.H));
        }, c);

        double scale = Math.Min(1.0, maxDim / (double)Math.Max(box.W, box.H));
        uint outW = (uint)Math.Max(64, Math.Round(box.W * scale));
        uint outH = (uint)Math.Max(64, Math.Round(box.H * scale));

        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(raw.Px.AsBuffer(), BitmapPixelFormat.Bgra8, box.W, box.H, BitmapAlphaMode.Ignore);
        using var stream = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue((float)Math.Clamp(quality, 0.35, 0.92), Windows.Foundation.PropertyType.Single) };
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, props).AsTask(c);
        enc.SetSoftwareBitmap(bmp);
        if (scale < 0.999)
        {
            enc.BitmapTransform.ScaledWidth = outW;
            enc.BitmapTransform.ScaledHeight = outH;
            enc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Linear;
        }
        await enc.FlushAsync().AsTask(c);
        var jpeg = new byte[stream.Size];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size).AsTask(c);
        reader.ReadBytes(jpeg);
        return new ScreenFrame(jpeg, box.Left, box.Top, box.W, box.H, DateTime.UtcNow, raw.Thumb);
    }
}
