using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Hands;

namespace Nova.Service;

/// <summary>
/// Chess Mode state, opening book, PGN builder, spoken-move helper, and optional local Stockfish UCI bridge
/// for hands-free play, puzzles, vs-bot practice, and post-game analysis.
/// </summary>
public sealed partial class ChessKit
{
    readonly Kernel k;
    public ChessKit(Kernel kernel)
    {
        k = kernel;
        LoadState();
    }

    static readonly (string Line, string Name)[] Openings =
    [
        ("e2e4 e7e5 g1f3 b8c6 f1c4 f8c5", "Italian Game · Giuoco Piano"),
        ("e2e4 e7e5 g1f3 b8c6 f1c4 g8f6", "Italian Game · Two Knights"),
        ("e2e4 e7e5 g1f3 b8c6 f1c4", "Italian Game"),
        ("e4 e5 Nf3 Nc6 Bc4 Bc5", "Italian Game · Giuoco Piano"),
        ("e4 e5 Nf3 Nc6 Bc4 Nf6", "Italian Game · Two Knights"),
        ("e4 e5 Nf3 Nc6 Bc4", "Italian Game"),
        ("e2e4 e7e5 g1f3 b8c6 f1b5 a7a6", "Ruy Lopez · Morphy Defense"),
        ("e2e4 e7e5 g1f3 b8c6 f1b5", "Ruy Lopez"),
        ("e4 e5 Nf3 Nc6 Bb5 a6", "Ruy Lopez · Morphy Defense"),
        ("e4 e5 Nf3 Nc6 Bb5", "Ruy Lopez"),
        ("e2e4 e7e5 g1f3 b8c6 d2d4", "Scotch Game"),
        ("e4 e5 Nf3 Nc6 d4", "Scotch Game"),
        ("e2e4 e7e5 g1f3 g8f6", "Petrov's Defense"),
        ("e4 e5 Nf3 Nf6", "Petrov's Defense"),
        ("e2e4 e7e5 g1f3 d7d6", "Philidor Defense"),
        ("e4 e5 Nf3 d6", "Philidor Defense"),
        ("e2e4 e7e5 f2f4", "King's Gambit"),
        ("e4 e5 f4", "King's Gambit"),
        ("e2e4 c7c5 g1f3 d7d6 d2d4", "Sicilian Defense · Open"),
        ("e4 c5 Nf3 d6 d4", "Sicilian Defense · Open"),
        ("e2e4 c7c5", "Sicilian Defense"),
        ("e4 c5", "Sicilian Defense"),
        ("e2e4 e7e6", "French Defense"),
        ("e4 e6", "French Defense"),
        ("e2e4 c7c6", "Caro-Kann Defense"),
        ("e4 c6", "Caro-Kann Defense"),
        ("e2e4 d7d5", "Scandinavian Defense"),
        ("e4 d5", "Scandinavian Defense"),
        ("e2e4 d7d6", "Pirc Defense"),
        ("e4 d6", "Pirc Defense"),
        ("d2d4 d7d5 c2c4 e7e6", "Queen's Gambit Declined"),
        ("d4 d5 c4 e6", "Queen's Gambit Declined"),
        ("d2d4 d7d5 c2c4 d5c4", "Queen's Gambit Accepted"),
        ("d4 d5 c4 dxc4", "Queen's Gambit Accepted"),
        ("d2d4 d7d5 c2c4 c7c6", "Slav Defense"),
        ("d4 d5 c4 c6", "Slav Defense"),
        ("d2d4 d7d5 c2c4", "Queen's Gambit"),
        ("d4 d5 c4", "Queen's Gambit"),
        ("d2d4 d7d5 c1f4", "London System"),
        ("d4 d5 Bf4", "London System"),
        ("d2d4 g8f6 c2c4 g7g6", "King's Indian Defense"),
        ("d4 Nf6 c4 g6", "King's Indian Defense"),
        ("d2d4 g8f6 c2c4 e7e6", "Nimzo / Queen's Indian Setup"),
        ("d4 Nf6 c4 e6", "Nimzo / Queen's Indian Setup"),
        ("d2d4 g8f6 c1f4", "London System"),
        ("d4 Nf6 Bf4", "London System"),
        ("c2c4", "English Opening"),
        ("c4", "English Opening"),
        ("g1f3", "Réti Opening"),
        ("Nf3", "Réti Opening"),
        ("e2e4 e7e5", "King's Pawn Opening"),
        ("e4 e5", "King's Pawn Opening"),
        ("d2d4 d7d5", "Queen's Pawn Opening"),
        ("d4 d5", "Queen's Pawn Opening"),
        ("e2e4", "King's Pawn Game"),
        ("e4", "King's Pawn Game"),
        ("d2d4", "Queen's Pawn Game"),
        ("d4", "Queen's Pawn Game"),
    ];

