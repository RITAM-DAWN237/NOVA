using System.Runtime.InteropServices;
using Interop.UIAutomationClient;
using Nova.Core.Guardian;

namespace Nova.Hands;

/// <summary>An 8x8 chessboard located on screen, in physical screen pixels.</summary>
public sealed record ChessBoard(int X, int Y, int Size, bool WhiteAtBottom, string Source)
{
    public static bool ValidSquare(string? sq) => sq is { Length: 2 } && char.ToLowerInvariant(sq[0]) is >= 'a' and <= 'h' && sq[1] is >= '1' and <= '8';

    public (int X, int Y) Center(string square)
    {
        var s = square.Trim().ToLowerInvariant();
        if (!ValidSquare(s)) throw new ArgumentException($"“{square}” isn't a valid chess square (use a1–h8).");
        int file = s[0] - 'a', rank = s[1] - '1';
        int col = WhiteAtBottom ? file : 7 - file;
        int row = WhiteAtBottom ? 7 - rank : rank;
        double cell = Size / 8.0;
        return ((int)Math.Round(X + (col + 0.5) * cell), (int)Math.Round(Y + (row + 0.5) * cell));
    }
}

public sealed partial class HandsService
{
    /// <summary>
    /// Detects the largest 8x8 checkerboard inside a raw BGRA32 image buffer.
    /// Returns board coordinates relative to the image origin (0, 0).
    /// </summary>
    public static (int X, int Y, int Size, int Score)? DetectCheckerboard(byte[] bgra, int w, int h)
    {
        if (w < 192 || h < 192 || bgra.Length < w * h * 4) return null;
        int stepY = Math.Max(4, h / 140);
        int minSq = 24, maxSq = Math.Min(w, h) / 8 + 4;
        (int X, int Y, int Size, int Score)? best = null;
        var seen = new List<(int X, int Y, int Size)>();

        for (int y = stepY; y < h - stepY; y += stepY)
        {
            var runs = ScanRuns(bgra, w, y, minSq, maxSq);
            for (int i = 0; i + 6 < runs.Count; i++)
            {
                // Try 8 alternating runs first, then 7 (in case coordinate labels inside file 'a' or 'h' broke an edge square).
                foreach (var count in new[] { 8, 7 })
                {
                    if (i + count > runs.Count) continue;
                    var r0 = runs[i]; var r1 = runs[i + 1];
                    int cA = r0.Color, cB = r1.Color;
                    if (ColorDist(cA, cB) < 24) continue;
                    int sumW = r0.W + r1.W; bool ok = true;
                    int minW = Math.Min(r0.W, r1.W), maxW = Math.Max(r0.W, r1.W);
                    for (int k = 2; k < count; k++)
                    {
                        var rk = runs[i + k];
                        int expected = (k & 1) == 0 ? cA : cB;
                        if (ColorDist(rk.Color, expected) > 26) { ok = false; break; }
                        if (rk.W < minW) minW = rk.W;
                        if (rk.W > maxW) maxW = rk.W;
                        sumW += rk.W;
                    }
                    if (!ok) continue;
                    double avgSq = sumW / (double)count;
                    if (avgSq < minSq || avgSq > maxSq) continue;
                    if (maxW - minW > Math.Max(8, avgSq * 0.28)) continue;

                    var starts = count == 8
                        ? new[] { runs[i].X }
                        : new[] { runs[i].X, Math.Max(0, (int)Math.Round(runs[i].X - avgSq)) };
                    int size = (int)Math.Round(avgSq * 8);

                    foreach (var xLeft in starts)
                    {
                        if (xLeft + size > w + 12) continue;
                        int clampedX = Math.Clamp(xLeft, 0, Math.Max(0, w - 192));
                        int clampedSize = Math.Min(size, w - clampedX);
                        if (seen.Any(s => Math.Abs(s.X - clampedX) < 24 && Math.Abs(s.Size - clampedSize) < 24 && y >= s.Y && y <= s.Y + s.Size)) continue;

                        int effA = xLeft == runs[i].X ? cA : cB;
                        int effB = xLeft == runs[i].X ? cB : cA;
                        var expanded = ExpandBoard(bgra, w, h, clampedX, clampedSize, y, effA, effB);
                        if (expanded is not { } e) continue;
                        seen.Add((e.X, e.Y, e.Size));
                        if (best == null || e.Score > best.Value.Score || (e.Score == best.Value.Score && e.Size > best.Value.Size))
                            best = e;
                    }
                }
            }
        }
        return best;
    }

