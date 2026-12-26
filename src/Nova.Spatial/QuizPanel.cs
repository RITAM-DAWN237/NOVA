using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Floating holographic Quiz panel supporting both MCQ (with options) and open-ended (no options) modes + live Results view.</summary>
public sealed class QuizPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "quiz";
    public override string Name => "Quiz";

    public string Topic = "Quiz", Prompt = "", Answer = "", Explanation = "", UserAnswer = "";
    public string[] Options = [], WeakTopics = [];
    public bool?[] Marks = [];
    public int Count, Index, RunCorrect, RunTotal;
    public bool WithOptions = true, HasOptions, Revealed, Finished;
    public bool? Correct;

    protected override float Thin => .72f;

    public override void Build()
    {
        W = 492;
        if (Finished) { H = 376; return; }
        var baseH = WithOptions && HasOptions ? 430f : 332f;
        H = baseH;
    }

    static bool SameAnswer(string opt, string ans, int idx)
    {
        var o = opt.Trim();
        var a = ans.Trim();
        if (o.Equals(a, StringComparison.OrdinalIgnoreCase)) return true;
        return a.Length == 1 && char.ToUpperInvariant(a[0]) == (char)('A' + idx);
    }

    protected override void Paint()
    {
        if (Finished)
        {
            PaintResults();
            return;
        }

        var modeTag = WithOptions && HasOptions ? "MCQ" : "OPEN";
        var tag = Demo ? "DEMO" : Count > 0 ? $"Q {Index + 1}/{Count} · {modeTag}" : "EMPTY";
        Head($"QUIZ · {Topic.ToUpperInvariant()}", tag);

        float x = 22f, cw = W - 44f;

        if (Count == 0)
        {
            Text("No active quiz yet.\nSay: “Quiz me on DSA with options”\nor “Quiz me on Laplace without options”.", Role.Body, 15, x + 20, 120, cw - 40, Tone.Mist, .06f, 4, -8, center: true);
            Button("quiz.close", "Close", x + 150, H - 52, 148, 34, .12f, false, Tone.Crimson);
            return;
        }

        // Progress strip + running score.
        float prog = (float)(Index + 1) / Math.Max(1, Count);
        Line(x, 50, x + cw - 92, 50, 3, Accent.Al(.22f), 0, z: -3);
        Line(x, 50, x + (cw - 92) * prog, 50, 3, Accent.Al(.92f), .3f, z: -5);
        Text($"Score {RunCorrect}/{RunTotal}", Role.Label, 12, x + cw - 86, 42, 86, Ink, .04f, 1, -6, right: true, hot: 0);

        // Question box.
        E.Quad(Fx.Glass, x, 62, cw, 78, Tone.Ice, new(1, 0, .78f, 11), new(cw, 78, 1, 0), new(.10f, .52f, 0, 0), z: -1);
        Line(x + 2, 70, x + 2, 132, 2.8f, Accent.Al(.9f), .35f, z: -6);
        Text(Prompt, Role.Title, 16.5f, x + 14, 72, cw - 28, Tone.Ice, .06f, 3, -8);

        float y = 152f;
        if (WithOptions && HasOptions)
        {
            for (int i = 0; i < Math.Min(Options.Length, 4); i++)
            {
                var opt = Options[i];
                var letter = (char)('A' + i);
                var isRight = Revealed && SameAnswer(opt, Answer, i);
                var isPickedWrong = Revealed && Correct == false && (UserAnswer.Equals(opt, StringComparison.OrdinalIgnoreCase) || UserAnswer.Equals(letter.ToString(), StringComparison.OrdinalIgnoreCase));
                var tone = isRight ? Tone.Good : isPickedWrong ? Tone.Crimson : (Vector4?)null;
                var hot = !Revealed && Hover && In(x, y, cw, 38);
                if (!Revealed) Touches.Add(new($"quiz.opt.{i}", x, y, cw, 38));
                E.Quad(Fx.Glass, x, y, cw, 38, Tone.Ice, new(1, 0, isRight || isPickedWrong || hot ? .76f : .52f, 8), new(cw, 38, 1, 0), new(isRight ? .34f : isPickedWrong ? .34f : hot ? .28f : .10f, isRight || isPickedWrong || hot ? .92f : .38f, 0, 0), z: hot ? -8 : -2);
                if (tone is { } tn) Line(x + 2, y + 6, x + 2, y + 32, 2.8f, tn, .45f, z: -9);
                Text($"{letter}.  {opt}", Role.Body, 14.5f, x + 14, y + 9, cw - 28, isRight ? Tone.Good : isPickedWrong ? Tone.Crimson : Tone.Ice, .08f + i * .03f, 1, -10);
                y += 45f;
            }
            if (Revealed)
            {
                var msg = Correct == true ? $"Correct! {Explanation}" : $"Answer: {Answer}. {Explanation}";
                Text(msg.Trim(), Role.Body, 12.8f, x + 2, y + 2, cw - 4, Correct == true ? Tone.Good : Tone.Amber, .06f, 2, -8);
            }
        }
        else
        {
            // Open-ended (no options) mode.
            if (!Revealed)
            {
                Text("Answer out loud by voice, or reveal the answer below.", Role.Body, 14.5f, x + 12, y + 18, cw - 24, Tone.Mist, .06f, 2, -6, center: true);
                Button("quiz.reveal", "Show Answer", x + 110, y + 62, 228, 36, .10f, true, Accent);
            }
            else
            {
                var ansHue = Correct == true ? Tone.Good : Correct == false ? Tone.Amber : Accent;
                E.Quad(Fx.Glass, x, y, cw, 68, Tone.Ice, new(1, 0, .74f, 10), new(cw, 68, 1, 0), new(.12f, .50f, 0, 0), z: -1);
                Line(x + 2, y + 8, x + 2, y + 60, 2.8f, ansHue, .4f, z: -6);
                Text($"Answer: {Answer}", Role.Label, 14, x + 14, y + 10, cw - 28, ansHue, .06f, 1, -8);
                if (Explanation.Length > 0) Text(Explanation, Role.Body, 12.5f, x + 14, y + 34, cw - 28, Tone.Mist, .08f, 2, -8);
                if (Correct == null)
                {
                    Button("quiz.missed", "Missed", x, y + 78, 218, 32, .10f, false, Tone.Amber);
                    Button("quiz.got", "Got It", x + 228, y + 78, cw - 228, 32, .12f, true, Tone.Good);
                }
            }
        }

        // Bottom controls.
        float by = H - 48f;
        if (HasOptions)
            Button("quiz.toggle", WithOptions ? "Hide Options" : "Show Options", x, by, 142, 34, .16f, false);
        var nextLabel = Index + 1 < Count ? "Next Question" : "See Results";
        Button("quiz.next", nextLabel, HasOptions ? x + 152 : x, by, HasOptions ? 186 : 300, 34, .18f, Revealed, Accent);
        Button("quiz.close", "Close", HasOptions ? x + 348 : x + 310, by, HasOptions ? cw - 348 : cw - 310, 34, .20f, false, Tone.Crimson);
    }

    void PaintResults()
    {
        Head($"QUIZ RESULTS · {Topic.ToUpperInvariant()}", Demo ? "DEMO" : "DONE");
        float x = 22f, cw = W - 44f;
        int total = Math.Max(1, Count);
        float frac = Math.Clamp((float)RunCorrect / total, 0, 1);
        int pct = (int)Math.Round(frac * 100);
        var hue = pct >= 80 ? Tone.Good : pct >= 50 ? Tone.Amber : Tone.Crimson;
        var badge = pct >= 80 ? "EXCELLENT" : pct >= 50 ? "SOLID PROGRESS" : "NEEDS REVIEW";

        // Score ring.
        float cx = W / 2f, cy = 132f, r = 56f;
        Arc(cx, cy, r, 6, 0, 1, hue.Al(.18f), 0, z: -2);
        Arc(cx, cy, r + 9, 4, 0, 1, hue.Al(.25f), 0, ticks: 24, z: -2);
        if (frac > 0.005f) Arc(cx, cy, r, 6, 0, frac, hue.Al(.95f), .65f, tail: .18f, z: -5);
        Text($"{pct}%", Role.Numeral, 28, cx - 50, cy - 20, 100, Tone.Ice, .06f, 1, -8, center: true, hot: 0);
        Text($"{RunCorrect} / {Count}", Role.Label, 13, cx - 50, cy + 12, 100, hue, .08f, 1, -8, center: true, hot: 0);
        Text(badge, Role.Title, 17, x, 204, cw, hue, .10f, 1, -8, center: true);

        // Per-question ✓ / ✗ strip.
        if (Marks.Length > 0)
        {
            var pills = string.Join("   ", Marks.Select((m, i) => $"{i + 1}:{(m == true ? "✓" : m == false ? "✗" : "·")}"));
            Text(pills, Role.Label, 13, x, 234, cw, Tone.Mist, .12f, 2, -6, center: true, hot: 0);
        }

        // Weak topics summary.
        var weakText = WeakTopics.Length > 0
            ? $"Revise next: {string.Join(", ", WeakTopics)}"
            : RunCorrect == Count && Count > 0 ? "Perfect score — zero weak topics!" : "Keep practicing to lock it in.";
        Text(weakText, Role.Body, 13.5f, x, 274, cw, WeakTopics.Length > 0 ? Tone.Amber : Tone.Good, .14f, 2, -6, center: true);

        float by = H - 50f;
        Button("quiz.retry", "Retry Quiz", x, by, 146, 36, .16f, true, Accent);
        if (HasOptions)
            Button("quiz.toggle", WithOptions ? "Retry Open" : "Retry MCQ", x + 156, by, 150, 36, .18f, false);
        Button("quiz.close", "Done", HasOptions ? x + 316 : x + 156, by, HasOptions ? cw - 316 : cw - 156, 36, .20f, false, Tone.Good);
    }
}