    readonly Lock _gate = new();
    readonly List<string> _moves = [];
    DateTime _lastMoveAt;
    string _lastMove = "";

    void LoadState()
    {
        try
        {
            var rawMoves = k.Settings.Get("chess.moves");
            if (!string.IsNullOrWhiteSpace(rawMoves))
            {
                foreach (var mv in rawMoves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    _moves.Add(mv);
                Opening = DetectOpening(_moves);
            }
            if (k.Settings.Get("chess.side") is "black") WhiteAtBottom = false;
            if (k.Settings.Get("chess.submode") is "coach" or "review" or "play" && k.Settings.Get("chess.submode") is { } sm) SubMode = sm;
        }
        catch { }
    }

    void SaveState()
    {
        try
        {
            k.Settings.Set("chess.moves", string.Join(' ', _moves), Origin.Owner);
            k.Settings.Set("chess.side", WhiteAtBottom ? "white" : "black", Origin.Owner);
            k.Settings.Set("chess.submode", SubMode, Origin.Owner);
        }
        catch { }
    }

    public string SubMode { get; private set; } = "play"; // play | coach | review
    public bool WhiteAtBottom { get; private set; } = true;
    public ChessBoard? LockedBoard { get; private set; }
    public string Opening { get; private set; } = "Starting position";
    public string EvalText { get; private set; } = "—";
    public double EvalScore { get; private set; } // clamped -10..+10 for bar
    public string BestMove { get; private set; } = "—";
    public int Depth { get; private set; }
    public string Note { get; private set; } = "Say a move like “e2 to e4”, or lock the board for hands-free play.";

    public string? FindStockfish()
    {
        var configured = k.Settings.Get("chess.stockfish");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        var local = Path.Combine(Paths.Data, "engines", "stockfish.exe");
        if (File.Exists(local)) return local;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "stockfish.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public bool EngineAvailable => FindStockfish() != null;

    public bool SetEnginePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        if (!File.Exists(full) || !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        k.Settings.Set("chess.stockfish", full, Origin.Owner);
        lock (_gate) Note = $"Stockfish linked: {Path.GetFileName(full)}";
        BroadcastState();
        return true;
    }

    public void SetSubMode(string mode)
    {
        var m = mode.Trim().ToLowerInvariant() switch
        {
            "coach" => "coach",
            "review" or "analyze" or "analysis" => "review",
            _ => "play",
        };
        lock (_gate)
        {
            SubMode = m;
            Note = m switch
            {
                "coach" => "Coach mode — ask about openings, plans, pins, or puzzles.",
                "review" => EngineAvailable ? "Review mode — click Analyze or drop a PGN to review." : "Review mode — link local stockfish.exe for evals, or drop a PGN.",
                _ => "Play mode — say moves naturally or lock the board.",
            };
            SaveState();
        }
        BroadcastState();
    }

    public void FlipSide()
    {
        lock (_gate)
        {
            WhiteAtBottom = !WhiteAtBottom;
            if (LockedBoard != null) LockedBoard = LockedBoard with { WhiteAtBottom = WhiteAtBottom };
            Note = WhiteAtBottom ? "Board side set: White at bottom." : "Board side set: Black at bottom.";
            SaveState();
        }
        BroadcastState();
    }

    public void SetSide(bool whiteAtBottom)
    {
        lock (_gate)
        {
            WhiteAtBottom = whiteAtBottom;
            if (LockedBoard != null) LockedBoard = LockedBoard with { WhiteAtBottom = whiteAtBottom };
            SaveState();
        }
        BroadcastState();
    }

    public void SetBoard(ChessBoard? board)
    {
        lock (_gate)
        {
            LockedBoard = board;
            if (board != null)
            {
                WhiteAtBottom = board.WhiteAtBottom;
                Note = $"Board locked ({board.Size}×{board.Size}, {(board.WhiteAtBottom ? "White" : "Black")} at bottom).";
            }
            else
            {
                Note = "Couldn't detect an 8×8 board. Bring Chess.com/Lichess to the front and retry.";
            }
        }
        BroadcastState();
    }

    public bool RecordMove(string move)
    {
        var clean = move.Trim().Replace(" ", "");
        if (clean.Length < 2) return false;
        // Preserve SAN case (Nf3, Bc4, O-O); lowercase pure coordinate moves like e2e4.
        if (Regex.IsMatch(clean, @"^[a-h][1-8]-?[a-h][1-8][qrbn]?$", RegexOptions.IgnoreCase))
            clean = clean.Replace("-", "").ToLowerInvariant();
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (clean == _lastMove && (now - _lastMoveAt).TotalSeconds < 6)
                return false;
            _lastMove = clean;
            _lastMoveAt = now;
            _moves.Add(clean);
            Opening = DetectOpening(_moves);
            Note = $"Recorded {clean} ({_moves.Count} ply).";
            SaveState();
        }
        BroadcastState();
        return true;
    }

    public bool SyncMoves(IReadOnlyList<string> moves)
    {
        if (moves.Count == 0) return false;
        lock (_gate)
        {
            if (_moves.SequenceEqual(moves)) return false;
            _moves.Clear();
            _moves.AddRange(moves);
            _lastMove = moves[^1];
            _lastMoveAt = DateTime.UtcNow;
            Opening = DetectOpening(_moves);
            Note = $"Synced {_moves.Count} ply from board ({Opening}).";
            SaveState();
        }
        BroadcastState();
        return true;
    }

    public string SummaryForVoice()
    {
        lock (_gate)
        {
            if (_moves.Count == 0) return $"Opening: {Opening}. No moves recorded yet.";
            var last = string.Join(", ", _moves.TakeLast(4));
            return $"Moves ({_moves.Count} ply): {MoveLogText()} | Opening: {Opening} | Recent: {last} | Side: {(WhiteAtBottom ? "White" : "Black")}.";
        }
    }

    public string? UndoMove()
    {
        string? removed = null;
        lock (_gate)
        {
            if (_moves.Count > 0)
            {
                removed = _moves[^1];
                _moves.RemoveAt(_moves.Count - 1);
                _lastMove = _moves.Count > 0 ? _moves[^1] : "";
                Opening = DetectOpening(_moves);
                Note = $"Undid {removed}.";
                SaveState();
            }
            else Note = "No moves to undo.";
        }
        BroadcastState();
        return removed;
    }

    public void ResetGame()
    {
        lock (_gate)
        {
            _moves.Clear();
            _lastMove = "";
            _lastMoveAt = default;
            Opening = "Starting position";
            EvalText = "—";
            EvalScore = 0;
            BestMove = "—";
            Depth = 0;
            Note = "Game log cleared.";
            SaveState();
        }
        BroadcastState();
    }

    public void SetNote(string text)
    {
        lock (_gate) Note = text.Length > 200 ? text[..197] + "…" : text;
        BroadcastState();
    }

    public List<string> MovesSnapshot() { lock (_gate) return [.. _moves]; }

    public static string DetectOpening(IReadOnlyList<string> uciMoves)
    {
        if (uciMoves.Count == 0) return "Starting position";
        var joined = string.Join(' ', uciMoves);
        foreach (var (line, name) in Openings)
            if (joined == line || joined.StartsWith(line + " ", StringComparison.Ordinal))
                return name;
        return "Custom / Middlegame";
    }

    public string BuildPgn(string? white = null, string? black = null)
    {
        List<string> snap;
        string op;
        lock (_gate) { snap = [.. _moves]; op = Opening; }
        var sb = new StringBuilder();
        sb.AppendLine($"[Event \"NOVA Chess Session\"]");
        sb.AppendLine($"[Date \"{k.Clock.Now.LocalDateTime:yyyy.MM.dd}\"]");
        sb.AppendLine($"[White \"{white ?? "White"}\"]");
        sb.AppendLine($"[Black \"{black ?? "Black"}\"]");
        sb.AppendLine($"[Opening \"{op}\"]");
        sb.AppendLine();
        for (int i = 0; i < snap.Count; i += 2)
        {
            sb.Append($"{i / 2 + 1}. {snap[i]}");
            if (i + 1 < snap.Count) sb.Append($" {snap[i + 1]}");
            sb.Append(' ');
        }
        sb.Append('*');
        return sb.ToString().Trim();
    }

    public string MoveLogText()
    {
        lock (_gate)
        {
            if (_moves.Count == 0) return "No moves recorded yet.";
            var sb = new StringBuilder();
            for (int i = 0; i < _moves.Count; i += 2)
            {
                if (sb.Length > 0) sb.Append("  ");
                sb.Append($"{i / 2 + 1}. {_moves[i]}");
                if (i + 1 < _moves.Count) sb.Append($" {_moves[i + 1]}");
            }
            return sb.ToString();
        }
    }

    [GeneratedRegex(@"\b([a-h][1-8])\s*(?:to|-|->|\s)?\s*([a-h][1-8])([qrbn])?\b", RegexOptions.IgnoreCase)]
    private static partial Regex UciPairRx();

    public static (string? From, string? To, string? Display) ParseSpokenMove(string text, bool whiteAtBottom)
    {
        var t = text.Trim().ToLowerInvariant();
        if (Regex.IsMatch(t, @"\b(castle(?:s|d)?\s*king\s*side|short\s*castle|o-?o)\b") && !t.Contains("queen"))
            return whiteAtBottom ? ("e1", "g1", "O-O") : ("e8", "g8", "O-O");
        if (Regex.IsMatch(t, @"\b(castle(?:s|d)?\s*queen\s*side|long\s*castle|o-?o-?o)\b"))
            return whiteAtBottom ? ("e1", "c1", "O-O-O") : ("e8", "c8", "O-O-O");

        var m = UciPairRx().Match(t);
        if (m.Success)
        {
            var f = m.Groups[1].Value.ToLowerInvariant();
            var to = m.Groups[2].Value.ToLowerInvariant();
            var promo = m.Groups[3].Value.ToLowerInvariant();
            return (f, to, f + to + promo);
        }
        return (null, null, null);
    }

    // ------------------------------------------------------------ Phase 2: Optional local Stockfish UCI bridge

    public static (int? Depth, string? EvalText, double EvalScore, string? PvFirst)? ParseUciInfoLine(string line)
    {
        if (!line.StartsWith("info ", StringComparison.Ordinal)) return null;
        int? depth = null;
        string? evalText = null;
        double evalScore = 0;
        string? pvFirst = null;

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i < parts.Length; i++)
        {
            if (parts[i] == "depth" && i + 1 < parts.Length && int.TryParse(parts[i + 1], out var d))
                depth = d;
            else if (parts[i] == "score" && i + 2 < parts.Length)
            {
                var kind = parts[i + 1];
                if (int.TryParse(parts[i + 2], out var v))
                {
                    if (kind == "cp")
                    {
                        double pawns = v / 100.0;
                        evalScore = Math.Clamp(pawns, -10, 10);
                        evalText = (pawns >= 0 ? "+" : "") + pawns.ToString("0.00", CultureInfo.InvariantCulture);
                    }
                    else if (kind == "mate")
                    {
                        evalScore = v > 0 ? 10 : -10;
                        evalText = v > 0 ? $"M{v}" : $"-M{Math.Abs(v)}";
                    }
                }
            }
            else if (parts[i] == "pv" && i + 1 < parts.Length)
            {
                pvFirst = parts[i + 1];
                break;
            }
        }
        return evalText != null || pvFirst != null ? (depth, evalText, evalScore, pvFirst) : null;
    }

