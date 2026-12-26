using System.Text;
using System.Text.RegularExpressions;

namespace Nova.Service;

/// <summary>
/// Lightweight self-contained chess position tracker &amp; SAN→UCI/FEN converter so Stockfish analysis
/// works directly on synced Chess.com / Lichess SAN move lists (zero external packages).
/// </summary>
public sealed partial class ChessBoardState
{
    readonly char[] _b = new char[64]; // index = rank*8 + file (0=a1 .. 63=h8)
    public char Turn { get; private set; } = 'w';
    bool _wK = true, _wQ = true, _bK = true, _bQ = true;
    int _ep = -1; // en passant target square index or -1
    int _half, _full = 1;

    public ChessBoardState() => Reset();

    public void Reset()
    {
        Array.Fill(_b, '.');
        string wBack = "RNBQKBNR", bBack = "rnbqkbnr";
        for (int f = 0; f < 8; f++)
        {
            _b[f] = wBack[f];
            _b[8 + f] = 'P';
            _b[48 + f] = 'p';
            _b[56 + f] = bBack[f];
        }
        Turn = 'w'; _wK = _wQ = _bK = _bQ = true; _ep = -1; _half = 0; _full = 1;
    }

    ChessBoardState Clone()
    {
        var c = new ChessBoardState();
        Array.Copy(_b, c._b, 64);
        c.Turn = Turn; c._wK = _wK; c._wQ = _wQ; c._bK = _bK; c._bQ = _bQ; c._ep = _ep; c._half = _half; c._full = _full;
        return c;
    }

    public char PieceAt(string sq) => _b[SqIndex(sq)];

    public static int SqIndex(string sq) => (sq[1] - '1') * 8 + (char.ToLowerInvariant(sq[0]) - 'a');
    public static string SqName(int idx) => $"{(char)('a' + (idx & 7))}{(char)('1' + (idx >> 3))}";
    static bool IsWhite(char p) => p is >= 'A' and <= 'Z';
    static bool IsSide(char p, char side) => p != '.' && (side == 'w' ? IsWhite(p) : !IsWhite(p));

    public string ToFen()
    {
        var sb = new StringBuilder();
        for (int r = 7; r >= 0; r--)
        {
            int empty = 0;
            for (int f = 0; f < 8; f++)
            {
                char p = _b[r * 8 + f];
                if (p == '.') empty++;
                else { if (empty > 0) { sb.Append(empty); empty = 0; } sb.Append(p); }
            }
            if (empty > 0) sb.Append(empty);
            if (r > 0) sb.Append('/');
        }
        var castle = $"{(_wK ? "K" : "")}{(_wQ ? "Q" : "")}{(_bK ? "k" : "")}{(_bQ ? "q" : "")}";
        if (castle.Length == 0) castle = "-";
        var ep = _ep >= 0 ? SqName(_ep) : "-";
        return $"{sb} {Turn} {castle} {ep} {_half} {_full}";
    }

    public bool IsAttacked(int sq, char bySide)
    {
        int r = sq >> 3, f = sq & 7;
        // Pawns
        int pawnDir = bySide == 'w' ? -1 : 1;
        char pawn = bySide == 'w' ? 'P' : 'p';
        foreach (int df in new[] { -1, 1 })
        {
            int pr = r + pawnDir, pf = f + df;
            if (pr is >= 0 and < 8 && pf is >= 0 and < 8 && _b[pr * 8 + pf] == pawn) return true;
        }
        // Knights
        char knight = bySide == 'w' ? 'N' : 'n';
        foreach (var (dr, df) in new[] { (-2, -1), (-2, 1), (-1, -2), (-1, 2), (1, -2), (1, 2), (2, -1), (2, 1) })
        {
            int nr = r + dr, nf = f + df;
            if (nr is >= 0 and < 8 && nf is >= 0 and < 8 && _b[nr * 8 + nf] == knight) return true;
        }
        // King
        char king = bySide == 'w' ? 'K' : 'k';
        for (int dr = -1; dr <= 1; dr++)
            for (int df = -1; df <= 1; df++)
            {
                if (dr == 0 && df == 0) continue;
                int kr = r + dr, kf = f + df;
                if (kr is >= 0 and < 8 && kf is >= 0 and < 8 && _b[kr * 8 + kf] == king) return true;
            }
        // Sliders (bishop/queen, rook/queen)
        bool Ray(int[] drs, int[] dfs, char p1, char p2)
        {
            for (int k = 0; k < drs.Length; k++)
            {
                int rr = r + drs[k], ff = f + dfs[k];
                while (rr is >= 0 and < 8 && ff is >= 0 and < 8)
                {
                    char c = _b[rr * 8 + ff];
                    if (c != '.')
                    {
                        if (c == p1 || c == p2) return true;
                        break;
                    }
                    rr += drs[k]; ff += dfs[k];
                }
            }
            return false;
        }
        if (Ray([-1, -1, 1, 1], [-1, 1, -1, 1], bySide == 'w' ? 'B' : 'b', bySide == 'w' ? 'Q' : 'q')) return true;
        if (Ray([-1, 1, 0, 0], [0, 0, -1, 1], bySide == 'w' ? 'R' : 'r', bySide == 'w' ? 'Q' : 'q')) return true;
        return false;
    }

