using System.IO.MemoryMappedFiles;
using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

public sealed record HudBox(string Label, float X, float Y, float W, float H);

/// <summary>Floating holographic webcam preview matching NOVA's frosted-glass cockpit theme, with object targeting boxes.</summary>
public sealed class CameraPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "camera";
    public override string Name => "Camera";
    public string Status = "Connecting to camera…";
    public string? Error;
    public bool Active = true;
    public HudBox[] Boxes = [];
    public double BoxesUntil;

    MemoryMappedFile? _mmf;
    MemoryMappedViewAccessor? _view;
    byte[]? _buf;
    int _loadedSeq;
    const string SharedFrameName = @"Local\NovaCameraFrame";
    const int HeaderBytes = 16, MaxBytes = HeaderBytes + 640 * 480 * 4;
    public bool HasFrame => T.GetLivePicture("camera") != null;

    protected override bool Live => true;
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 468;
        H = 376;
    }

    public void ReleaseShared()
    {
        _view?.Dispose(); _view = null;
        _mmf?.Dispose(); _mmf = null;
        _buf = null;
    }

    public void QueueFrame(string path, int seq)
    {
        Error = null;
        Active = true;
    }

    void PullSharedFrame()
    {
        if (Demo || !Active) return;
        try
        {
            if (_mmf == null)
            {
                _mmf = MemoryMappedFile.OpenExisting(SharedFrameName, MemoryMappedFileRights.Read);
                _view = _mmf.CreateViewAccessor(0, MaxBytes, MemoryMappedFileAccess.Read);
            }
            var seq1 = _view!.ReadInt32(0);
            if (seq1 <= 0 || (seq1 & 1) == 1 || seq1 == _loadedSeq) return;
            var w = _view.ReadInt32(4);
            var h = _view.ReadInt32(8);
            var len = _view.ReadInt32(12);
            if (w <= 0 || h <= 0 || len < w * h * 4 || len > MaxBytes - HeaderBytes) return;
            if (_buf == null || _buf.Length < len) _buf = new byte[len];
            _view.ReadArray(HeaderBytes, _buf, 0, len);
            var seq2 = _view.ReadInt32(0);
            if (seq1 != seq2) return; // torn write; pick up next tick
            _loadedSeq = seq2;
            Error = null;
            T.LivePixels("camera", _buf, w, h);
        }
        catch (FileNotFoundException) { }
        catch (Exception) { _view?.Dispose(); _view = null; _mmf?.Dispose(); _mmf = null; }
    }

    public void SetBoxes(HudBox[] boxes, double now, double seconds = 12)
    {
        Boxes = boxes;
        BoxesUntil = now + seconds;
    }

    protected override void Paint()
    {
        var t = (float)(E.Time % 1000);
        var hasErr = !string.IsNullOrEmpty(Error);
        var tag = Demo ? "DEMO" : hasErr ? "OFFLINE" : HasFrame ? "LIVE" : "STARTING";
        Head("CAMERA VISION", tag);

        const float vx = 20f, vy = 52f, vw = 428f, vh = 242f;
        var q = Show(.05f, .45f);

        // Pull latest raw BGRA8 frame directly from shared memory (zero disk I/O, zero JPEG decode).
        PullSharedFrame();

        // Recessed dark viewport backdrop.
        E.Quad(Fx.Glass, vx, vy, vw, vh, Tone.Ice, new(q, 0, .86f, 12), new(vw, vh, 1, 0), new(.06f, .45f, 0, 0), z: -1);

        var pic = T.GetLivePicture("camera");
        if (pic != null && !hasErr)
        {
            E.Quad(Fx.Image, vx + 2, vy + 2, vw - 4, vh - 4, Tone.Ice, new(q, .08f, 1, 10), new(vw - 4, vh - 4, 14, 0), tex: pic, z: -4);

            // Subtle holographic scan line sweeping down the live feed.
            var scan = (t * .30f) % 1f;
            float sy = vy + 6 + scan * (vh - 12);
            Line(vx + 8, sy, vx + vw - 8, sy, 1.3f, Accent.Al(.32f * MathF.Sin(scan * MathF.PI)), .35f, z: -8);
        }
        else
        {
            // Clean radar placeholder before the first frame arrives (or in demo/error state).
            float cx = vx + vw / 2f, cy = vy + vh / 2f;
            var hue = hasErr ? Tone.Amber : Accent;
            Arc(cx, cy, 56, 1.4f, 0, 1, hue.Al(.28f * q), 0, z: -5);
            Arc(cx, cy, 42, 2.2f, t * .22f, .28f, hue.Al(.75f * q), .45f, z: -6);
            Arc(cx, cy, 42, 2.2f, t * .22f + .5f, .28f, hue.Al(.75f * q), .45f, z: -6);
            Line(cx - 12, cy, cx + 12, cy, 1.2f, hue.Al(.55f * q), 0, z: -6);
            Line(cx, cy - 12, cx, cy + 12, 1.2f, hue.Al(.55f * q), 0, z: -6);
            var msg = hasErr ? Error! : Demo ? "Holographic camera preview" : "Opening camera…";
            Text(msg, Role.Body, 14, vx + 24, cy + 68, vw - 48, hasErr ? Tone.Amber : Tone.Mist, .1f, 2, -8, center: true);
        }

        // Corner targeting brackets around the whole viewport.
        var bracketHue = hasErr ? Tone.Amber : Accent;
        Brackets(vx + 4, vy + 4, vw - 8, vh - 8, 18, bracketHue.Al(.82f), Show(.15f, .35f), -10);

        // Live badge inside the top-left of the viewport.
        if (pic != null && !hasErr)
        {
            var pulse = .6f + .4f * MathF.Sin(t * 4.5f);
            Dot(vx + 18, vy + 18, 4f, Tone.Good.Al(pulse), .5f, z: -12);
            Text("REC · LIVE FEED", Role.Label, 11.5f, vx + 28, vy + 11, 140, Tone.Ice.Al(.92f), 0, 1, -12, hot: 0);
        }

        // Draw object targeting bounding boxes from camera_mark (0..1000 normalized).
        if (Boxes.Length > 0)
        {
            for (int i = 0; i < Boxes.Length; i++)
            {
                var b = Boxes[i];
                float bx = vx + b.X / 1000f * vw;
                float by = vy + b.Y / 1000f * vh;
                float bw = Math.Max(22, b.W / 1000f * vw);
                float bh = Math.Max(22, b.H / 1000f * vh);
                Brackets(bx, by, bw, bh, Math.Min(14, Math.Min(bw, bh) * .32f), Tone.Cyan.Al(.95f), 1, -14);
                var lb = T.Set(b.Label, Role.Label, 12, 180, 1);
                float ly = by > vy + 24 ? by - 22 : Math.Min(vy + vh - 22, by + 4);
                float lx = Math.Clamp(bx, vx + 4, vx + vw - lb.W - 22);
                E.Quad(Fx.Glass, lx, ly, lb.W + 16, 20, Tone.Ice, new(1, 0, .86f, 6), new(lb.W + 16, 20, 1, 0), z: -15);
                Text(b.Label, Role.Label, 12, lx + 8, ly + 2, 180, Tone.Ice, 0, 1, -16, hot: 0);
            }
        }

        // Status line below viewport.
        var note = hasErr ? Error! : Boxes.Length > 0 ? $"{Boxes.Length} object{(Boxes.Length == 1 ? "" : "s")} highlighted" : Status;
        Text(note, Role.Body, 13.5f, 22, 300, W - 44, hasErr ? Tone.Amber : Tone.Mist, .12f, 1, -8);

        // Quick action buttons.
        const float by_ = 326f, bh_ = 34f;
        Button("camera.lens_web", "Lens Search", 20, by_, 122, bh_, .15f, false, Accent);
        Button("camera.snapshot", "Snap", 150, by_, 82, bh_, .17f, false);
        Button("camera.screen", "Screen", 240, by_, 106, bh_, .19f, false);
        Button("camera.close", "Close", 354, by_, 94, bh_, .21f, false, Tone.Crimson);
    }
}
