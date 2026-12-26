using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Compact floating holographic Media &amp; Quick-Settings Deck matching NOVA's glass cockpit theme.</summary>
public sealed class DeckPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "deck";
    public override string Name => "Media & Controls";

    public string Track = "Nothing playing", Artist = "", AppName = "";
    public bool Playing, HasMedia, Muted, DarkMode = true, HasBattery, Charging, Cyber;
    public int Volume = 50, Brightness = -1, Battery = -1, Humour = 50;

    Spring _volSpring = new(.5f, 12, .9f);
    protected override bool Live => Playing || !_volSpring.Still;
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 472;
        H = 356;
        _volSpring.Jump(Math.Clamp(Volume / 100f, 0, 1));
    }

    protected override void Paint()
    {
        var t = (float)(E.Time % 1000);
        _volSpring.To = Muted ? 0 : Math.Clamp(Volume / 100f, 0, 1);
        _volSpring.Step(.016f);

        var batTag = HasBattery ? $"{(Charging ? "⚡ " : "")}{Battery}%" : "AC POWER";
        Head("MEDIA & CONTROLS", Demo ? "DEMO" : batTag);

        float x = 20f, cw = W - 40f;

        // ---- Top card: Now Playing ----
        E.Quad(Fx.Glass, x, 50, cw, 68, Tone.Ice, new(1, 0, .72f, 10), new(cw, 68, 1, 0), new(.10f, .46f, 0, 0), z: -1);
        var playHue = Playing ? Accent : Tone.Mist;
        Dot(x + 18, 84, 5, playHue.Al(Playing ? .65f + .35f * MathF.Sin(t * 4.5f) : .45f), Playing ? .55f : 0, z: -6);
        Text(Track.Length > 0 ? Track : "Nothing playing", Role.Title, 16, x + 32, 62, cw - 208, Tone.Ice, .06f, 1, -8);
        var sub = string.Join(" · ", new[] { Artist, AppName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Text(sub.Length > 0 ? sub : HasMedia ? "Paused" : "No active player", Role.Body, 12.5f, x + 32, 87, cw - 208, Tone.Mist, .08f, 1, -8);

        Button("deck.media.prev", "Prev", x + cw - 166, 66, 48, 36, .10f, false);
        Button("deck.media.toggle", Playing ? "Pause" : "Play", x + cw - 112, 66, 56, 36, .12f, Playing, Accent);
        Button("deck.media.next", "Next", x + cw - 50, 66, 44, 36, .14f, false);

        // ---- Middle row: Volume Arc (left) + Brightness & Battery (right) ----
        float vcx = x + 68f, vcy = 172f, vr = 36f;
        var volHue = Muted ? Tone.Amber : Accent;
        Arc(vcx, vcy, vr + 6, 4.5f, 0, 1, volHue.Al(.22f), 0, ticks: 24, z: -2);
        Arc(vcx, vcy, vr, 4.5f, 0, 1, volHue.Al(.15f), 0, z: -3);
        if (_volSpring.V > .005f)
            Arc(vcx, vcy, vr, 4.5f, 0, _volSpring.V, volHue.Al(.95f), .5f, tail: .15f, z: -5);
        Text(Muted ? "MUTE" : $"{Volume}%", Role.Numeral, Muted ? 13f : 16f, vcx - 32, vcy - 11, 64, Muted ? Tone.Amber : Tone.Ice, .12f, 1, -8, center: true, hot: 0);

        Button("deck.vol.down", "−", x + 122, 146, 36, 30, .14f, false);
        Button("deck.vol.up", "+", x + 164, 146, 36, 30, .16f, false);
        Button("deck.vol.mute", Muted ? "Unmute" : "Mute", x + 122, 182, 78, 28, .18f, Muted, Muted ? Tone.Amber : Accent);

        // Vertical hairline divider.
        Line(x + 216, 134, x + 216, 210, 1, Accent.Al(.28f), 0, z: -4);

        // Brightness controls on the right.
        var brText = Brightness >= 0 ? $"Brightness  {Brightness}%" : "Brightness  N/A";
        Text(brText, Role.Label, 13, x + 232, 136, 196, Tone.Ice, .14f, 1, -6, hot: 0);
        Button("deck.bright.down", "Dim −", x + 232, 160, 92, 30, .16f, false);
        Button("deck.bright.up", "Bright +", x + 332, 160, 98, 30, .18f, false);
        if (Brightness >= 0)
        {
            float bx0 = x + 232, bw = 198, by_ = 200;
            Line(bx0, by_, bx0 + bw, by_, 3.5f, Accent.Al(.20f), 0, z: -3);
            Line(bx0, by_, bx0 + bw * Math.Clamp(Brightness / 100f, 0, 1), by_, 3.5f, Accent.Al(.9f), .35f, z: -5);
        }

        // ---- Bottom row: Quick Settings Toggles ----
        const float qy = 228f, qh = 34f;
        Button("deck.open.wifi", "Wi-Fi", x, qy, 98, qh, .20f, false);
        Button("deck.open.bluetooth", "Bluetooth", x + 106, qy, 114, qh, .22f, false);
        Button("deck.dark.toggle", DarkMode ? "Dark: ON" : "Light: ON", x + 228, qy, 114, qh, .24f, DarkMode, Accent);
        Button("deck.open.sound", "Audio", x + 350, qy, cw - 350, qh, .26f, false);

        // ---- Humour dial (TARS / JARVIS style) ----
        const float hy = 274f;
        Text($"Humour  {Humour}%", Role.Label, 13, x + 2, hy + 5, 118, Humour > 0 ? Tone.Ice : Tone.Mist, .26f, 1, -6, hot: 0);
        float hx0 = x + 124, hw = 198;
        Line(hx0, hy + 14, hx0 + hw, hy + 14, 3.5f, Accent.Al(.20f), 0, z: -3);
        if (Humour > 0) Line(hx0, hy + 14, hx0 + hw * Math.Clamp(Humour / 100f, 0, 1), hy + 14, 3.5f, (Humour >= 85 ? Tone.Amber : Accent).Al(.95f), .35f, z: -5);
        Button("deck.humour.down", "−", x + 334, hy, 44, 28, .28f, false);
        Button("deck.humour.up", "+", x + 386, hy, 46, 28, .30f, false);

        // ---- Mode row: Cyber Mode (Red theme) vs Normal Mode ----
        const float my = 312f;
        Button("deck.cyber", Cyber ? "Cyber Mode: ON" : "Cyber Mode", x, my, 240, 32, .30f, Cyber, Tone.Crimson);
        Button("deck.normal", "Normal Mode", x + 250, my, cw - 250, 32, .32f, !Cyber, Tone.Cyan);
    }
}
