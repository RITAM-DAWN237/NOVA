using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Floating holographic Study Hub dashboard shown in Deep Focus mode (matches yellow/gold Deep Focus theme).</summary>
public sealed class StudyPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "study";
    public override string Name => "Study Hub";

    public string Subject = "General Study", Goal = "Focused session", Phase = "idle", NextExam = "", QuizScore = "";
    public int TodayMinutes, SessionsDone, StreakDays, CardCount;
    public bool GuardOn = true;

    protected override float Thin => .72f;

    public override void Build()
    {
        W = 468;
        H = 342;
    }

    protected override void Paint()
    {
        var tag = Demo ? "DEMO" : Phase == "focus" ? "FOCUSING" : Phase == "break" ? "BREAK" : "STUDY HUB";
        Head("DEEP FOCUS · STUDY HUB", tag);

        float x = 20f, cw = W - 40f;

        // Top summary card: Subject + Goal + Stats.
        E.Quad(Fx.Glass, x, 50, cw, 82, Tone.Ice, new(1, 0, .74f, 11), new(cw, 82, 1, 0), new(.10f, .50f, 0, 0), z: -1);
        Line(x + 2, 58, x + 2, 124, 3, Accent.Al(.95f), .4f, z: -6);
        Text(Subject, Role.Title, 19, x + 16, 58, cw - 150, Tone.Ice, .06f, 1, -8);
        Text(Goal, Role.Body, 13.5f, x + 16, 84, cw - 150, Tone.Mist, .08f, 1, -8);
        var meta = string.Join("  ·  ", new[] { $"{TodayMinutes} min today", $"{SessionsDone} sessions", $"{StreakDays}d streak" });
        Text(meta, Role.Label, 12, x + 16, 108, cw - 30, Ink, .10f, 1, -8, hot: 0);
        if (NextExam.Length > 0)
            Text(NextExam, Role.Label, 12, x + cw - 142, 60, 128, Tone.Amber, .10f, 1, -8, right: true, hot: 0);
        if (QuizScore.Length > 0)
            Text($"Quiz {QuizScore}", Role.Label, 12, x + cw - 142, 82, 128, Tone.Good, .12f, 1, -8, right: true, hot: 0);

        // Pomodoro row.
        Text("POMODORO", Role.Label, 11.5f, x + 2, 146, 120, Tone.Faint, .12f, 1, -6, hot: 0);
        Button("study.pomo.25", "25 / 5 Focus", x, 166, 136, 36, .14f, Phase == "focus", Accent);
        Button("study.pomo.50", "50 / 10 Focus", x + 144, 166, 138, 36, .16f, false, Accent);
        Button("study.pomo.break", "5m Break", x + 290, 166, cw - 290, 36, .18f, Phase == "break", Tone.Good);

        // Study tools row.
        Text("STUDY TOOLS", Role.Label, 11.5f, x + 2, 214, 140, Tone.Faint, .18f, 1, -6, hot: 0);
        Button("study.flashcards", CardCount > 0 ? $"Flashcards ({CardCount})" : "Flashcards", x, 234, 148, 36, .20f, CardCount > 0, Accent);
        Button("study.upload", "Upload Docs", x + 156, 234, 134, 36, .22f, false);
        Button("study.note", "Pin Note", x + 298, 234, cw - 298, 36, .24f, false);

        // Bottom controls row.
        Button("study.guard", GuardOn ? "Focus Guard: ON" : "Focus Guard: OFF", x, 286, 214, 36, .26f, GuardOn, GuardOn ? Tone.Good : Tone.Amber);
        Button("study.exit", "Exit Deep Focus", x + 224, 286, cw - 224, 36, .28f, false, Tone.Crimson);
    }
}
