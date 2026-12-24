using System.Globalization;
using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>A floating holographic countdown timer matching NOVA's glass cockpit theme.</summary>
public sealed class TimerPanel(Engine e, Words w) : Panel(e, w)
{
    public string Key = "", Label = "Timer";
    public DateTimeOffset EndsAt;
    public double TotalSeconds = 60, PausedRemaining;
    public bool Paused, Done;

    public override string Id => "timer." + Key;
    public override string Name => Label.Length > 0 ? Label : "Timer";
    protected override bool Live => true;
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 320;
        H = 376;
    }

    public void Apply(string label, double totalSeconds, DateTimeOffset endsAt, bool paused, double? remainingSeconds = null)
    {
        Label = string.IsNullOrWhiteSpace(label) ? "Timer" : label.Trim();
        TotalSeconds = Math.Max(1, totalSeconds);
        EndsAt = endsAt;
        Paused = paused;
        Done = false;
        PausedRemaining = paused ? Math.Max(0, remainingSeconds ?? (endsAt - DateTimeOffset.Now).TotalSeconds) : 0;
        Until = double.MaxValue;
    }

    public void MarkDone()
    {
        Done = true;
        Paused = false;
        PausedRemaining = 0;
    }

    public double RemainingNow()
    {
        if (Done) return 0;
        if (Paused) return Math.Max(0, PausedRemaining);
        return Math.Max(0, (EndsAt - DateTimeOffset.Now).TotalSeconds);
    }

    static string FormatTime(double seconds)
    {
        var whole = (long)Math.Max(0, Math.Ceiling(seconds));
        var h = whole / 3600;
        var m = (whole % 3600) / 60;
        var s = whole % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    protected override void Paint()
    {
        var rem = RemainingNow();
        var finished = Done || (!Paused && rem <= 0.001);
        var frac = finished ? 0f : (float)Math.Clamp(rem / Math.Max(1, TotalSeconds), 0, 1);
        var t = (float)(E.Time % 1000);
        var low = !finished && !Paused && (rem <= 10 || (TotalSeconds >= 20 && frac <= 0.15f));
        var critical = !finished && !Paused && rem <= 5;

        // Smooth urgency palette: cyan (or Deep Focus crimson) -> amber -> pulsing crimson when finished.
        var beat = .5f + .5f * MathF.Sin(t * (finished ? 7.5f : critical ? 6.5f : low ? 4.2f : 2.1f));
        var hue = finished
            ? Vector4.Lerp(Tone.Crimson, Tone.Amber, .25f + .45f * beat)
            : critical
                ? Vector4.Lerp(Tone.Amber, Tone.Crimson, .35f + .45f * beat)
                : low
                    ? Vector4.Lerp(Accent, Tone.Amber, .78f + .18f * beat)
                    : Paused
                        ? Vector4.Lerp(Accent, Tone.Mist, .45f)
                        : Accent;

        var rightTag = finished ? "DONE" : Paused ? "PAUSED" : EndsAt.LocalDateTime.ToString("h:mm tt", CultureInfo.InvariantCulture);
        Head(finished ? "TIMER FINISHED" : "TIMER", rightTag);

        float cx = W / 2f, cy = 160f, r = 84f;
        var q = Show(.06f, .45f);

        // Soft recessed holographic disc behind the dial.
        E.Quad(Fx.Disc, cx - 108, cy - 108, 216, 216,
            Vector4.Lerp(new(.006f, .042f, .096f, 1), new(.11f, .012f, .018f, 1), finished ? 1 : E.Crimson).Al((.52f + .10f * (finished ? beat : 0)) * q),
            new(102, 1, 0, 0), new(216, 0, 0, 0), z: -1);

        // Outer 60-tick and 12-tick instrument bezel.
        Arc(cx, cy, r + 15, 6.5f, 0, 1, hue.Al((.28f + .12f * beat) * q), 0, ticks: 60, z: -2);
        Arc(cx, cy, r + 15, 9.5f, 0, 1, Edge(Ink).Al(.62f * q), .08f, ticks: 12, z: -2);

        // Faint background track.
        Arc(cx, cy, r, 4.5f, 0, 1, hue.Al(.16f * q), 0, z: -3);

        // Subtle inner rotating scanner arcs while actively counting down.
        var spin = Paused ? 0f : t * (finished ? .28f : .075f);
        Arc(cx, cy, r - 15, 1.4f, spin, .16f, hue.Al(.45f * q), .15f, z: -3);
        Arc(cx, cy, r - 15, 1.4f, spin + .5f, .16f, hue.Al(.45f * q), .15f, z: -3);
        Arc(cx, cy, r - 15, 0.9f, 0, 1, hue.Al(.18f * q), 0, z: -2);

        if (finished)
        {
            // Pulsing full ring when time is up.
            Arc(cx, cy, r, 6.0f, 0, 1, hue.Al((.55f + .40f * beat) * q), .85f + .45f * beat, z: -6);
            E.Quad(Fx.Glow, cx - 98, cy - 98, 196, 196, hue.Al((.18f + .14f * beat) * q), z: -4);
        }
        else if (frac > 0.002f)
        {
            // Backward-draining main countdown arc + orbiting tip dot.
            var glowAmt = (low ? .75f + .35f * beat : .58f) * (Paused ? .45f : 1f);
            Arc(cx, cy, r, 5.8f, 0, frac, hue.Al((Paused ? .65f : .96f) * q), glowAmt, tail: .20f, z: -6);
            float ang = frac * MathF.Tau, tx = cx + MathF.Sin(ang) * r, ty = cy - MathF.Cos(ang) * r;
            Dot(tx, ty, Paused ? 4.0f : 4.8f, Vector4.Lerp(hue, Tone.Ice, .55f).Al(q), Paused ? .25f : .85f + .35f * beat, z: -9);
        }

        // Crisp center numeral + status word inside the dial.
        var display = finished ? "00:00" : FormatTime(rem);
        var numSize = display.Length > 5 ? 32f : 42f;
        Text(display, Role.Numeral, numSize, cx - 78, cy - (display.Length > 5 ? 20 : 26), 156,
            finished ? hue : Tone.Ice, .08f, 1, -14, center: true, hot: 0);

        var innerNote = finished ? "TIME'S UP" : Paused ? "PAUSED" : low ? "ALMOST DONE" : "REMAINING";
        Text(innerNote, Role.Label, 11.5f, cx - 70, cy + 22, 140,
            finished || low ? hue : Tone.Faint, .12f, 1, -12, center: true, hot: 0);

        // Label and end time below the dial.
        var title = string.IsNullOrWhiteSpace(Label) || Label == "Timer" ? "Countdown" : Label;
        Text(title, Role.Title, 18.5f, 24, 266, W - 48, Tone.Ice, .14f, 1, -10, center: true);
        var sub = finished
            ? $"Finished at {EndsAt.LocalDateTime.ToString("h:mm tt", CultureInfo.InvariantCulture)}"
            : Paused
                ? $"Paused · {FormatTime(rem)} left"
                : $"Ends at {EndsAt.LocalDateTime.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)}";
        Text(sub, Role.Body, 13.5f, 24, 293, W - 48, finished ? hue : Tone.Mist, .18f, 1, -8, center: true);

        // Interactive glass controls.
        const float by = 324f, bh = 34f;
        if (finished)
        {
            Button("timer.extend", "+1 min", 24, by, 116, bh, .20f, false, Accent);
            Button("close", "Dismiss", 148, by, 148, bh, .22f, true, hue);
        }
        else
        {
            Button("timer.pause", Paused ? "Resume" : "Pause", 24, by, 104, bh, .20f, Paused, Paused ? Tone.Amber : Accent);
            Button("timer.extend", "+1 min", 136, by, 68, bh, .22f, false);
            Button("timer.cancel", "Cancel", 212, by, 84, bh, .24f, false, Tone.Crimson);
        }
    }
}
