using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Mind;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace Nova.Service;

/// <summary>One labeled targeting box drawn on the holographic camera preview (0..1000 normalized).</summary>
public sealed record CameraBox(string Label, double X, double Y, double W, double H);

/// <summary>
/// High-speed, on-demand webcam capture using Windows MediaFrameReader (video only — never touches the mic).
/// Streams raw BGRA8 frames through a shared MemoryMappedFile ("Local\\NovaCameraFrame") at ~20 FPS with
/// zero disk writes and zero per-frame JPEG encoding. JPEGs are encoded lazily only for Gemini Live or snapshots.
/// </summary>
public sealed class CameraService(Kernel k) : IDisposable
{
    public const string SharedFrameName = @"Local\NovaCameraFrame";
    public const int MaxPreviewW = 640, MaxPreviewH = 480;
    public const int HeaderBytes = 16; // seq, width, height, byteLen
    public const int SharedFrameBytes = HeaderBytes + MaxPreviewW * MaxPreviewH * 4;

    readonly SemaphoreSlim _gate = new(1);
    readonly Lock _boxGate = new();
    readonly Lock _frameGate = new();

    MediaCapture? _cap;
    MediaFrameReader? _reader;
    CancellationTokenSource? _fallbackLoop;
    MemoryMappedFile? _mmf;
    MemoryMappedViewAccessor? _view;

    byte[]? _latestBgra;
    int _latestW, _latestH;
    byte[]? _lastJpeg;
    int _seq;
    int _busyFrame;
    long _lastPreviewTick;
    DateTime _boxesUntil;
    CameraBox[] _boxes = [];

    public bool Open => _cap != null;
    public byte[]? LastJpeg => _lastJpeg;
    public string? LastError { get; private set; }
    public CameraBox[] Boxes
    {
        get { lock (_boxGate) return DateTime.UtcNow <= _boxesUntil ? _boxes : []; }
    }

    static string MediaDir => Paths.In("media");

    public async Task<(bool Ok, string Message)> Start(CancellationToken c = default)
    {
        await _gate.WaitAsync(c);
        try
        {
            if (k.Attention.Mode(k.Presence).Mode is Quiet.Privacy or Quiet.Recording)
                return (false, "Camera is blocked while Privacy or Recording mode is active.");

            if (_cap != null) return (true, "Camera is already open.");

            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            if (devices.Count == 0)
            {
                LastError = "No camera was found on this PC.";
                k.Pipe.Broadcast("camera.state", new { open = false, error = LastError });
                return (false, LastError);
            }

            _mmf ??= MemoryMappedFile.CreateOrOpen(SharedFrameName, SharedFrameBytes);
            _view ??= _mmf.CreateViewAccessor(0, SharedFrameBytes);

            var cap = new MediaCapture();
            await cap.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = devices[0].Id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
            });
            cap.Failed += (sender, args) =>
            {
                Log.Info("camera failed: " + args.Message);
                _ = Task.Run(Stop);
            };

            _cap = cap;
            LastError = null;

            // Prefer continuous hardware video streaming via MediaFrameReader (~20-30 FPS, zero shutter lag).
            var startedReader = await TryStartFrameReader(cap);
            if (!startedReader)
            {
                Log.Info("camera: MediaFrameReader unavailable; falling back to photo loop");
                _fallbackLoop = new CancellationTokenSource();
                _ = Task.Run(() => FallbackLoop(_fallbackLoop.Token));
            }