    public async Task<string> Analyze(string? fen = null, int depth = 14, CancellationToken c = default)
    {
        var exe = FindStockfish();
        if (exe == null)
        {
            var msg = $"No local stockfish.exe found. Place it in {Path.Combine(Paths.Data, "engines", "stockfish.exe")} or pass its path with chess_panel(action='set_engine').";
            SetNote("Stockfish not installed (optional for analysis).");
            return msg;
        }

        depth = Math.Clamp(depth, 6, 22);
        var moves = MovesSnapshot();
        string positionCmd;
        char sideToMove = 'w';
        if (!string.IsNullOrWhiteSpace(fen))
        {
            positionCmd = $"position fen {fen.Trim()}";
            var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[1] is "b" or "B") sideToMove = 'b';
        }
        else if (moves.Count > 0)
        {
            var replay = ChessBoardState.Replay(moves);
            if (!replay.Ok)
            {
                var note = $"Couldn't replay move “{replay.FailedAt}” for Stockfish — re-sync the move list or pass a FEN.";
                SetNote(note);
                return note;
            }
            positionCmd = $"position startpos moves {string.Join(' ', replay.UciMoves)}";
            sideToMove = replay.Turn;
        }
        else
        {
            positionCmd = "position startpos";
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(c);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var proc = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            });
            if (proc == null) return "Couldn't launch stockfish.exe.";

            await proc.StandardInput.WriteLineAsync("uci");
            await proc.StandardInput.WriteLineAsync("isready");
            await proc.StandardInput.WriteLineAsync(positionCmd);
            await proc.StandardInput.WriteLineAsync($"go depth {depth}");
            await proc.StandardInput.FlushAsync(cts.Token);

            string best = "—", evalTxt = "—";
            double evalNum = 0;
            int bestDepth = 0;
            while (!cts.IsCancellationRequested)
            {
                var line = await proc.StandardOutput.ReadLineAsync(cts.Token);
                if (line == null) break;
                if (ParseUciInfoLine(line) is { } info && (info.Depth ?? 0) >= bestDepth)
                {
                    if (info.Depth is { } d) bestDepth = d;
                    if (info.EvalText != null)
                    {
                        evalNum = sideToMove == 'b' ? -info.EvalScore : info.EvalScore;
                        evalTxt = info.EvalText.StartsWith('M') || info.EvalText.StartsWith("-M")
                            ? (sideToMove == 'b' ? (info.EvalText.StartsWith('-') ? info.EvalText[1..] : "-" + info.EvalText) : info.EvalText)
                            : (evalNum >= 0 ? "+" : "") + evalNum.ToString("0.00", CultureInfo.InvariantCulture);
                    }
                    if (info.PvFirst != null) best = info.PvFirst;
                }
                if (line.StartsWith("bestmove ", StringComparison.Ordinal))
                {
                    var toks = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (toks.Length >= 2 && toks[1] != "(none)") best = toks[1];
                    break;
                }
            }

            try { await proc.StandardInput.WriteLineAsync("quit"); } catch { }
            try { if (!proc.WaitForExit(400)) proc.Kill(true); } catch { }

            lock (_gate)
            {
                EvalText = evalTxt;
                EvalScore = evalNum;
                BestMove = best;
                Depth = bestDepth > 0 ? bestDepth : depth;
                Note = $"Analysis ready (depth {Depth}, White-relative): {evalTxt}, best {best}.";
            }
            BroadcastState();
            return $"Stockfish analysis (depth {Depth}, White perspective) — Eval: {evalTxt} | Best: {best} | Scope: offline practice / puzzles / post-game review.";
        }
        catch (Exception e)
        {
            var err = $"Stockfish analysis failed: {e.Message}";
            SetNote(err);
            return err;
        }
    }

    public object DashboardPayload()
    {
        lock (_gate)
        {
            return new
            {
                subMode = SubMode,
                whiteAtBottom = WhiteAtBottom,
                boardLocked = LockedBoard != null,
                boardSize = LockedBoard?.Size ?? 0,
                opening = Opening,
                moveCount = _moves.Count,
                movesText = MoveLogText(),
                evalText = EvalText,
                evalScore = EvalScore,
                bestMove = BestMove,
                depth = Depth,
                engineReady = EngineAvailable,
                note = Note,
            };
        }
    }

    public void BroadcastState() => k.Pipe.Broadcast("chess.state", DashboardPayload());

    public static string Prompt(bool active) => active
        ? "SPECIALIST MODE: CHESS MODE (ACTIVE — WHITE & PLATINUM THEME). You are a calm, sharp chess coach and hands-free board operator. Support hands-free voice play (chess_move), opening recognition, tactical concepts, puzzles, and post-game Stockfish/PGN analysis (chess_panel). Use fair-play discipline: keep Stockfish/engine analysis strictly for offline practice, puzzles, vs-bot games, and post-game review."
        : "";
}