    readonly record struct ColorRun(int X, int W, int Color);

    static int Pixel(byte[] bgra, int w, int x, int y)
    {
        int o = (y * w + x) * 4;
        return (bgra[o + 2] << 16) | (bgra[o + 1] << 8) | bgra[o];
    }

    static int ColorDist(int a, int b) =>
        Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF))
        + Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF))
        + Math.Abs((a & 0xFF) - (b & 0xFF));

    static List<ColorRun> ScanRuns(byte[] bgra, int w, int y, int minSq, int maxSq)
    {
        var runs = new List<ColorRun>(32);
        int x = 0;
        while (x < w)
        {
            int c = Pixel(bgra, w, x, y);
            int start = x;
            int gap = 0;
            while (x < w)
            {
                if (ColorDist(Pixel(bgra, w, x, y), c) <= 22) { gap = 0; x++; }
                else if (gap < 8 && x + 1 < w)
                {
                    // Bridge tiny interruptions such as Chess.com rank/file coordinate text or legal-move dots.
                    int look = 0;
                    bool resumes = false;
                    while (look < 8 && x + look < w)
                    {
                        if (ColorDist(Pixel(bgra, w, x + look, y), c) <= 22) { resumes = true; break; }
                        look++;
                    }
                    if (!resumes) break;
                    x += look; gap = 0;
                }
                else break;
            }
            int len = x - start;
            if (len >= minSq - 4 && len <= maxSq + 8)
            {
                runs.Add(new(start, len, Pixel(bgra, w, start + len / 2, y)));
            }
            else if (len == 0) x++;
        }
        return runs;
    }

    static (int X, int Y, int Size, int Score)? ExpandBoard(byte[] bgra, int w, int h, int xLeft, int width, int seedY, int cA, int cB)
    {
        double sq = width / 8.0;
        // Count how many columns match a given parity row (light-first or dark-first), sampling corners so pieces don't confuse it.
        int RowParity(int py)
        {
            if (py < 0 || py >= h) return -1;
            int m0 = 0, m1 = 0;
            for (int col = 0; col < 8; col++)
            {
                int sx = Math.Clamp((int)(xLeft + (col + 0.16) * sq), 0, w - 1);
                int c = Pixel(bgra, w, sx, py);
                int e0 = (col & 1) == 0 ? cA : cB;
                int e1 = (col & 1) == 0 ? cB : cA;
                if (ColorDist(c, e0) <= 26) m0++;
                if (ColorDist(c, e1) <= 26) m1++;
            }
            if (m0 >= 4 && m0 > m1) return 0;
            if (m1 >= 4 && m1 > m0) return 1;
            return -1;
        }

        int seedParity = RowParity(seedY);
        if (seedParity < 0) return null;

        // Walk upward and downward pixel-by-pixel (step 2) to find exact vertical bounds of the 8-rank board.
        int step = 2, yTop = seedY, yBottom = seedY;
        int miss = 0;
        for (int py = seedY - step; py >= 0 && py >= seedY - width - 40; py -= step)
        {
            if (RowParity(py) >= 0) { yTop = py; miss = 0; }
            else if (++miss > Math.Max(4, (int)(sq * 0.18) / step)) break;
        }
        miss = 0;
        for (int py = seedY + step; py < h && py <= seedY + width + 40; py += step)
        {
            if (RowParity(py) >= 0) { yBottom = py; miss = 0; }
            else if (++miss > Math.Max(4, (int)(sq * 0.18) / step)) break;
        }

        int boardH = yBottom - yTop + 1;
        if (Math.Abs(boardH - width) > Math.Max(18, width * 0.14)) return null;

        // Score all 64 squares using their corner colors against expected checkerboard parity from the top-left square.
        double cellW = width / 8.0, cellH = boardH / 8.0;
        int topParity = RowParity(Math.Clamp(yTop + (int)(cellH * 0.2), 0, h - 1));
        if (topParity < 0) topParity = RowParity(Math.Clamp(yTop + (int)(cellH * 0.8), 0, h - 1));
        if (topParity < 0) return null;

        int matched = 0;
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                int expected = ((row + col + topParity) & 1) == 0 ? cA : cB;
                bool hit = false;
                foreach (var (fx, fy) in new[] { (0.14, 0.18), (0.86, 0.18), (0.14, 0.82), (0.86, 0.82) })
                {
                    int px = Math.Clamp((int)(xLeft + (col + fx) * cellW), 0, w - 1);
                    int py = Math.Clamp((int)(yTop + (row + fy) * cellH), 0, h - 1);
                    if (ColorDist(Pixel(bgra, w, px, py), expected) <= 28) { hit = true; break; }
                }
                if (hit) matched++;
            }
        }
        if (matched < 42) return null;

        // Ensure we didn't match an interior 8-column slice of a wider alternating pattern.
        int size = (int)Math.Round((width + boardH) / 2.0);
        return (xLeft, yTop, size, matched);
    }

    /// <summary>Locates a chessboard inside the target window and attempts to determine orientation from coordinate labels.</summary>
    public async Task<ChessBoard?> FindBoard(nint window, bool? whiteAtBottom = null, CancellationToken c = default)
    {
        if (!Win.GetWindowRect(window, out var r) || r.W < 200 || r.H < 200) return null;
        var mon = Vision.ActiveMonitor(window);
        // Clamp to the visible monitor so maximized Chrome's -8px invisible DWM border doesn't corrupt edge pixels.
        int left = Math.Max(r.Left, mon.Left), top = Math.Max(r.Top, mon.Top);
        int right = Math.Min(r.Right, mon.Right), bottom = Math.Min(r.Bottom, mon.Bottom);
        int w = right - left, h = bottom - top;
        if (w < 200 || h < 200) return null;

        var isFront = Win.GetForegroundWindow() == window;
        var found = await Task.Run(() =>
        {
            // Hardware-accelerated Chrome often leaves PrintWindow blank/stale, so prefer live screen capture when in front.
            var px = isFront ? Ocr.Grab(left, top, w, h) : (Ocr.Own(window, r.W, r.H) ?? Ocr.Grab(left, top, w, h));
            var hit = isFront || px.Length == w * h * 4 ? DetectCheckerboard(px, w, h) : DetectCheckerboard(px, r.W, r.H);
            if (hit == null && !isFront)
            {
                var live = Ocr.Grab(left, top, w, h);
                return (Hit: DetectCheckerboard(live, w, h), Ox: left, Oy: top);
            }
            return (Hit: hit, Ox: isFront || px.Length == w * h * 4 ? left : r.Left, Oy: isFront || px.Length == w * h * 4 ? top : r.Top);
        }, c);
        if (found.Hit is not { } b) return null;

        int bx = found.Ox + b.X, by = found.Oy + b.Y, size = b.Size;
        bool bottomSide = whiteAtBottom ?? await DetectOrientation(window, bx, by, size, c) ?? true;
        return new(bx, by, size, bottomSide, "checkerboard");
    }

    static async Task<bool?> DetectOrientation(nint window, int bx, int by, int size, CancellationToken c)
    {
        var labels = await Within(() =>
        {
            var items = new List<(string Name, int X, int Y)>();
            try
            {
                var req = Uia.Auto.CreateCacheRequest();
                req.AddProperty(UIA_PropertyIds.UIA_NamePropertyId);
                req.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
                var cond = Uia.Auto.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_TextControlTypeId);
                var all = Uia.Auto.ElementFromHandle(window).FindAllBuildCache(TreeScope.TreeScope_Descendants, cond, req);
                for (int i = 0; i < Math.Min(all?.Length ?? 0, 1200); i++)
                {
                    var e = all!.GetElement(i);
                    var n = (e.CachedName ?? "").Trim();
                    if (n.Length != 1) continue;
                    char ch = char.ToLowerInvariant(n[0]);
                    if (ch is not (>= '1' and <= '8' or >= 'a' and <= 'h')) continue;
                    var rc = e.CachedBoundingRectangle;
                    int cx = (rc.left + rc.right) / 2, cy = (rc.top + rc.bottom) / 2;
                    if (cx >= bx - 24 && cx <= bx + size + 24 && cy >= by - 24 && cy <= by + size + 24)
                        items.Add((n.ToLowerInvariant(), cx, cy));
                }
            }
            catch (COMException) { }
            return items;
        }, 1500, c);

        if (labels == null || labels.Count < 4) return null;
        var ranks = labels.Where(l => l.Name[0] is >= '1' and <= '8').Select(l => (Val: l.Name[0] - '0', l.Y)).OrderBy(x => x.Val).ToList();
        if (ranks.Count >= 2 && Math.Abs(ranks[^1].Y - ranks[0].Y) > size * 0.25)
            return ranks[0].Y > ranks[^1].Y; // rank '1' lower on screen than rank '8' => white at bottom
        var files = labels.Where(l => l.Name[0] is >= 'a' and <= 'h').Select(l => (Val: l.Name[0] - 'a', l.X)).OrderBy(x => x.Val).ToList();
        if (files.Count >= 2 && Math.Abs(files[^1].X - files[0].X) > size * 0.25)
            return files[0].X < files[^1].X; // file 'a' left of file 'h' => white at bottom
        return null;
    }

    static byte[] Patch(nint window, int cx, int cy, int half = 18) => Ocr.Grab(cx - half, cy - half, half * 2, half * 2);

    /// <summary>Fraction of pixels inside a square center patch that shifted noticeably in color (ignores tiny cursor hovers).</summary>
    public static double SquareDiffRatio(byte[] a, byte[] b, int threshold = 28)
    {
        int n = Math.Min(a.Length, b.Length); if (n < 4) return 0;
        int total = n / 4, changed = 0;
        for (int i = 0; i < n; i += 4)
        {
            int d = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            if (d >= threshold) changed++;
        }
        return changed / (double)total;
    }

    static readonly System.Text.RegularExpressions.Regex MoveTokenRx = new(
        @"^(?:O-O-O|O-O|0-0-0|0-0|[KQRBN]?[a-h]?[1-8]?x?[a-h][1-8](?:=[QRBN])?[+#]?)$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Converts Chess.com/Lichess Unicode figurine pieces into standard SAN letters.</summary>
    static string NormalizeFigurine(string s) => s
        .Replace("♔", "K").Replace("♚", "K")
        .Replace("♕", "Q").Replace("♛", "Q")
        .Replace("♖", "R").Replace("♜", "R")
        .Replace("♗", "B").Replace("♝", "B")
        .Replace("♘", "N").Replace("♞", "N")
        .Replace("♙", "").Replace("♟", "")
        .Replace("０", "0").Replace("—", "-").Replace("–", "-")
        .Trim();

    /// <summary>
    /// Extracts a clean ordered sequence of SAN chess moves from Chess.com sidebar ("1. e4 e5", figurine glyphs)
    /// or Lichess sidebar/topbar ("1 e4 e5" without dots, horizontal rows) text tokens.
    /// </summary>
    public static List<string> ParseMoveList(IEnumerable<string> rawTokens)
    {
        var tokens = new List<string>();
        foreach (var raw in rawTokens)
        {
            var norm = NormalizeFigurine(raw);
            if (norm.Length == 0) continue;
            foreach (var piece in norm.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                tokens.Add(piece.Trim(',', ';', '(', ')', '[', ']'));
        }

        var list = new List<string>();
        bool sawNumber = false;
        int expectNext = 1;
        int movesSinceNum = 0;

        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Length == 0 || t.Contains(':')) continue; // skip clock times like 10:00

            // "1." or "1.e4" or "12."
            var mDot = System.Text.RegularExpressions.Regex.Match(t, @"^(\d{1,3})\.(.*)$");
            if (mDot.Success && int.TryParse(mDot.Groups[1].Value, out var num))
            {
                if (num == 1 && list.Count > 0 && expectNext > 2) { list.Clear(); expectNext = 1; }
                if (num == expectNext || (!sawNumber && num == 1))
                {
                    sawNumber = true;
                    expectNext = num + 1;
                    movesSinceNum = 0;
                    var rest = mDot.Groups[2].Value.Trim();
                    if (rest.Length > 0 && MoveTokenRx.IsMatch(rest)) { list.Add(rest.Replace('0', 'O')); movesSinceNum++; }
                }
                continue;
            }

            // Lichess dotless move number: "1" "e4" "e5" "2" "Nf3" "Nc6" (only accept if sequential & followed by a move!)
            if (int.TryParse(t, out var bareNum) && i + 1 < tokens.Count && MoveTokenRx.IsMatch(tokens[i + 1]))
            {
                if (bareNum == 1 && list.Count > 0 && expectNext > 2)
                {
                    list.Clear();
                    sawNumber = true;
                    expectNext = 2;
                    movesSinceNum = 0;
                    continue;
                }
                if (bareNum == expectNext)
                {
                    sawNumber = true;
                    expectNext = bareNum + 1;
                    movesSinceNum = 0;
                    continue;
                }
            }

            if (sawNumber && movesSinceNum < 2 && MoveTokenRx.IsMatch(t))
            {
                list.Add(t.Replace('0', 'O'));
                movesSinceNum++;
            }
        }
        return list;
    }

    /// <summary>Reads the live SAN move list (White + Black moves) from Chess.com sidebar or Lichess sidebar/topbar via UIA + OCR fallback.</summary>
    public async Task<List<string>> ReadMoveList(nint window, ChessBoard? board = null, CancellationToken c = default)
    {
        if (window == 0) return [];
        var tagged = await Within(() =>
        {
            var res = new List<(int Zone, string Text)>();
            try
            {
                var req = Uia.Auto.CreateCacheRequest();
                req.AddProperty(UIA_PropertyIds.UIA_NamePropertyId);
                req.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId);
                req.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
                var root = Uia.Auto.ElementFromHandle(window);
                var all = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, Uia.Auto.CreateTrueCondition(), req);
                for (int i = 0; i < Math.Min(all?.Length ?? 0, 2000); i++)
                {
                    var e = all!.GetElement(i);
                    var n = NormalizeFigurine(e.CachedName ?? "");
                    if (n.Length is 0 or > 48) continue;
                    var ct = e.CachedControlType;
                    if (ct is not (UIA_ControlTypeIds.UIA_TextControlTypeId or UIA_ControlTypeIds.UIA_DataItemControlTypeId or UIA_ControlTypeIds.UIA_ListItemControlTypeId or UIA_ControlTypeIds.UIA_CustomControlTypeId or UIA_ControlTypeIds.UIA_HyperlinkControlTypeId))
                        continue;
                    if (!n.Contains('.') && !int.TryParse(n, out _) && !MoveTokenRx.IsMatch(n) && !n.Contains(' ')) continue;
                    int zone = 0;
                    if (board != null)
                    {
                        var rc = e.CachedBoundingRectangle;
                        int cx = (rc.left + rc.right) / 2, cy = (rc.top + rc.bottom) / 2;
                        if (cx >= board.X + board.Size - 10) zone = 1;
                        else if (cy <= board.Y + 12 && cx >= board.X - 40 && cx <= board.X + board.Size + 80) zone = 2;
                    }
                    res.Add((zone, n));
                }
            }
            catch (COMException) { }
            return res;
        }, 1800, c) ?? [];

        var best = ParseMoveList(tagged.Where(x => x.Zone == 1).Select(x => x.Text));
        var topParsed = ParseMoveList(tagged.Where(x => x.Zone == 2).Select(x => x.Text));
        if (topParsed.Count > best.Count) best = topParsed;
        if (best.Count == 0)
        {
            var winParsed = ParseMoveList(tagged.Select(x => x.Text));
            if (winParsed.Count > best.Count) best = winParsed;
        }

        // OCR fallback on Chess.com/Lichess sidebar and Lichess topbar when UIA doesn't expose move text.
        if (best.Count == 0 && board != null && Win.GetWindowRect(window, out var wr))
        {
            static async Task<List<string>> OcrBox(Box box)
            {
                if (box.W < 40 || box.H < 24) return [];
                try
                {
                    var words = await Ocr.Read(box);
                    var ordered = words.OrderBy(w => w.Line).ThenBy(w => w.X).Select(w => w.Text);
                    return ParseMoveList(ordered);
                }
                catch { return []; }
            }

            int sbLeft = board.X + board.Size + 4;
            int sbW = Math.Clamp(wr.Right - sbLeft - 6, 0, 520);
            int sbTop = Math.Max(wr.Top, board.Y - 24);
            int sbH = Math.Clamp(Math.Min(board.Size + 80, wr.Bottom - sbTop), 0, 900);
            var ocrSide = await OcrBox(new Box { Left = sbLeft, Top = sbTop, Right = sbLeft + sbW, Bottom = sbTop + sbH });
            if (ocrSide.Count > best.Count) best = ocrSide;

            int tbLeft = Math.Max(wr.Left, board.X - 16);
            int tbTop = Math.Max(wr.Top, board.Y - 96);
            int tbW = Math.Clamp(board.Size + 40, 0, wr.Right - tbLeft);
            int tbH = Math.Clamp(board.Y - tbTop + 8, 0, 100);
            var ocrTop = await OcrBox(new Box { Left = tbLeft, Top = tbTop, Right = tbLeft + tbW, Bottom = tbTop + tbH });
            if (ocrTop.Count > best.Count) best = ocrTop;
        }

        return best;
    }

    /// <summary>
    /// Measures change in internal luminance edge/gradient energy between two square patches.
    /// Flat yellow selection highlights or legal-move dots shift tint with near-zero edge delta,
    /// whereas a real chess piece arriving or leaving produces a large edge delta.
    /// </summary>
    public static double PieceEdgeDelta(byte[] a, byte[] b, int side = 36)
    {
        int expected = side * side * 4;
        if (a.Length < expected || b.Length < expected || side < 4) return 0;
        double sum = 0;
        int count = 0;
        static double Lum(byte[] px, int o) => px[o + 2] * 0.299 + px[o + 1] * 0.587 + px[o] * 0.114;
        for (int y = 1; y < side - 1; y++)
        {
            for (int x = 1; x < side - 1; x++)
            {
                int o = (y * side + x) * 4;
                double ga = Math.Abs(Lum(a, o + 4) - Lum(a, o - 4)) + Math.Abs(Lum(a, o + side * 4) - Lum(a, o - side * 4));
                double gb = Math.Abs(Lum(b, o + 4) - Lum(b, o - 4)) + Math.Abs(Lum(b, o + side * 4) - Lum(b, o - side * 4));
                sum += Math.Abs(ga - gb);
                count++;
            }
        }
        return count == 0 ? 0 : sum / count;
    }

    /// <summary>Moves a piece (or clicks a single square) on an on-screen chessboard using algebraic coordinates like e2 and e4.</summary>
    public async Task<Outcome> ChessMove(nint window, string from, string? to = null, bool? whiteAtBottom = null, bool drag = false, CancellationToken c = default)
    {
        Guard(window);
        if (!ChessBoard.ValidSquare(from)) return new(false, $"“{from}” isn't a valid chess square (use a1–h8).");
        if (to != null && !ChessBoard.ValidSquare(to)) return new(false, $"“{to}” isn't a valid chess square (use a1–h8).");
        if (!await Desk.Focus(window, c)) return new(false, "I couldn't bring that window to the front.");

        var board = await FindBoard(window, whiteAtBottom, c);
        if (board == null) return new(false, "I couldn't lock onto the 8×8 grid automatically. Since you can see the board on the live video feed, call screen_act(action='drag', x=..., y=..., to_x=..., to_y=...) with normalized 0..1000 coordinates to move the piece directly.");

        var f = from.Trim().ToLowerInvariant();
        var (x1, y1) = board.Center(f);
        if (string.IsNullOrWhiteSpace(to))
        {
            var r = await ClickAt(window, x1, y1, "click", c);
            return r.Ok ? new(true, $"Clicked {f}.", true, new { square = f, x = x1, y = y1, whiteAtBottom = board.WhiteAtBottom }) : r;
        }

        var t = to.Trim().ToLowerInvariant();
        var (x2, y2) = board.Center(t);
        pointer?.Clear();
        await Task.Delay(50, c);
        var movesBefore = await ReadMoveList(window, board, c);
        var before1 = Patch(window, x1, y1);
        var before2 = Patch(window, x2, y2);

        async Task<bool> CheckMoved()
        {
            await Task.Delay(340, c);
            // Ground-truth check: if the browser exposes a live move list, verify ply count actually increased!
            var movesAfter = await ReadMoveList(window, board, c);
            if (movesBefore.Count > 0 || movesAfter.Count > 0)
            {
                if (movesAfter.Count > movesBefore.Count) return true;
                if (movesBefore.Count > 0 && movesAfter.Count == movesBefore.Count) return false;
            }
            // Fallback pixel check: require real piece-edge change (ignores flat yellow selection highlights!).
            var e1 = PieceEdgeDelta(before1, Patch(window, x1, y1));
            var e2 = PieceEdgeDelta(before2, Patch(window, x2, y2));
            return e1 >= 8.0 && e2 >= 8.0;
        }

        bool changed = false;
        if (drag)
        {
            var d = await Drag(window, x1, y1, x2, y2, c);
            if (!d.Ok) return d;
            changed = await CheckMoved();
            if (!changed)
            {
                // Retry with clean click-to-move if drag didn't register.
                var c1 = await ClickAt(window, x1, y1, "click", c);
                await Task.Delay(120, c);
                var c2 = await ClickAt(window, x2, y2, "click", c);
                if (c1.Ok && c2.Ok) changed = await CheckMoved();
            }
        }
        else
        {
            var c1 = await ClickAt(window, x1, y1, "click", c);
            if (!c1.Ok) return c1;
            await Task.Delay(120, c);
            var c2 = await ClickAt(window, x2, y2, "click", c);
            if (!c2.Ok) return c2;
            changed = await CheckMoved();
            if (!changed)
            {
                // Some boards ignore click-to-move and only accept drag-and-drop.
                var d = await Drag(window, x1, y1, x2, y2, c);
                if (d.Ok) changed = await CheckMoved();
            }
        }
        return new(true, changed ? $"Moved {f} to {t}." : $"Tried {f} to {t}, but the move did NOT happen on the board (illegal move, wrong turn, or piece blocked).", changed,
            new { from = f, to = t, p1 = new { x = x1, y = y1 }, p2 = new { x = x2, y = y2 }, board = new { board.X, board.Y, board.Size, board.WhiteAtBottom } });
    }
}
