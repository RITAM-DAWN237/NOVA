using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Interop.UIAutomationClient;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Nova.Hands;

/// <summary>Live snapshot of what sits directly beneath the owner's mouse cursor right now.</summary>
public sealed record CursorSpot(int X, int Y, double NormX, double NormY, nint Window, string App, string Title, string? ElementName, string? ElementKind, int Ex, int Ey, int Ew, int Eh, bool IsZoomed = false);

/// <summary>A captured screen image sent to live vision, plus the exact physical desktop rectangle it covers.</summary>
public sealed record ScreenFrame(byte[] Jpeg, int Left, int Top, int Width, int Height, DateTime At, byte[] Thumb, bool IsZoom = false, bool HasGrid = false)
{
    /// <summary>Maps normalized 0..1000 coordinates from the vision model onto exact physical screen pixels.</summary>
    public (int X, int Y) ToScreen(double normX, double normY) =>
        (Left + (int)Math.Round(Math.Clamp(normX, 0, 1000) / 1000.0 * Math.Max(0, Width - 1)),
         Top + (int)Math.Round(Math.Clamp(normY, 0, 1000) / 1000.0 * Math.Max(0, Height - 1)));

    /// <summary>Maps exact physical screen pixels onto normalized 0..1000 coordinates within this frame.</summary>
    public (double NormX, double NormY) ToNormalized(int px, int py) =>
        (Math.Clamp((px - Left) * 1000.0 / Math.Max(1, Width - 1), 0, 1000),
         Math.Clamp((py - Top) * 1000.0 / Math.Max(1, Height - 1), 0, 1000));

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
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint d, int x, int y, int w, int h, nint s, int sx, int sy, uint op);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint b, uint start, uint n, byte[] bits, ref BITMAPINFOHEADER i, uint use);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint o);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")] static extern bool GetIconInfo(nint hIcon, out ICONINFO pii);
    [DllImport("user32.dll")] static extern bool DrawIconEx(nint hdc, int x, int y, nint hIcon, int cx, int cy, uint step, nint flicker, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Box All, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint Size; public int W, H; public ushort Planes, Bits; public uint Comp, Image; public int Xp, Yp; public uint Used, Important; }
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public nint Cursor; public Point Pt; }
    [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool Icon; public int HotX, HotY; public nint Mask, Color; }

    /// <summary>Captures a screen rectangle with the real Windows mouse cursor drawn on top (plus an optional high-contrast ring for live vision).</summary>
    internal static byte[] GrabWithCursor(int left, int top, int w, int h, bool highlightCursor = true)
    {
        var sc = GetDC(0); var dc = CreateCompatibleDC(sc); var bmp = CreateCompatibleBitmap(sc, w, h); var old = SelectObject(dc, bmp);
        try
        {
            BitBlt(dc, 0, 0, w, h, sc, left, top, 0x00CC0020);
            int? tipX = null, tipY = null;
            var ci = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
            if (GetCursorInfo(ref ci) && (ci.Flags & 1) != 0 && ci.Cursor != 0)
            {
                int hx = 0, hy = 0;
                if (GetIconInfo(ci.Cursor, out var ii)) { hx = ii.HotX; hy = ii.HotY; if (ii.Mask != 0) DeleteObject(ii.Mask); if (ii.Color != 0) DeleteObject(ii.Color); }
                int cx = ci.Pt.X - left - hx, cy = ci.Pt.Y - top - hy;
                tipX = ci.Pt.X - left; tipY = ci.Pt.Y - top;
                if (cx > -64 && cy > -64 && cx < w + 64 && cy < h + 64) DrawIconEx(dc, cx, cy, ci.Cursor, 0, 0, 0, 0, 3);
            }
            var bi = new BITMAPINFOHEADER { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 };
            var px = new byte[w * h * 4];
            SelectObject(dc, old);
            GetDIBits(sc, bmp, 0, (uint)h, px, ref bi, 0);
            for (int k = 3; k < px.Length; k += 4) px[k] = 255;
            if (highlightCursor && tipX is { } tx && tipY is { } ty && tx >= 0 && tx < w && ty >= 0 && ty < h)
                DrawCursorRing(px, w, h, tx, ty);
            return px;
        }
        finally { DeleteObject(bmp); DeleteDC(dc); _ = ReleaseDC(0, sc); }
    }

    /// <summary>Gets the current physical mouse cursor position, or null if unavailable.</summary>
    public static (int X, int Y)? CursorPos() => Win.GetCursorPos(out var pt) ? (pt.X, pt.Y) : null;

    /// <summary>Inspects the exact window and UI Automation element currently beneath the physical mouse cursor.</summary>
    public static CursorSpot? InspectCursor(ScreenFrame? refFrame = null)
    {
        if (!Win.GetCursorPos(out var pt)) return null;
        var mon = ActiveMonitor(null);
        var basis = refFrame ?? new ScreenFrame([], mon.Left, mon.Top, mon.W, mon.H, DateTime.UtcNow, []);
        var (nx, ny) = basis.ToNormalized(pt.X, pt.Y);
        var win = WindowAt(pt.X, pt.Y);
        var info = win != 0 ? Desk.Of(win) : null;
        string? elName = null, elKind = null;
        int ex = 0, ey = 0, ew = 0, eh = 0;
        try
        {
            var el = Uia.Auto.ElementFromPoint(new tagPOINT { x = pt.X, y = pt.Y });
            if (el != null && el.CurrentIsPassword == 0)
            {
                var r = el.CurrentBoundingRectangle;
                elName = string.IsNullOrWhiteSpace(el.CurrentName) ? null : el.CurrentName.Trim();
                if (elName is { Length: > 120 }) elName = elName[..118] + "…";
                elKind = el.CurrentLocalizedControlType;
                ex = r.left; ey = r.top; ew = Math.Max(0, r.right - r.left); eh = Math.Max(0, r.bottom - r.top);
            }
        }
        catch (COMException) { }
        return new CursorSpot(pt.X, pt.Y, Math.Round(nx, 1), Math.Round(ny, 1), win, info == null ? "" : Desk.Name(info), info?.Title ?? "", elName, elKind, ex, ey, ew, eh, refFrame?.IsZoom == true);
    }

    static void BlendPixel(byte[] px, int w, int h, int x, int y, byte r, byte g, byte b, float alpha)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int o = (y * w + x) * 4;
        float inv = 1f - alpha;
        px[o] = (byte)Math.Clamp(px[o] * inv + b * alpha, 0, 255);
        px[o + 1] = (byte)Math.Clamp(px[o + 1] * inv + g * alpha, 0, 255);
        px[o + 2] = (byte)Math.Clamp(px[o + 2] * inv + r * alpha, 0, 255);
        px[o + 3] = 255;
    }

    /// <summary>Draws a subtle, high-contrast ring around the cursor hotspot so vision models never lose track of a tiny pointer.</summary>
    public static void DrawCursorRing(byte[] px, int w, int h, int cx, int cy, int radius = 16)
    {
        for (int dy = -radius - 2; dy <= radius + 2; dy++)
        {
            for (int dx = -radius - 2; dx <= radius + 2; dx++)
            {
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(d - radius) <= 1.35) BlendPixel(px, w, h, cx + dx, cy + dy, 0, 230, 255, 0.85f);
                else if (Math.Abs(d - (radius + 1.8)) <= 0.9 || Math.Abs(d - (radius - 1.8)) <= 0.9) BlendPixel(px, w, h, cx + dx, cy + dy, 0, 0, 0, 0.55f);
            }
        }
        // Tiny outer crosshair ticks pointing cleanly toward the hotspot without obscuring it.
        for (int t = 6; t <= 11; t++)
        {
            BlendPixel(px, w, h, cx + t, cy, 0, 230, 255, 0.85f);
            BlendPixel(px, w, h, cx - t, cy, 0, 230, 255, 0.85f);
            BlendPixel(px, w, h, cx, cy + t, 0, 230, 255, 0.85f);
            BlendPixel(px, w, h, cx, cy - t, 0, 230, 255, 0.85f);
        }
    }

    static readonly Dictionary<char, string[]> TinyFont = new()
    {
        ['0'] = ["111", "101", "101", "101", "111"],
        ['1'] = ["010", "110", "010", "010", "111"],
        ['2'] = ["111", "001", "111", "100", "111"],
        ['3'] = ["111", "001", "111", "001", "111"],
        ['4'] = ["101", "101", "111", "001", "001"],
        ['5'] = ["111", "100", "111", "001", "111"],
        ['6'] = ["111", "100", "111", "101", "111"],
        ['7'] = ["111", "001", "001", "010", "010"],
        ['8'] = ["111", "101", "111", "101", "111"],
        ['9'] = ["111", "101", "111", "001", "111"],
    };

    static void DrawLabel(byte[] px, int w, int h, int x, int y, string text, int scale = 2)
    {
        int bw = text.Length * 4 * scale + 3, bh = 5 * scale + 4;
        for (int dy = 0; dy < bh; dy++)
            for (int dx = 0; dx < bw; dx++)
                BlendPixel(px, w, h, x + dx, y + dy, 8, 12, 18, 0.72f);
        int ox = x + 2;
        foreach (var ch in text)
        {
            if (TinyFont.TryGetValue(ch, out var rows))
            {
                for (int r = 0; r < rows.Length; r++)
                    for (int c = 0; c < rows[r].Length; c++)
                        if (rows[r][c] == '1')
                            for (int sy = 0; sy < scale; sy++)
                                for (int sx = 0; sx < scale; sx++)
                                    BlendPixel(px, w, h, ox + c * scale + sx, y + 2 + r * scale + sy, 255, 224, 96, 0.95f);
            }
            ox += 4 * scale;
        }
    }

    /// <summary>Draws a crisp, lightweight 0..1000 coordinate grid with 4-edge ruler labels onto a BGRA buffer so vision models read exact targets.</summary>
    public static void DrawGrid(byte[] px, int w, int h, int step = 100)
    {
        if (step <= 0 || w < 64 || h < 64) return;
        int labelScale = w >= 900 ? 2 : 1;
        int labelW = 3 * 4 * labelScale + 4;
        int labelH = 5 * labelScale + 5;
        // Subtle 50-unit edge tick marks along all four borders for between-line precision.
        int half = step / 2;
        if (half >= 25)
        {
            for (int n = half; n < 1000; n += step)
            {
                int gx = (int)Math.Round(n / 1000.0 * (w - 1));
                int gy = (int)Math.Round(n / 1000.0 * (h - 1));
                for (int t = 0; t < 8; t++)
                {
                    BlendPixel(px, w, h, gx, t, 255, 215, 80, 0.72f);
                    BlendPixel(px, w, h, gx, h - 1 - t, 255, 215, 80, 0.72f);
                    BlendPixel(px, w, h, t, gy, 255, 215, 80, 0.72f);
                    BlendPixel(px, w, h, w - 1 - t, gy, 255, 215, 80, 0.72f);
                }
            }
        }
        for (int n = step; n < 1000; n += step)
        {
            int gx = (int)Math.Round(n / 1000.0 * (w - 1));
            int gy = (int)Math.Round(n / 1000.0 * (h - 1));
            bool major = n % 200 == 0 || n == 500;
            float alpha = major ? 0.36f : 0.20f;
            for (int y = 0; y < h; y++) BlendPixel(px, w, h, gx, y, 255, 215, 80, alpha);
            for (int x = 0; x < w; x++) BlendPixel(px, w, h, x, gy, 255, 215, 80, alpha);
            var txt = n.ToString();
            // Label ALL four edges (every 100 on Y so vertical lines are effortless to read, major on top/bottom or every 100 when wide).
            if (major || w >= 900)
            {
                int lx = Math.Clamp(gx - labelW / 2, 2, Math.Max(2, w - labelW - 2));
                DrawLabel(px, w, h, lx, 2, txt, labelScale);
                DrawLabel(px, w, h, lx, Math.Max(2, h - labelH - 2), txt, labelScale);
            }
            if (major || h >= 550)
            {
                int ly = Math.Clamp(gy - labelH / 2, 2, Math.Max(2, h - labelH - 2));
                DrawLabel(px, w, h, 2, ly, txt, labelScale);
                DrawLabel(px, w, h, Math.Max(2, w - labelW - 2), ly, txt, labelScale);
            }
        }
    }

    /// <summary>Captures a small square patch centered at (x, y) for fast before/after action verification.</summary>
    public static byte[] SamplePatch(int x, int y, int half = 48) => Ocr.Grab(x - half, y - half, half * 2, half * 2);

    /// <summary>Mean absolute RGB difference between two BGRA pixel patches (0..255).</summary>
    public static double PatchDiff(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length); if (n == 0) return 0;
        long sum = 0;
        for (int i = 0; i < n; i += 4) sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
        return sum / (double)(n / 4 * 3);
    }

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

    /// <summary>Captures the active monitor as a sharp JPEG (with the real mouse cursor and optional ring/grid) ready for Gemini Live.</summary>
    public static async Task<ScreenFrame?> Capture(nint? window = null, int maxDim = 1440, double quality = 0.80, bool highlightCursor = true, bool grid = false, CancellationToken c = default)
    {
        var box = ActiveMonitor(window);
        if (box.W < 64 || box.H < 64) return null;

        var raw = await Task.Run(() =>
        {
            var px = GrabWithCursor(box.Left, box.Top, box.W, box.H, highlightCursor);
            var thumb = Thumbnail(px, box.W, box.H);
            if (grid) DrawGrid(px, box.W, box.H, 100);
            return (Px: px, Thumb: thumb);
        }, c);

        var jpeg = await EncodeJpeg(raw.Px, box.W, box.H, maxDim, quality, c);
        return new ScreenFrame(jpeg, box.Left, box.Top, box.W, box.H, DateTime.UtcNow, raw.Thumb, IsZoom: false, HasGrid: grid);
    }

    /// <summary>Captures a zoomed crop centered on normalized (0..1000) coordinates of a reference frame (with an optional 0..1000 coordinate grid for exact aiming).</summary>
    public static async Task<ScreenFrame?> CaptureZoom(ScreenFrame refFrame, double normX, double normY, int radiusPx = 220, int maxDim = 1024, double quality = 0.85, bool grid = true, bool highlightCursor = true, CancellationToken c = default)
    {
        var (cx, cy) = refFrame.ToScreen(normX, normY);
        int left = Math.Clamp(cx - radiusPx, refFrame.Left, refFrame.Left + Math.Max(0, refFrame.Width - 64));
        int top = Math.Clamp(cy - radiusPx, refFrame.Top, refFrame.Top + Math.Max(0, refFrame.Height - 64));
        int w = Math.Min(radiusPx * 2, refFrame.Left + refFrame.Width - left);
        int h = Math.Min(radiusPx * 2, refFrame.Top + refFrame.Height - top);
        if (w < 64 || h < 64) return null;
        var raw = await Task.Run(() =>
        {
            var px = GrabWithCursor(left, top, w, h, highlightCursor);
            var thumb = Thumbnail(px, w, h);
            if (grid) DrawGrid(px, w, h, 100);
            return (Px: px, Thumb: thumb);
        }, c);
        var jpeg = await EncodeJpeg(raw.Px, w, h, maxDim, quality, c);
        return new ScreenFrame(jpeg, left, top, w, h, DateTime.UtcNow, raw.Thumb, IsZoom: true, HasGrid: grid);
    }

    /// <summary>Captures a zoomed, grid-labeled crop centered directly on the real mouse cursor.</summary>
    public static async Task<ScreenFrame?> CaptureCursorZoom(int radiusPx = 220, int maxDim = 1024, double quality = 0.85, bool grid = true, CancellationToken c = default)
    {
        if (!Win.GetCursorPos(out var pt)) return null;
        var mon = ActiveMonitor(null);
        var basis = new ScreenFrame([], mon.Left, mon.Top, mon.W, mon.H, DateTime.UtcNow, []);
        var (nx, ny) = basis.ToNormalized(pt.X, pt.Y);
        return await CaptureZoom(basis, nx, ny, radiusPx, maxDim, quality, grid, highlightCursor: true, c);
    }

    static async Task<byte[]> EncodeJpeg(byte[] px, int w, int h, int maxDim, double quality, CancellationToken c)
    {
        double scale = Math.Min(1.0, maxDim / (double)Math.Max(w, h));
        uint outW = (uint)Math.Max(64, Math.Round(w * scale));
        uint outH = (uint)Math.Max(64, Math.Round(h * scale));

        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        using var stream = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue((float)Math.Clamp(quality, 0.35, 0.95), Windows.Foundation.PropertyType.Single) };
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, props).AsTask(c);
        enc.SetSoftwareBitmap(bmp);
        if (scale < 0.999)
        {
            enc.BitmapTransform.ScaledWidth = outW;
            enc.BitmapTransform.ScaledHeight = outH;
            enc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        await enc.FlushAsync().AsTask(c);
        var jpeg = new byte[stream.Size];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size).AsTask(c);
        reader.ReadBytes(jpeg);
        return jpeg;
    }
}
