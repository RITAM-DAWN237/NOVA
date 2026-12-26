using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Floating holographic Bluetooth / Phone Link call confirmation card matching NOVA's glass cockpit theme.</summary>
public sealed class CallPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "call";
    public override string Name => "Phone Call";
    public string Contact = "Unknown", Number = "", Status = "Confirm to dial via Bluetooth / Phone Link";
    public string State = "ready"; // ready | dialing | missing | error
    public bool CanDial => Number.Length >= 3 && State is "ready" or "error";

    protected override bool Live => State is "ready" or "dialing";
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 392;
        H = 266;
    }

    protected override void Paint()
    {
        var t = (float)(E.Time % 1000);
        var beat = .5f + .5f * MathF.Sin(t * (State == "dialing" ? 6.5f : 2.6f));
        var hue = State switch
        {
            "dialing" => Tone.Good,
            "missing" or "error" => Tone.Amber,
            _ => Accent,
        };
        var tag = Demo ? "DEMO" : State switch
        {
            "dialing" => "DIALING",
            "missing" => "NO NUMBER",
            "error" => "CHECK LINK",
            _ => "CONFIRM",
        };
        Head("PHONE CALL", tag);

        // Pulsing phone icon badge on the left.
        float cx = 56f, cy = 114f;
        E.Quad(Fx.Disc, cx - 32, cy - 32, 64, 64, hue.Al((.14f + .08f * beat)), new(29, 1, 0, 0), new(64, 0, 0, 0), z: -2);
        Arc(cx, cy, 30, 1.8f, 0, 1, hue.Al(.45f + .25f * beat), .25f, z: -3);
        Arc(cx, cy, 36, 2.4f, t * (State == "dialing" ? .32f : .08f), .24f, hue.Al(.85f), .5f, z: -4);
        Text("\uE717", Role.Icon, 24, cx - 22, cy - 13, 44, State == "dialing" ? Tone.Good : Tone.Ice, .06f, 1, -8, center: true, hot: 0);

        // Contact name and formatted number.
        Text(Contact.Length > 0 ? Contact : "Phone Call", Role.Title, 21, 106, 82, W - 126, Tone.Ice, .08f, 1, -8);
        var numShow = Number.Length > 0 ? Number : "No saved phone number";
        Text(numShow, Number.Length > 0 ? Role.Numeral : Role.Body, Number.Length > 0 ? 19 : 14, 106, 114, W - 126, Number.Length > 0 ? Ink : Tone.Amber, .12f, 1, -8);

        // Status subtitle.
        Text(Status, Role.Body, 13.5f, 24, 166, W - 48, State is "missing" or "error" ? Tone.Amber : Tone.Mist, .16f, 2, -6);

        // Interactive glass buttons.
        const float by = 212f, bh = 36f;
        if (State == "dialing")
        {
            Button("call.open_app", "Phone Link", 22, by, 140, bh, .18f, true, Tone.Good);
            Button("call.whatsapp", "WhatsApp", 170, by, 110, bh, .20f, false);
            Button("call.cancel", "Dismiss", 288, by, 82, bh, .22f, false);
        }
        else if (CanDial)
        {
            Button("call.confirm", "Call", 22, by, 82, bh, .18f, true, Tone.Good);
            Button("call.whatsapp", "WhatsApp", 112, by, 98, bh, .20f, false, Accent);
            Button("call.open_app", "Phone Link", 218, by, 88, bh, .22f, false);
            Button("call.cancel", "Cancel", 314, by, 56, bh, .24f, false, Tone.Crimson);
        }
        else
        {
            Button("call.open_app", "Phone Link", 22, by, 168, bh, .18f, false, Accent);
            Button("call.cancel", "Close", 198, by, 172, bh, .20f, false, Tone.Crimson);
        }
    }
}
