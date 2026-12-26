using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Compact draggable holographic sticky note for formulas, key points, and cheat sheets.</summary>
public sealed class NotePanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "note";
    public override string Name => "Study Note";

    public string Title = "Study Note", Body = "";
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 340;
        var bh = Math.Clamp(T.Set(Body.Length > 0 ? Body : " ", Role.Body, 14.5f, W - 48, 12).H + 16, 76, 220);
        H = 114 + bh;
    }

    protected override void Paint()
    {
        Head(Title.ToUpperInvariant(), Demo ? "DEMO" : "PINNED");
        float x = 20f, cw = W - 40f;
        var bh = H - 108f;
        E.Quad(Fx.Glass, x, 50, cw, bh, Tone.Ice, new(1, 0, .74f, 10), new(cw, bh, 1, 0), new(.10f, .50f, 0, 0), z: -1);
        Line(x + 2, 58, x + 2, 50 + bh - 8, 2.8f, Accent.Al(.92f), .38f, z: -6);
        Text(Body, Role.Body, 14.5f, x + 14, 60, cw - 28, Tone.Ice, .06f, 12, -8);

        var by = H - 46f;
        Button("note.copy", "Copy", x, by, 144, 32, .12f, false, Accent);
        Button("note.close", "Unpin", x + 154, by, cw - 154, 32, .14f, false, Tone.Crimson);
    }
}