    bool InCheck(char side)
    {
        char k = side == 'w' ? 'K' : 'k';
        int sq = Array.IndexOf(_b, k);
        return sq >= 0 && IsAttacked(sq, side == 'w' ? 'b' : 'w');
    }

    bool PseudoCanReach(int from, int to, char side, char promo)
    {
        char p = _b[from];
        if (!IsSide(p, side) || from == to) return false;
        char dst = _b[to];
        if (IsSide(dst, side)) return false;

        int fr = from >> 3, ff = from & 7, tr = to >> 3, tf = to & 7;
        int dr = tr - fr, df = tf - ff;
        int adr = Math.Abs(dr), adf = Math.Abs(df);
        char up = char.ToUpperInvariant(p);

        switch (up)
        {
            case 'P':
            {
                int dir = side == 'w' ? 1 : -1;
                int startRank = side == 'w' ? 1 : 6;
                if (df == 0)
                {
                    if (dst != '.') return false;
                    if (dr == dir) return true;
                    if (fr == startRank && dr == 2 * dir && _b[(fr + dir) * 8 + ff] == '.') return true;
                    return false;
                }
                if (adf == 1 && dr == dir)
                    return dst != '.' || to == _ep;
                return false;
            }
            case 'N': return (adr == 2 && adf == 1) || (adr == 1 && adf == 2);
            case 'B': return adr == adf && ClearLine(fr, ff, tr, tf);
            case 'R': return (dr == 0 || df == 0) && ClearLine(fr, ff, tr, tf);
            case 'Q': return (dr == 0 || df == 0 || adr == adf) && ClearLine(fr, ff, tr, tf);
            case 'K':
            {
                if (adr <= 1 && adf <= 1) return true;
                // Castling
                if (dr == 0 && adf == 2 && !InCheck(side))
                {
                    char opp = side == 'w' ? 'b' : 'w';
                    if (side == 'w' && fr == 0 && ff == 4)
                    {
                        if (tf == 6 && _wK && _b[5] == '.' && _b[6] == '.' && _b[7] == 'R' && !IsAttacked(5, opp) && !IsAttacked(6, opp)) return true;
                        if (tf == 2 && _wQ && _b[3] == '.' && _b[2] == '.' && _b[1] == '.' && _b[0] == 'R' && !IsAttacked(3, opp) && !IsAttacked(2, opp)) return true;
                    }
                    if (side == 'b' && fr == 7 && ff == 4)
                    {
                        if (tf == 6 && _bK && _b[61] == '.' && _b[62] == '.' && _b[63] == 'r' && !IsAttacked(61, opp) && !IsAttacked(62, opp)) return true;
                        if (tf == 2 && _bQ && _b[59] == '.' && _b[58] == '.' && _b[57] == '.' && _b[56] == 'r' && !IsAttacked(59, opp) && !IsAttacked(58, opp)) return true;
                    }
                }
                return false;
            }
            default: return false;
        }
    }

    bool ClearLine(int fr, int ff, int tr, int tf)
    {
        int sr = Math.Sign(tr - fr), sf = Math.Sign(tf - ff);
        int r = fr + sr, f = ff + sf;
        while (r != tr || f != tf)
        {
            if (_b[r * 8 + f] != '.') return false;
            r += sr; f += sf;
        }
        return true;
    }