            k.Pipe.Broadcast("camera.state", new { open = true, device = devices[0].Name });
            k.Events.Publish("camera.opened", new { device = devices[0].Name }, Origin.Owner, "camera");
            return (true, $"Camera open ({devices[0].Name}).");
        }
        catch (UnauthorizedAccessException)
        {
            LastError = "Camera access is blocked. Allow camera access in Windows Privacy & Security settings.";
            k.Pipe.Broadcast("camera.state", new { open = false, error = LastError });
            return (false, LastError);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotSupportedException)
        {
            LastError = "Could not open camera: " + e.Message;
            Log.Error("camera start", e);
            k.Pipe.Broadcast("camera.state", new { open = false, error = LastError });
            return (false, LastError);
        }
        finally
        {
            _gate.Release();
        }
    }

    async Task<bool> TryStartFrameReader(MediaCapture cap)
    {
        try
        {
            var source = cap.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (source == null) return false;

            // Pick a fast, crisp preview format (<= 640px wide preferred, highest FPS).
            var bestFormat = source.SupportedFormats
                .Where(f => f.VideoFormat != null && f.VideoFormat.Width >= 320)
                .OrderBy(f => f.VideoFormat.Width <= 640 ? 0 : 1)
                .ThenBy(f => Math.Abs((int)f.VideoFormat.Width - 640))
                .ThenByDescending(f => f.FrameRate.Denominator > 0 ? (double)f.FrameRate.Numerator / f.FrameRate.Denominator : 0)
                .FirstOrDefault();

            if (bestFormat != null)
            {
                try { await source.SetFormatAsync(bestFormat); } catch (Exception e) { Log.Info("camera format: " + e.Message); }
            }

            var reader = await cap.CreateFrameReaderAsync(source);
            reader.FrameArrived += OnFrameArrived;
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= OnFrameArrived;
                reader.Dispose();
                return false;
            }
            _reader = reader;
            Log.Info($"camera streaming via MediaFrameReader ({source.CurrentFormat.VideoFormat.Width}x{source.CurrentFormat.VideoFormat.Height})");
            return true;
        }
        catch (Exception e)
        {
            Log.Info("camera MediaFrameReader init: " + e.Message);
            return false;
        }
    }

    void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (k.Attention.Mode(k.Presence).Mode is Quiet.Privacy or Quiet.Recording)
        {
            _ = Task.Run(Stop);
            return;
        }

        // Throttle preview writes to ~24 FPS (40 ms) and drop overlapping frames to stay low-latency.
        var nowTick = Environment.TickCount64;
        if (nowTick - Interlocked.Read(ref _lastPreviewTick) < 40) return;
        if (Interlocked.CompareExchange(ref _busyFrame, 1, 0) != 0) return;

        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var rawBmp = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (rawBmp == null) return;

            Interlocked.Exchange(ref _lastPreviewTick, nowTick);

            SoftwareBitmap? converted = null;
            try
            {
                var bgra = rawBmp.BitmapPixelFormat == BitmapPixelFormat.Bgra8 && rawBmp.BitmapAlphaMode == BitmapAlphaMode.Premultiplied
                    ? rawBmp
                    : (converted = SoftwareBitmap.Convert(rawBmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied));

                int sw = bgra.PixelWidth, sh = bgra.PixelHeight;
                if (sw <= 0 || sh <= 0) return;

                var rawBytes = new byte[sw * sh * 4];
                var buf = new Windows.Storage.Streams.Buffer((uint)rawBytes.Length);
                bgra.CopyToBuffer(buf);
                using (var dr = DataReader.FromBuffer(buf))
                    dr.ReadBytes(rawBytes);

                // Fast integer downsample into <= 640x480 when camera outputs larger resolution (e.g. 1280x720).
                byte[] outBytes;
                int ow, oh;
                if (sw <= MaxPreviewW && sh <= MaxPreviewH)
                {
                    outBytes = rawBytes; ow = sw; oh = sh;
                }
                else
                {
                    double scale = Math.Min((double)MaxPreviewW / sw, (double)MaxPreviewH / sh);
                    ow = Math.Max(1, (int)Math.Round(sw * scale));
                    oh = Math.Max(1, (int)Math.Round(sh * scale));
                    outBytes = DownsampleBgra(rawBytes, sw, sh, ow, oh);
                }

                lock (_frameGate)
                {
                    _latestBgra = outBytes;
                    _latestW = ow;
                    _latestH = oh;
                }
                PublishSharedFrame(outBytes, ow, oh);
            }
            finally
            {
                converted?.Dispose();
            }
        }
        catch (Exception e) { Log.Error("camera arrive", e); }
        finally { Interlocked.Exchange(ref _busyFrame, 0); }
    }

    static byte[] DownsampleBgra(byte[] src, int sw, int sh, int dw, int dh)
    {
        var dst = new byte[dw * dh * 4];
        for (int y = 0; y < dh; y++)
        {
            int sy = y * sh / dh;
            int sRow = sy * sw * 4;
            int dRow = y * dw * 4;
            for (int x = 0; x < dw; x++)
            {
                int sx = x * sw / dw;
                int si = sRow + sx * 4;
                int di = dRow + x * 4;
                dst[di] = src[si];
                dst[di + 1] = src[si + 1];
                dst[di + 2] = src[si + 2];
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    void PublishSharedFrame(byte[] bgra, int w, int h)
    {
        var view = _view;
        if (view == null || bgra.Length > SharedFrameBytes - HeaderBytes) return;
        // Write pixels first, bump seq last so reader only sees complete frames (seq odd = writing).
        int nextSeq = Interlocked.Add(ref _seq, 2);
        view.Write(0, nextSeq - 1);
        view.Write(4, w);
        view.Write(8, h);
        view.Write(12, bgra.Length);
        view.WriteArray(HeaderBytes, bgra, 0, bgra.Length);
        view.Write(0, nextSeq);
    }

    public void Stop()
    {
        if (!_gate.Wait(2000)) return;
        try
        {
            _fallbackLoop?.Cancel();
            _fallbackLoop?.Dispose();
            _fallbackLoop = null;

            var reader = _reader;
            _reader = null;
            if (reader != null)
            {
                try { reader.FrameArrived -= OnFrameArrived; reader.StopAsync().AsTask().Wait(600); reader.Dispose(); }
                catch (Exception e) { Log.Error("camera reader stop", e); }
            }

            var cap = _cap;
            _cap = null;
            if (cap != null)
            {
                try { cap.Dispose(); } catch (Exception e) { Log.Error("camera dispose", e); }
                k.Pipe.Broadcast("camera.state", new { open = false });
                k.Events.Publish("camera.closed", new { }, Origin.Owner, "camera");
            }
            ClearBoxes();
            lock (_frameGate) { _latestBgra = null; _latestW = _latestH = 0; }
            _lastJpeg = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Encodes the latest live frame as JPEG (used lazily by Gemini Live and SaveSnapshot, never in the 20 FPS preview path).</summary>
    public async Task<byte[]?> CaptureFrame(int maxDim = 960, double quality = 0.78, CancellationToken c = default)
    {
        byte[]? bgra; int w, h;
        lock (_frameGate) { bgra = _latestBgra; w = _latestW; h = _latestH; }
        if (bgra != null && w > 0 && h > 0)
        {
            try
            {
                using var outStream = new InMemoryRandomAccessStream();
                var encProps = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue((float)quality, Windows.Foundation.PropertyType.Single) };
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outStream, encProps);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, bgra);
                await encoder.FlushAsync();
                outStream.Seek(0);
                var jpeg = new byte[outStream.Size];
                using var dr = new DataReader(outStream.GetInputStreamAt(0));
                await dr.LoadAsync((uint)outStream.Size);
                dr.ReadBytes(jpeg);
                _lastJpeg = jpeg;
                return jpeg;
            }
            catch (Exception e) { Log.Error("camera encode", e); return null; }
        }

        // Fallback when MediaFrameReader isn't available yet.
        var cap = _cap;
        if (cap == null) return null;
        try
        {
            using var raw = new InMemoryRandomAccessStream();
            await cap.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), raw);
            raw.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(raw);
            uint dw = decoder.PixelWidth, dh = decoder.PixelHeight;
            double scale = Math.Min(1.0, Math.Min((double)MaxPreviewW / dw, (double)MaxPreviewH / dh));
            uint nw = Math.Max(1, (uint)Math.Round(dw * scale));
            uint nh = Math.Max(1, (uint)Math.Round(dh * scale));
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform { ScaledWidth = nw, ScaledHeight = nh, InterpolationMode = BitmapInterpolationMode.Linear }, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            lock (_frameGate) { _latestBgra = pixels; _latestW = (int)nw; _latestH = (int)nh; }
            PublishSharedFrame(pixels, (int)nw, (int)nh);
            return await CaptureFrame(maxDim, quality, c);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception e) { Log.Error("camera fallback frame", e); return null; }
    }

    async Task FallbackLoop(CancellationToken c)
    {
        while (!c.IsCancellationRequested && _cap != null)
        {
            if (k.Attention.Mode(k.Presence).Mode is Quiet.Privacy or Quiet.Recording) { Stop(); return; }
            await CaptureFrame(maxDim: 640, quality: 0.72, c: c);
            try { await Task.Delay(120, c); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Saves the latest frame into data\media\ for explicit snapshot or "remember this" requests.</summary>
    public async Task<string?> SaveSnapshot(string? label = null, CancellationToken c = default)
    {
        var jpeg = await CaptureFrame(maxDim: 1280, quality: 0.86, c: c) ?? _lastJpeg;
        if (jpeg == null || jpeg.Length == 0) return null;
        var dir = MediaDir;
        Directory.CreateDirectory(dir);
        var slug = string.IsNullOrWhiteSpace(label) ? "" : "-" + Regex.Replace(label.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > 28) slug = slug[..28].Trim('-');
        var file = Path.Combine(dir, $"camera-{k.Clock.Now.LocalDateTime:yyyyMMdd-HHmmss}{slug}.jpg");
        await File.WriteAllBytesAsync(file, jpeg, c);
        return file;
    }

    public static CameraBox[] ClampBoxes(IEnumerable<CameraBox> items) =>
    [
        .. items
            .Where(b => !string.IsNullOrWhiteSpace(b.Label) && b.W > 5 && b.H > 5)
            .Take(12)
            .Select(b => new CameraBox(
                b.Label.Trim().Length > 36 ? b.Label.Trim()[..36] : b.Label.Trim(),
                Math.Clamp(b.X, 0, 995),
                Math.Clamp(b.Y, 0, 995),
                Math.Clamp(b.W, 10, 1000 - Math.Clamp(b.X, 0, 995)),
                Math.Clamp(b.H, 10, 1000 - Math.Clamp(b.Y, 0, 995)))),
    ];

    public void MarkBoxes(IEnumerable<CameraBox> items, int seconds = 12)
    {
        var clean = ClampBoxes(items);
        lock (_boxGate) { _boxes = clean; _boxesUntil = DateTime.UtcNow.AddSeconds(Math.Clamp(seconds, 2, 60)); }
        k.Pipe.Broadcast("camera.boxes", new { boxes = clean.Select(b => new { label = b.Label, x = b.X, y = b.Y, w = b.W, h = b.H }).ToArray() });
    }

    public void ClearBoxes()
    {
        lock (_boxGate) { _boxes = []; _boxesUntil = DateTime.MinValue; }
        k.Pipe.Broadcast("camera.boxes", new { boxes = Array.Empty<object>() });
    }

    public void Dispose()
    {
        Stop();
        _view?.Dispose();
        _mmf?.Dispose();
    }
}
