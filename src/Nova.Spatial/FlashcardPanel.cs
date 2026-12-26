using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Floating holographic spaced-repetition Flashcard deck matching the Deep Focus Study Hub theme.</summary>
public sealed class FlashcardPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "flashcards";
    public override string Name => "Flashcards";

    public string Topic = "Study", Front = "", Back = "";
    public int Count, Index, Hits, Misses;
    public bool Flipped;

    protected override float Thin => .72f;

    public override void Build()
    {
        W = 448;
        H = 316;
    }

    protected override void Paint()
    {
        var tag = Demo ? "DEMO" : Count > 0 ? $"{Index + 1} / {Count}" : "EMPTY";
        Head($"FLASHCARDS · {Topic.ToUpperInvariant()}", tag);

        float x = 20f, cw = W - 40f, cy = 54f, ch = 178f;
        var sideHue = Flipped ? Tone.Good : Accent;
        E.Quad(Fx.Glass, x, cy, cw, ch, Tone.Ice, new(1, 0, .82f, 12), new(cw, ch, 1, 0), new(Flipped ? .14f : .10f, .54f, 0, 0), z: -1);
        Brackets(x + 6, cy + 6, cw - 12, ch - 12, 16, sideHue.Al(.85f), 1, -6);

        if (Count == 0)
        {
            Text("No flashcards loaded yet.\nDrop notes into Upload or say:\n“Make 5 flashcards on DBMS normalization.”", Role.Body, 15, x + 26, cy + 52, cw - 52, Tone.Mist, .08f, 4, -8, center: true);
        }
        else
        {
            Text(Flipped ? "ANSWER" : "QUESTION", Role.Label, 12, x + 20, cy + 16, 140, sideHue, .04f, 1, -8, hot: 0);
            Text($"✓ {Hits}   ✗ {Misses}", Role.Label, 12, x + cw - 120, cy + 16, 100, Tone.Faint, .04f, 1, -8, right: true, hot: 0);
            var text = Flipped ? Back : Front;
            Text(text, Flipped ? Role.Body : Role.Title, Flipped ? 16 : 19, x + 24, cy + 48, cw - 48, Tone.Ice, .06f, 5, -8, center: true);
            Text(Flipped ? "Did you recall it?" : "Click Flip to check your answer", Role.Body, 12, x + 20, cy + ch - 28, cw - 40, Tone.Faint, .08f, 1, -6, center: true);
        }

        const float by = 250f, bh = 36f;
        if (Count > 0 && Flipped)
        {
            Button("fc.again", "Again", x, by, 126, bh, .12f, false, Tone.Amber);
            Button("fc.got", "Got It", x + 136, by, 154, bh, .14f, true, Tone.Good);
            Button("fc.flip", "Front", x + 300, by, cw - 300, bh, .16f, false);
        }
        else
        {
            Button("fc.prev", "Prev", x, by, 96, bh, .12f, false);
            Button("fc.flip", "Flip Card", x + 106, by, 196, bh, .14f, Count > 0, Accent);
            Button("fc.next", "Next", x + 312, by, cw - 312, bh, .16f, false);
        }
    }
}
