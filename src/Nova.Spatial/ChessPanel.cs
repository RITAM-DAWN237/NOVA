using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>White &amp; Platinum holographic Chess Mode dashboard (auto-opens in Chess Mode).</summary>
public sealed class ChessPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "chess";
    public override string Name => "Chess Mode";

    public string SubMode = "play";
    public bool WhiteAtBottom = true, BoardLocked, EngineReady;
    public int BoardSize, MoveCount, Depth;
    public string Opening = "Starting position", MovesText = "No moves recorded yet.";
    public string EvalText = "—", BestMove = "—";
    public float EvalScore;
    public string Note = "Say a move like “e2 to e4”, or lock the board for hands-free play.";

    protected override float Thin => .76f;

    public override void Build()
    {
        W = 496;
        H = 442;
    }

    protected override void Paint()
    {
        var white = new Vector4(1, 1, 1, 1);
        var pearl = new Vector4(.90f, .92f, .96f, 1);
        var silver = new Vector4(.74f, .78f, .84f, 1);
        var slate = new Vector4(.16f, .18f, .22f, 1);

        Head($"CHESS MODE · {SubMode.ToUpperInvariant()}", Demo ? "DEMO" : WhiteAtBottom ? "WHITE" : "BLACK");

        float x = 20f, cw = W - 40f;

        // Top board & opening card.
        E.Quad(Fx.Glass, x, 50, cw, 62, white, new(1, 0, .78f, 10), new(cw, 62, 1, 0), new(.14f, .58f, 0, 0), z: -1);
        Line(x + 2, 58, x + 2, 104, 3.2f, white, .55f, z: -6);
        var lockLabel = BoardLocked ? $"Board: LOCKED ({BoardSize}px)" : "Board: Not locked";
        Text(lockLabel, Role.Label, 12.6f, x + 14, 59, 230, BoardLocked ? white : silver, .06f, 1, -8, hot: 0);
        Text($"Side: {(WhiteAtBottom ? "White" : "Black")}  ·  {MoveCount} ply", Role.Label, 12.2f, x + cw - 190, 59, 176, pearl, .06f, 1, -8, right: true, hot: 0);
        Text(Opening, Role.Title, 14.2f, x + 14, 80, cw - 28, white, .08f, 1, -8);

        // Sub-mode toggle row.
        const float mr = 122f, mh = 30f;
        float mw = (cw - 16) / 3f;
        Button("chess.mode.play", "Play", x, mr, mw, mh, .08f, SubMode == "play", white);
        Button("chess.mode.coach", "Coach", x + mw + 8, mr, mw, mh, .10f, SubMode == "coach", white);
        Button("chess.mode.review", "Review", x + (mw + 8) * 2, mr, mw, mh, .12f, SubMode == "review", white);

        // Evaluation bar (classic White vs Black split for practice / puzzles / post-game review).
        const float ey = 162f;
        float barW = cw - 144f;
        float frac = Math.Clamp((EvalScore + 10f) / 20f, .05f, .95f);
        E.Quad(Fx.Disc, x, ey, barW, 20, slate.Al(.92f), new(3, 0, 0, 0), new(barW, 0, 0, 0), z: -1);
        E.Quad(Fx.Disc, x + 2, ey + 2, Math.Max(6, (barW - 4) * frac), 16, white.Al(.95f), new(2, 0, 0, 0), new(barW, 0, 0, 0), z: -2);
        Line(x, ey, x + barW, ey, 1f, pearl.Al(.55f), 0, z: -3);
        Line(x, ey + 20, x + barW, ey + 20, 1f, pearl.Al(.55f), 0, z: -3);
        Text($"Eval: {EvalText}  ·  Best: {BestMove}", Role.Label, 12.2f, x, ey + 23, barW, white, .12f, 1, -8, hot: 0);
        Text(EngineReady ? (Depth > 0 ? $"Stockfish d{Depth}" : "Stockfish Ready") : "Engine Optional", Role.Label, 11.4f, x + barW - 120, ey + 23, 120, silver, .12f, 1, -8, right: true, hot: 0);
        Button("chess.analyze", "Analyze", x + barW + 10, ey - 1, 134, 38, .14f, false, white);

        // Move log box.
        const float ly = 212f, lh = 128f;
        E.Quad(Fx.Glass, x, ly, cw, lh, white, new(1, 0, .82f, 10), new(cw, lh, 1, 0), new(.08f, .56f, 0, 0), z: -1);
        Brackets(x + 4, ly + 4, cw - 8, lh - 8, 12, white.Al(.88f), 1, -6);
        Text(MovesText, Role.Body, 13f, x + 14, ly + 12, cw - 28, white, .14f, 5, -8);
        Text(Note, Role.Label, 11.6f, x + 14, ly + lh - 26, cw - 28, silver, .16f, 1, -8, hot: 0);

        // Action row 1.
        const float r1 = 352f, bh = 32f;
        float w4 = (cw - 24) / 4f;
        Button("chess.lock", "Lock Board", x, r1, w4, bh, .18f, false, white);
        Button("chess.flip", "Flip Side", x + w4 + 8, r1, w4, bh, .20f, false, pearl);
        Button("chess.undo", "Undo", x + (w4 + 8) * 2, r1, w4, bh, .22f, false);
        Button("chess.reset", "Reset", x + (w4 + 8) * 3, r1, w4, bh, .24f, false);

        // Action row 2.
        const float r2 = 392f;
        Button("chess.copy_pgn", "Copy PGN", x, r2, 148, bh, .26f, false, white);
        Button("chess.upload", "Review PGN", x + 156, r2, 148, bh, .28f, false, pearl);
        Button("chess.exit", "Exit Chess", x + 312, r2, cw - 312, bh, .30f, false, silver);
    }
}