    bool ApplyRaw(int from, int to, char promo = '\0')
    {
        char p = _b[from];
        if (!PseudoCanReach(from, to, Turn, promo)) return false;

        var test = Clone();
        char up = char.ToUpperInvariant(p);
        bool capture = test._b[to] != '.' || (up == 'P' && to == test._ep);

        if (up == 'P' && to == test._ep && test._b[to] == '.')
        {
            int capSq = test.Turn == 'w' ? to - 8 : to + 8;
            test._b[capSq] = '.';
        }
        test._b[to] = up == 'P' && promo != '\0' ? (test.Turn == 'w' ? char.ToUpperInvariant(promo) : char.ToLowerInvariant(promo)) : p;
        test._b[from] = '.';

        // Castling rook move
        if (up == 'K' && Math.Abs((to & 7) - (from & 7)) == 2)
        {
            if (to == 6) { test._b[5] = 'R'; test._b[7] = '.'; }
            else if (to == 2) { test._b[3] = 'R'; test._b[0] = '.'; }
            else if (to == 62) { test._b[61] = 'r'; test._b[63] = '.'; }
            else if (to == 58) { test._b[59] = 'r'; test._b[56] = '.'; }
        }

        if (test.InCheck(test.Turn)) return false;

        // Commit state
        Array.Copy(test._b, _b, 64);
        if (up == 'K') { if (Turn == 'w') { _wK = _wQ = false; } else { _bK = _bQ = false; } }
        if (from == 0 || to == 0) _wQ = false;
        if (from == 7 || to == 7) _wK = false;
        if (from == 56 || to == 56) _bQ = false;
        if (from == 63 || to == 63) _bK = false;

        _ep = up == 'P' && Math.Abs((to >> 3) - (from >> 3)) == 2
            ? ((from + to) >> 1)
            : -1;
        _half = up == 'P' || capture ? 0 : _half + 1;
        if (Turn == 'b') _full++;
        Turn = Turn == 'w' ? 'b' : 'w';
        return true;
    }

    public bool IsLegalUci(string from, string to)
    {
        if (from.Length != 2 || to.Length != 2) return false;
        int f = SqIndex(from), t = SqIndex(to);
        if (f is < 0 or >= 64 || t is < 0 or >= 64) return false;
        var copy = Clone();
        return copy.ApplyRaw(f, t);
    }

    [GeneratedRegex(@"^([KQRBN])?([a-h])?([1-8])?x?([a-h][1-8])(?:=([QRBN]))?[+#]?$")]
    private static partial Regex SanRx();

    public string? ApplySan(string raw)
    {
        var s = raw.Trim().Replace('0', 'O');
        if (s is "O-O" or "O-O+" or "O-O#")
        {
            int from = Turn == 'w' ? 4 : 60, to = Turn == 'w' ? 6 : 62;
            return ApplyRaw(from, to) ? SqName(from) + SqName(to) : null;
        }
        if (s is "O-O-O" or "O-O-O+" or "O-O-O#")
        {
            int from = Turn == 'w' ? 4 : 60, to = Turn == 'w' ? 2 : 58;
            return ApplyRaw(from, to) ? SqName(from) + SqName(to) : null;
        }
        // Also accept raw UCI move (e.g. e2e4 or e7e8q)
        if (Regex.IsMatch(s, @"^[a-h][1-8][a-h][1-8][qrbn]?$", RegexOptions.IgnoreCase))
        {
            int f = SqIndex(s[..2]), t = SqIndex(s[2..4]);
            char pr = s.Length == 5 ? char.ToUpperInvariant(s[4]) : '\0';
            return ApplyRaw(f, t, pr) ? s.ToLowerInvariant() : null;
        }

        var m = SanRx().Match(s);
        if (!m.Success) return null;
        char wantPiece = m.Groups[1].Success ? m.Groups[1].Value[0] : 'P';
        int? disFile = m.Groups[2].Success ? m.Groups[2].Value[0] - 'a' : null;
        int? disRank = m.Groups[3].Success ? m.Groups[3].Value[0] - '1' : null;
        int toSq = SqIndex(m.Groups[4].Value);
        char promo = m.Groups[5].Success ? m.Groups[5].Value[0] : '\0';

        for (int from = 0; from < 64; from++)
        {
            char p = _b[from];
            if (!IsSide(p, Turn) || char.ToUpperInvariant(p) != wantPiece) continue;
            if (disFile is { } df && (from & 7) != df) continue;
            if (disRank is { } dr && (from >> 3) != dr) continue;
            var test = Clone();
            if (test.ApplyRaw(from, toSq, promo))
            {
                ApplyRaw(from, toSq, promo);
                return SqName(from) + SqName(toSq) + (promo != '\0' ? char.ToLowerInvariant(promo).ToString() : "");
            }
        }
        return null;
    }

    /// <summary>Replays SAN or UCI moves from the starting position into a valid FEN + UCI list.</summary>
    public static (bool Ok, string Fen, List<string> UciMoves, char Turn, string? FailedAt) Replay(IEnumerable<string> moves)
    {
        var board = new ChessBoardState();
        var uci = new List<string>();
        foreach (var mv in moves)
        {
            var res = board.ApplySan(mv);
            if (res == null) return (false, board.ToFen(), uci, board.Turn, mv);
            uci.Add(res);
        }
        return (true, board.ToFen(), uci, board.Turn, null);
    }
}
