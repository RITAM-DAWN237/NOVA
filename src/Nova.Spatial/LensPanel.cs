using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

public sealed record LensCard(string Title, string Domain, string Snippet, string Url);

/// <summary>Floating holographic Google-Lens-style web result panel matching NOVA's frosted-glass cockpit theme.</summary>
public sealed class LensPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "lens";
    public override string Name => "Lens Search";
    public string Query = "", Mode = "info", Summary = "";
    public string? Image;
    public LensCard[] Results = [];

    protected override float Thin => .72f;

    public override void Build()
    {
        W = 468;
        float y = Image != null ? 186f : 56f;
        y += T.Set(Query.Length > 0 ? Query : "Lens Search", Role.Title, 20, W - 48, 2).H + 8;
        if (Summary.Length > 0) y += T.Set(Summary, Role.Body, 14.5f, W - 48, 4).H + 12;
        y += Math.Max(1, Math.Min(Results.Length, 4)) * 66f;
        H = Math.Clamp(y + 62f, 250f, 620f);
    }

    protected override void Paint()
    {
        var tag = string.IsNullOrWhiteSpace(Mode) ? "INFO" : Mode.ToUpperInvariant();
        Head("LENS SEARCH", Demo ? "DEMO" : tag);

        float x = 22f, y = 50f, cw = W - 44f;
        if (Image != null && File.Exists(Image) && T.Picture(Image, (int)cw, 124, .5f) is { } pic)
        {
            var q = Show(.05f, .45f);
            E.Quad(Fx.Image, x, y, cw, 124, Tone.Ice, new(q, .12f, 1, 10), new(cw, 124, 12, 0), tex: pic, z: -4);
            Brackets(x + 3, y + 3, cw - 6, 118, 14, Accent.Al(.85f), Show(.15f, .3f), -10);
            y += 136f;
        }

        y += Text(Query.Length > 0 ? Query : "Identified item", Role.Title, 20, x, y, cw, Tone.Ice, .08f, 2, -10).H + 6;
        if (Summary.Length > 0)
            y += Text(Summary, Role.Body, 14.5f, x, y, cw, Tone.Mist, .12f, 4, -8).H + 10;

        if (Results.Length == 0)
        {
            Text("Say \"what is this and search online\" while viewing an object, or click Google Lens below to paste the snapshot.", Role.Body, 13.5f, x, y + 4, cw, Tone.Faint, .16f, 3, -6);
        }
        else
        {
            for (int i = 0; i < Results.Length && i < 4; i++)
            {
                var r = Results[i];
                var hot = Hover && In(x, y, cw, 58);
                Touches.Add(new($"lens.open.{i}", x, y, cw, 58));
                var q = Show(.16f + i * .05f, .3f);
                E.Quad(Fx.Glass, x, y, cw, 58, Tone.Ice, new(q, 0, hot ? .72f : .50f, 9), new(cw, 58, 1, 0), new(hot ? .38f : .10f, hot ? .92f : .35f, 0, 0), z: hot ? -8 : -2);
                Line(x + 2, y + 8, x + 2, y + 50, 2.4f, Accent.Al(hot ? 1 : .6f), hot ? .45f : .1f, z: -9);
                Text(r.Title, Role.Label, 14, x + 12, y + 7, cw - 24, Tone.Ice, .18f + i * .05f, 1, -10);
                Text(r.Domain + (r.Snippet.Length > 0 ? " · " + r.Snippet : ""), Role.Body, 12.2f, x + 12, y + 27, cw - 24, Tone.Mist, .20f + i * .05f, 1, -10);
                y += 66f;
            }
        }

        float by = H - 48f;
        Button("camera.lens_web", "Google Lens (Paste)", x, by, 184, 34, .22f, false, Accent);
        Button("lens.copy", "Copy Text", x + 194, by, 118, 34, .24f, false);
        Button("close", "Close", x + 322, by, cw - 322, 34, .26f, false, Tone.Crimson);
    }
}
