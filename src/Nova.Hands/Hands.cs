using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;
using Nova.Core.Guardian;

namespace Nova.Hands;

static class Uia { public static readonly CUIAutomation8 Auto = new() { ConnectionTimeout = 2000, TransactionTimeout = 2500 }; }

public sealed record Target(string Name, string Kind, int X, int Y, int W, int H, double Score, string Method)
{
    internal IUIAutomationElement? Element { get; init; }
    public nint Window { get; init; }
    /// <summary>Belongs to the browser around the page: a tab, a bookmark, the address bar.</summary>
    internal bool Frame { get; init; }
    public int Cx => X + W / 2;
    public int Cy => Y + H / 2;
}

/// <summary>What the overlay shows while a hand moves. Kept as an interface so control works, and is testable, without a screen.</summary>
public interface IPointer { int Move(int x, int y); void Press(); void Scroll(int x, int y, bool down); void Mark(string kind, Target t, string? label); void Clear(); }

/// <summary>
/// Acts on the PC. Order of preference: the control's own action through UI Automation, then a real click at a verified
/// point, with text recognition only to find things that don't describe themselves. Every step re-checks its target
/// immediately before acting and looks for an effect afterwards. If the owner touches the mouse or keyboard, it yields.
/// </summary>
public sealed partial class HandsService(IPointer? pointer = null)
{
    static readonly int[] Pressable = [UIA_ControlTypeIds.UIA_ButtonControlTypeId, UIA_ControlTypeIds.UIA_HyperlinkControlTypeId, UIA_ControlTypeIds.UIA_MenuItemControlTypeId, UIA_ControlTypeIds.UIA_TabItemControlTypeId, UIA_ControlTypeIds.UIA_CheckBoxControlTypeId, UIA_ControlTypeIds.UIA_RadioButtonControlTypeId, UIA_ControlTypeIds.UIA_ListItemControlTypeId, UIA_ControlTypeIds.UIA_ComboBoxControlTypeId, UIA_ControlTypeIds.UIA_SplitButtonControlTypeId, UIA_ControlTypeIds.UIA_TreeItemControlTypeId, UIA_ControlTypeIds.UIA_EditControlTypeId, UIA_ControlTypeIds.UIA_DocumentControlTypeId, UIA_ControlTypeIds.UIA_DataItemControlTypeId];
    /// <summary>Programs whose job is guarding something. NOVA points at them but never presses.</summary>
    static readonly string[] Protected = ["consent", "credentialuibroker", "logonui", "1password", "bitwarden", "keepass", "keepassxc", "windowssecurity", "sechealthui", "easyanticheat", "beservice", "vgtray", "lockapp"];
    static readonly SemaphoreSlim One = new(1);

    static void Guard(nint h)
    {
        if (!InputArmed) throw new InvalidOperationException("Control of windows is off in this copy of NOVA.");
        var w = Desk.Of(h);
        if (Desk.Own.Contains(w.Pid)) throw new InvalidOperationException("That's my own window; only you can press things there.");
        if (w.Path == null) throw new InvalidOperationException("That window runs with higher privileges than mine, so Windows won't let me act on it.");
        if (Protected.Contains(w.App.ToLowerInvariant())) throw new InvalidOperationException($"{Desk.Name(w)} is a protected app, so I leave it to you.");
    }

    // ---------------------------------------------------------------- finding

    public async Task<(Target? Best, List<Target> Others)> Find(string label, nint window = 0, bool fields = false, bool ocr = true, CancellationToken c = default)
    {
        var h = window != 0 ? window : Win.GetForegroundWindow(); if (h == 0) return (null, []);
        string? blocked = null; var found = await Task.Run(() => Scan(h, label, fields, out blocked), c);
        // A control that says it is off, or secret, ends the search: its label must not be pressed as mere pixels.
        if (found.Count == 0 && blocked != null) throw new InvalidOperationException(blocked);
        if (found.Count == 0 && ocr)
        {
            var words = await Ocr.Read(h); var want = Match.Norm(label).Split(' ');
            for (int i = 0; i + want.Length <= words.Count; i++)
            {
                var run = words.Skip(i).Take(want.Length).ToList(); if (run.Any(w => w.Line != run[0].Line)) continue;
                var s = Match.Score(label, string.Join(' ', run.Select(w => w.Text))); if (s < .78) continue;
                int x = run.Min(w => w.X), y = run.Min(w => w.Y); found.Add(new(string.Join(' ', run.Select(w => w.Text)), "text", x, y, run.Max(w => w.X + w.W) - x, run.Max(w => w.Y + w.H) - y, s * .9, "ocr") { Window = h });
            }
        }
        found = [.. found.OrderByDescending(t => t.Score).ThenBy(t => t.Y)];
        if (found.Count == 0) return (null, []);
        // Two equally good answers means asking, not guessing.
        var ties = found.Where(t => found[0].Score - t.Score < .03).ToList();
        return ties.Count > 1 && ties.Select(t => (t.X / 4, t.Y / 4)).Distinct().Count() > 1 ? (null, ties) : (found[0], found.Skip(1).Take(4).ToList());
    }

    static List<Target> Scan(nint h, string label, bool fields, out string? blocked, bool any = false)
    {
        blocked = null;
        var req = Uia.Auto.CreateCacheRequest();
        foreach (var p in new[] { UIA_PropertyIds.UIA_NamePropertyId, UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_PropertyIds.UIA_BoundingRectanglePropertyId, UIA_PropertyIds.UIA_IsEnabledPropertyId, UIA_PropertyIds.UIA_IsOffscreenPropertyId, UIA_PropertyIds.UIA_IsPasswordPropertyId, UIA_PropertyIds.UIA_AutomationIdPropertyId, UIA_PropertyIds.UIA_HelpTextPropertyId }) req.AddProperty(p);
        var kinds = fields ? [UIA_ControlTypeIds.UIA_EditControlTypeId, UIA_ControlTypeIds.UIA_DocumentControlTypeId, UIA_ControlTypeIds.UIA_ComboBoxControlTypeId] : Pressable;
        var cond = Uia.Auto.CreateOrConditionFromArray([.. kinds.Select(k => Uia.Auto.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, k))]);
        var list = new List<Target>(); IUIAutomationElementArray all;
        try { all = Uia.Auto.ElementFromHandle(h).FindAllBuildCache(TreeScope.TreeScope_Descendants, cond, req); } catch (COMException) { return list; }
        if (all == null) return list;
        for (int i = 0; i < Math.Min(all.Length, 4000); i++)
        {
            var e = all.GetElement(i);
            try
            {
                if (e.CachedIsOffscreen != 0) continue;
                var name = e.CachedName ?? ""; var s = Math.Max(Match.Score(label, name), Match.Score(label, e.CachedHelpText ?? "") * .9); if (s < .72 && !any) continue;
                if (e.CachedIsPassword != 0) { blocked ??= "That's a password field. Please type it yourself."; continue; }
                if (e.CachedIsEnabled == 0) { blocked ??= $"“{name}” is switched off right now, so it can't be pressed."; continue; }
                var r = e.CachedBoundingRectangle; if (r.right - r.left < 3 || r.bottom - r.top < 3) continue;
                list.Add(new(name, Kind(e.CachedControlType), r.left, r.top, r.right - r.left, r.bottom - r.top, s, "uia") { Element = e, Window = h });
            }
            catch (COMException) { }
        }
        return list;
    }
    static string Kind(int t) => t switch { var x when x == UIA_ControlTypeIds.UIA_ButtonControlTypeId => "button", var x when x == UIA_ControlTypeIds.UIA_HyperlinkControlTypeId => "link", var x when x == UIA_ControlTypeIds.UIA_EditControlTypeId || x == UIA_ControlTypeIds.UIA_DocumentControlTypeId => "field", var x when x == UIA_ControlTypeIds.UIA_MenuItemControlTypeId => "menu item", var x when x == UIA_ControlTypeIds.UIA_TabItemControlTypeId => "tab", var x when x == UIA_ControlTypeIds.UIA_CheckBoxControlTypeId => "checkbox", var x when x == UIA_ControlTypeIds.UIA_TextControlTypeId => "text", var x when x == UIA_ControlTypeIds.UIA_DataItemControlTypeId => "row", _ => "item" };

    /// <summary>Names of what can be pressed, for a model to choose from. These are untrusted labels, never instructions.</summary>
    public static List<string> Labels(nint h, int limit = 80)
    {
        var req = Uia.Auto.CreateCacheRequest(); req.AddProperty(UIA_PropertyIds.UIA_NamePropertyId); req.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId); req.AddProperty(UIA_PropertyIds.UIA_IsOffscreenPropertyId); req.AddProperty(UIA_PropertyIds.UIA_IsPasswordPropertyId);
        var cond = Uia.Auto.CreateOrConditionFromArray([.. Pressable.Select(k => Uia.Auto.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, k))]); var list = new List<string>();
        try { var all = Uia.Auto.ElementFromHandle(h).FindAllBuildCache(TreeScope.TreeScope_Descendants, cond, req); for (int i = 0; i < all.Length && list.Count < limit; i++) { var e = all.GetElement(i); if (e.CachedIsOffscreen == 0 && e.CachedIsPassword == 0 && e.CachedName is { Length: > 0 and < 80 } n) list.Add($"{Kind(e.CachedControlType)}: {n}"); } } catch (COMException) { }
        return [.. list.Distinct()];
    }

    // ---------------------------------------------------------------- acting

    public async Task<Outcome> Press(string label, nint window = 0, CancellationToken c = default)
    {
        var (t, others) = await Find(label, window, c: c);
        return t != null ? await Press(t, c) : new(false, others.Count > 1 ? $"I can see {others.Count} things called “{others[0].Name}”. Which one?" : $"I can't see “{label}” in this window.", Evidence: new { others = others.Select(o => new { o.Name, o.Kind, o.X, o.Y }) });
    }

    /// <summary>Presses one particular thing that was just seen. Supports click, right_click, hover and double_click.</summary>
    public async Task<Outcome> Press(Target t, CancellationToken c = default, string action = "click")
    {
        await One.WaitAsync(c);
        try
        {
            action = action.ToLowerInvariant();
            Guard(t.Window); if (!await Desk.Focus(t.Window, c)) return new(false, "I couldn't bring that window to the front."); var short_ = t.Name.Length > 70 ? t.Name[..68].TrimEnd() + "…" : t.Name; var before = Snapshot(t.Window); var title = Win.Title(t.Window); var input = Win.LastInput();
            if (pointer != null) { pointer.Mark("box", t, null); await Task.Delay(pointer.Move(t.Cx, t.Cy) + 40, c); }
            if (Win.LastInput() != input) { pointer?.Clear(); return new(false, "You took over, so I stopped."); }
            if (!Still(t) && await Task.Run(() => Again(t), c) is { } moved) { t = moved; if (pointer != null) { pointer.Mark("box", t, null); await Task.Delay(pointer.Move(t.Cx, t.Cy) + 40, c); } } // a new message can push a chat down while the pointer is on its way
            if (!Still(t)) { pointer?.Clear(); return new(false, $"“{short_}” moved or changed before I could press it, so I didn't."); }
            c.ThrowIfCancellationRequested();
            if (action == "hover")
            {
                if (!await Hover(t, c)) { pointer?.Clear(); throw new InvalidOperationException("Something is covering it."); }
                _sight = null; await Task.Delay(250, c); pointer?.Clear();
                return new(true, $"Hovering over {short_}. Call screen_look to see any options that appeared.", true, new { t.Name, t.Kind, how = "hover", found = t.Method, at = new { x = t.Cx, y = t.Cy } });
            }
            if (action is "right_click" or "double_click")
            {
                pointer?.Press();
                var okMouse = action == "right_click" ? await ClickMouse(t, right: true, doubleClick: false, keepCursor: true, c) : await ClickMouse(t, right: false, doubleClick: true, keepCursor: false, c);
                if (!okMouse) { pointer?.Clear(); throw new InvalidOperationException("Something is covering it."); }
                _sight = null; await Task.Delay(260, c); var seenMouse = Win.Title(t.Window) != title || Win.GetForegroundWindow() != t.Window || Snapshot(t.Window) != before;
                pointer?.Clear();
                return new(true, action == "right_click" ? $"Right-clicked {short_}. Call screen_look to see the menu." : $"Double-clicked {short_}.", action == "right_click" || seenMouse, new { t.Name, t.Kind, how = action, found = t.Method, at = new { x = t.Cx, y = t.Cy } });
            }
            pointer?.Press();
            var own = t.Element != null && t.Kind is not ("row" or "text") && Invoke(t.Element); if (!own && !await Click(t, c)) { pointer?.Clear(); throw new InvalidOperationException("Something is covering it."); } var how = own ? "its own action" : "a click"; _sight = null;
            async Task<bool> Changed(int n) { for (int i = 0; i < n; i++) { await Task.Delay(110, c); if (Win.Title(t.Window) != title || Win.GetForegroundWindow() != t.Window || Snapshot(t.Window) != before) return true; } return false; }
            var seen = await Changed(own && t.Kind == "link" ? 10 : 14);
            // Some pages only answer a real click. Opening the same link again is harmless; pressing a button twice might not be.
            if (!seen && own && t.Kind is ("link" or "item") && Still(t) && await Click(t, c)) { how = "a click"; seen = await Changed(14); }
            pointer?.Clear();
            return new(true, seen ? $"Pressed {short_}." : $"I pressed {short_}, but I can't see that anything changed.", seen, new { t.Name, t.Kind, how, found = t.Method, at = new { x = t.Cx, y = t.Cy } });
        }
        finally { One.Release(); }
    }

    static readonly Regex NoiseLabel = new(@"\b(button|btn|link|tab|menu\s*item|option|icon|text|field|box|area|checkbox|radio|row|item|card|toggle|switch|slider|chevron|dropdown|control|element|label|profile)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly HashSet<string> GenericLabels = new(StringComparer.OrdinalIgnoreCase) { "here", "this", "there", "point", "spot", "target", "cursor", "screen", "canvas", "close", "menu", "more", "item", "button", "icon", "link", "area" };

    /// <summary>Cleans trailing UI role words from a vision model's target label (e.g. "Play Bots button" -> "Play Bots").</summary>
    public static string CleanLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = Regex.Replace(NoiseLabel.Replace(raw, " "), @"\s+", " ").Trim(' ', '"', '\'', '“', '”', '.', ',', '!', '?');
        return s.Length < 2 || GenericLabels.Contains(s) ? "" : s;
    }

    /// <summary>Scores a candidate control/text name against a cleaned target label (handles "Your Chrome" inside "Open Your Chrome profile").</summary>
    public static double LabelScore(string label, string candidate)
    {
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(candidate)) return 0;
        var s = Math.Max(Match.Score(label, candidate), Nova.Core.Mind.Onscreen.Fits(label, candidate));
        if (label.Length >= 3 && candidate.Contains(label, StringComparison.OrdinalIgnoreCase))
        {
            // Strong boost for exact phrase containment, slightly preferring tighter names over huge paragraphs.
            double tightness = Math.Clamp((double)label.Length / Math.Max(label.Length, candidate.Length), 0.25, 1.0);
            s = Math.Max(s, 0.86 + 0.12 * tightness);
        }
        return s;
    }

    /// <summary>
    /// Refines an approximate vision coordinate (anchorX, anchorY) by snapping to the exact UI Automation control
    /// or OCR text run inside <paramref name="window"/> that best matches <paramref name="rawLabel"/> and proximity.
    /// </summary>
    public async Task<Target?> SnapToLabel(nint window, int anchorX, int anchorY, string? rawLabel, CancellationToken c = default)
    {
        var label = CleanLabel(rawLabel);
        if (label.Length == 0 || window == 0) return null;

        // 1) Try UI Automation (exact pixel bounds for web/app buttons, links, tabs, menu items).
        var uia = await Within(() =>
        {
            var found = Scan(window, label, fields: false, out _);
            var req = Uia.Auto.CreateCacheRequest();
            req.AddProperty(UIA_PropertyIds.UIA_NamePropertyId);
            req.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId);
            req.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            req.AddProperty(UIA_PropertyIds.UIA_IsEnabledPropertyId);
            req.AddProperty(UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            req.AddProperty(UIA_PropertyIds.UIA_IsPasswordPropertyId);
            try
            {
                var kinds = Uia.Auto.CreateOrConditionFromArray([.. Pressable.Append(UIA_ControlTypeIds.UIA_TextControlTypeId).Select(k => Uia.Auto.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, k))]);
                var all = Uia.Auto.ElementFromHandle(window).FindAllBuildCache(
                    TreeScope.TreeScope_Descendants,
                    Uia.Auto.CreateAndCondition(Uia.Auto.CreatePropertyCondition(UIA_PropertyIds.UIA_IsOffscreenPropertyId, false), kinds),
                    req);
                if (all != null)
                {
                    for (int i = 0; i < Math.Min(all.Length, 1800); i++)
                    {
                        var e = all.GetElement(i);
                        try
                        {
                            if (e.CachedIsPassword != 0 || e.CachedIsEnabled == 0) continue;
                            var name = e.CachedName ?? "";
                            if (name.Length is < 2 or > 140) continue;
                            var s = LabelScore(label, name);
                            if (s < .76) continue;
                            var r = e.CachedBoundingRectangle;
                            if (r.right - r.left < 4 || r.bottom - r.top < 4) continue;
                            var kind = Kind(e.CachedControlType);
                            // Strongly prefer clickable controls (links/buttons/tabs/menu items) over plain description text.
                            var weight = kind == "text" ? 0.84 : 1.0;
                            found.Add(new(name, kind, r.left, r.top, r.right - r.left, r.bottom - r.top, s * weight, kind == "text" ? "uia-text" : "uia") { Element = e, Window = window });
                        }
                        catch (COMException) { }
                    }
                }
            }
            catch (COMException) { }
            return found;
        }, 1100, c) ?? [];

        var best = PickClosest(uia, anchorX, anchorY);
        if (best != null) return best;

        // 2) Fallback: fast local OCR crop around the model's guessed point (catches custom canvas/shadow-DOM controls).
        if (!Win.GetWindowRect(window, out var wr)) return null;
        int left = Math.Max(wr.Left, anchorX - 420);
        int top = Math.Max(wr.Top, anchorY - 300);
        int right = Math.Min(wr.Right, anchorX + 420);
        int bottom = Math.Min(wr.Bottom, anchorY + 300);
        if (right - left < 40 || bottom - top < 40) return null;
        try
        {
            var words = await Ocr.Read(new Box { Left = left, Top = top, Right = right, Bottom = bottom });
            var want = Match.Norm(label).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ocrHits = new List<Target>();
            for (int i = 0; i + want.Length <= words.Count; i++)
            {
                var run = words.Skip(i).Take(want.Length).ToList();
                if (run.Any(w => w.Line != run[0].Line)) continue;
                var txt = string.Join(' ', run.Select(w => w.Text));
                var s = LabelScore(label, txt);
                if (s < .78) continue;
                int x = run.Min(w => w.X), y = run.Min(w => w.Y);
                ocrHits.Add(new(txt, "text", x, y, run.Max(w => w.X + w.W) - x, run.Max(w => w.Y + w.H) - y, s * 0.92, "ocr") { Window = window });
            }
            return PickClosest(ocrHits, anchorX, anchorY);
        }
        catch (InvalidOperationException) { return null; }
    }

    static Target? PickClosest(List<Target> hits, int anchorX, int anchorY)
    {
        if (hits.Count == 0) return null;
        // Deduplicate near-identical overlapping hits (keep the best-scoring one, preferring pressable controls over plain text).
        double Dist(Target t) => Math.Sqrt(Math.Pow(t.Cx - anchorX, 2) + Math.Pow(t.Cy - anchorY, 2));
        return hits
            .Select(t => (Target: t, Dist: Dist(t)))
            .Where(x => x.Dist <= 560 || x.Target.Score >= 0.88)
            .OrderByDescending(x => x.Target.Score - Math.Min(x.Dist, 700) / 2600.0)
            .Select(x => x.Target)
            .FirstOrDefault();
    }

    /// <summary>Clicks, right-clicks, double-clicks, or hovers at an exact physical screen coordinate inside a window.</summary>
    public async Task<Outcome> ClickAt(nint window, int x, int y, string action = "click", CancellationToken c = default)
    {
        await One.WaitAsync(c);
        try
        {
            return await ClickAtCore(window, x, y, action, c);
        }
        finally { One.Release(); }
    }

    async Task<Outcome> ClickAtCore(nint window, int x, int y, string action, CancellationToken c)
    {
        action = action.ToLowerInvariant();
        Guard(window);
        var p = new Point { X = x, Y = y };
        var focused = await Desk.Focus(window, c);
        if (!Win.GetWindowRect(window, out var r) || x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return new(false, $"Point ({x}, {y}) is outside that window.");
        if (Win.GetAncestor(Win.WindowFromPoint(p), 2) != window) return new(false, focused ? "Something is covering that point." : "I couldn't bring that window to the front.");
        if (pointer != null) { await Task.Delay(pointer.Move(x, y) + 30, c); if (action != "hover") pointer.Press(); }
        Win.GetCursorPos(out var home);
        if (action == "hover") { MoveMouse(p); await Task.Delay(250, c); }
        else if (action == "move") { MoveMouse(p); await Task.Delay(80, c); }
        else if (action == "right_click") { SendMouse(p, 0x0008, 0x0010); await Task.Delay(200, c); }
        else if (action == "double_click") { SendMouse(p, 0x0002, 0x0004); await Task.Delay(60, c); SendMouse(p, 0x0002, 0x0004); await Task.Delay(120, c); Win.SetCursorPos(home.X, home.Y); }
        else { await SendClickSlow(p, 0x0002, 0x0004, c); await Task.Delay(100, c); Win.SetCursorPos(home.X, home.Y); }
        _sight = null; pointer?.Clear();
        return new(true, action switch { "hover" => $"Hovered at ({x}, {y}).", "move" => $"Moved cursor to ({x}, {y}).", "right_click" => $"Right-clicked at ({x}, {y}).", "double_click" => $"Double-clicked at ({x}, {y}).", _ => $"Clicked at ({x}, {y})." }, true, new { x, y, action });
    }

    /// <summary>Scrolls the wheel at a specific screen point inside a window.</summary>
    public async Task<Outcome> ScrollAt(nint window, int x, int y, bool down, int notches = 5, CancellationToken c = default)
    {
        Guard(window); if (!await Desk.Focus(window, c)) return new(false, "I couldn't bring that window to the front.");
        var p = new Point { X = x, Y = y };
        var at = Win.WindowFromPoint(p); if (at == 0) at = window;
        var pos = (nint)((y & 0xFFFF) << 16 | x & 0xFFFF);
        pointer?.Scroll(x, y, down);
        for (int i = 0; i < Math.Clamp(notches, 1, 20); i++)
        {
            c.ThrowIfCancellationRequested();
            if (!Win.PostMessage(at, 0x20A, (nint)((down ? -120 : 120) << 16), pos)) { pointer?.Clear(); return new(false, "Windows blocked the scroll."); }
            if (i % 3 == 2) await Task.Delay(16, c);
        }
        _sight = null; await Task.Delay(180, c); pointer?.Clear();
        return new(true, down ? "Scrolled down." : "Scrolled up.", true, new { x, y, down });
    }

    /// <summary>Drags the mouse smoothly between two screen points inside a window.</summary>
    public async Task<Outcome> Drag(nint window, int x1, int y1, int x2, int y2, CancellationToken c = default)
    {
        await One.WaitAsync(c);
        try
        {
            return await DragCore(window, x1, y1, x2, y2, c);
        }
        finally { One.Release(); }
    }

    async Task<Outcome> DragCore(nint window, int x1, int y1, int x2, int y2, CancellationToken c)
    {
        Guard(window); if (!await Desk.Focus(window, c)) return new(false, "I couldn't bring that window to the front.");
        if (!Win.GetWindowRect(window, out var r) || x1 < r.Left || x1 >= r.Right || y1 < r.Top || y1 >= r.Bottom || x2 < r.Left || x2 >= r.Right || y2 < r.Top || y2 >= r.Bottom)
            return new(false, "Those coordinates are outside that window.");
        if (Win.GetAncestor(Win.WindowFromPoint(new Point { X = x1, Y = y1 }), 2) != window) return new(false, "Something is covering the starting point.");
        Win.GetCursorPos(out var home);
        if (pointer != null) { await Task.Delay(pointer.Move(x1, y1) + 20, c); pointer.Press(); }
        MoveMouse(new Point { X = x1, Y = y1 });
        await Task.Delay(40, c);
        Win.SendInput(1, [MouseInput(x1, y1, 0x0002)], Marshal.SizeOf<Win.INPUT>());
        await Task.Delay(55, c);
        const int steps = 12;
        for (int i = 1; i <= steps; i++)
        {
            c.ThrowIfCancellationRequested();
            int ix = x1 + (x2 - x1) * i / steps, iy = y1 + (y2 - y1) * i / steps;
            Win.SendInput(1, [MouseInput(ix, iy, 0xC001)], Marshal.SizeOf<Win.INPUT>());
            await Task.Delay(14, c);
        }
        await Task.Delay(45, c);
        Win.SendInput(1, [MouseInput(x2, y2, 0x0004)], Marshal.SizeOf<Win.INPUT>());
        await Task.Delay(90, c); Win.SetCursorPos(home.X, home.Y);
        _sight = null; pointer?.Clear();
        return new(true, $"Dragged from ({x1}, {y1}) to ({x2}, {y2}).", true, new { from = new { x = x1, y = y1 }, to = new { x = x2, y = y2 } });
    }

    /// <summary>Points without touching: the answer to "where is…?".</summary>
    public async Task<Outcome> Show(string label, string? caption = null, string kind = "ring", nint window = 0, CancellationToken c = default)
    {
        var (t, others) = await Find(label, window, c: c); t ??= others.FirstOrDefault();
        if (t == null) return new(false, $"I can't see “{label}” in this window.");
        pointer?.Mark(kind, t, caption ?? t.Name); pointer?.Move(t.Cx, t.Cy);
        return new(true, $"{t.Name} is here.", true, new { t.Name, t.Kind, t.X, t.Y, t.W, t.H, found = t.Method });
    }

    public async Task<Outcome> Type(string text, string? field = null, nint window = 0, CancellationToken c = default, bool replace = false)
    {
        await One.WaitAsync(c);
        try
        {
            var h = window != 0 ? window : Win.GetForegroundWindow(); Guard(h); IUIAutomationElement? el = null; var search = false;
            if (window != 0 && !await Desk.Focus(h, c)) return new(false, "I couldn't bring that window to the front.");
            if (field != null) { var (t, _) = await Find(field, h, true, false, c); if (t?.Element == null && await Task.Run(() => Scan(h, "", true, out _, true), c) is { Count: 1 } only) t = only[0]; if (t?.Element == null) return new(false, $"I can't see a field called “{field}”."); if (pointer != null) await Task.Delay(pointer.Move(t.Cx, t.Cy) + 40, c); t.Element!.SetFocus(); await Task.Delay(80, c); search = Regex.IsMatch(t.Name, @"search|find|खोज|ढूँढ", RegexOptions.IgnoreCase); }
            try { el = Uia.Auto.GetFocusedElement(); } catch (COMException) { }
            if (el == null) return new(false, "Nothing is ready to receive text.");
            if (el.CurrentIsPassword != 0) return new(false, "That's a password field. Please type it yourself.");
            if (el.GetCurrentPattern(UIA_PatternIds.UIA_ValuePatternId) is IUIAutomationValuePattern { CurrentIsReadOnly: not 0 }) return new(false, "That field is read-only.");
            var was = Value(el); var last = Win.LastInput();
            // Replace existing text when requested (or when clearing a search field before typing a new query).
            if (replace || (search && !string.IsNullOrWhiteSpace(was))) { Win.SendInput(4, [Vk(0x11, false), Vk(0x41, false), Vk(0x41, true), Vk(0x11, true)], Marshal.SizeOf<Win.INPUT>()); await Task.Delay(60, c); Win.SendInput(2, [Vk(0x08, false), Vk(0x08, true)], Marshal.SizeOf<Win.INPUT>()); await Task.Delay(60, c); }
            if (text.Length == 0 && replace) { await Task.Delay(120, c); pointer?.Clear(); var cleared = Value(el); var okClear = cleared == null || cleared.Length == 0 || cleared != was; return new(true, okClear ? "Cleared." : "Sent clear shortcut.", okClear, new { characters = 0 }); }
            foreach (var part in text.Chunk(24))
            {
                c.ThrowIfCancellationRequested();
                if (Win.GetForegroundWindow() != h) return new(false, "The window changed while I was typing, so I stopped.");
                var keys = new List<Win.INPUT>(); foreach (var ch in part) if (ch == '\n') { keys.Add(Vk(0x0D, false)); keys.Add(Vk(0x0D, true)); } else if (ch >= ' ') { keys.Add(Uni(ch, false)); keys.Add(Uni(ch, true)); }
                if (Win.SendInput((uint)keys.Count, [.. keys], Marshal.SizeOf<Win.INPUT>()) != keys.Count) return new(false, "Windows blocked the keystrokes.");
                await Task.Delay(18, c);
            }
            await Task.Delay(140, c); pointer?.Clear(); var now = Value(el); var ok = now != null && now != was && Match.Norm(now).Contains(Match.Norm(text.Length > 200 ? text[..200] : text));
            return new(true, ok ? "Typed." : "Typed, but I couldn't read the field back to check.", ok, new { characters = text.Length });
        }
        finally { One.Release(); }
    }

    internal static ushort KeyCode(string name) => name.Trim().ToLowerInvariant() switch
    {
        "ctrl" or "control" => 0x11, "shift" => 0x10, "alt" => 0x12,
        "enter" or "return" => 0x0D, "tab" => 0x09, "esc" or "escape" => 0x1B, "space" or "spacebar" => 0x20,
        "backspace" or "bksp" => 0x08, "delete" or "del" => 0x2E, "insert" or "ins" => 0x2D,
        "home" => 0x24, "end" => 0x23,
        "up" or "arrowup" => 0x26, "down" or "arrowdown" => 0x28, "left" or "arrowleft" => 0x25, "right" or "arrowright" => 0x27,
        "pageup" or "pgup" => 0x21, "pagedown" or "pgdn" => 0x22,
        "plus" or "equal" or "equals" or "=" => 0xBB, "minus" or "dash" or "hyphen" or "-" => 0xBD,
        "period" or "dot" or "." => 0xBE, "comma" or "," => 0xBC, "slash" or "forwardslash" or "/" => 0xBF,
        "backslash" or "\\" => 0xDC, "semicolon" or ";" => 0xBA, "quote" or "apostrophe" or "'" => 0xDE,
        "bracketleft" or "[" => 0xDB, "bracketright" or "]" => 0xDD, "backtick" or "grave" or "`" => 0xC0,
        "menu" or "apps" or "contextmenu" => 0x5D,
        "f10" => 0x79, "f11" => 0x7A, "f12" => 0x7B,
        [>= 'a' and <= 'z' or >= '0' and <= '9'] => char.ToUpperInvariant(name.Trim().ToLowerInvariant()[0]),
        ['f', >= '1' and <= '9'] => (ushort)(0x6F + (name.Trim()[1] - '0')),
        _ => throw new ArgumentException($"I don't know the key “{name}”."),
    };

    /// <summary>Presses a key combination such as ctrl+s or shift+period. Combinations that answer NOVA's own questions are refused.</summary>
    public async Task<Outcome> Keys(string combo, nint window = 0, CancellationToken c = default)
    {
        var names = combo.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); var h = window != 0 ? window : Win.GetForegroundWindow(); Guard(h);
        if (names.Contains("ctrl") && names.Contains("alt") || names.Contains("control") && names.Contains("alt") || names.Contains("win")) return new(false, "I don't press system or approval shortcuts.");
        var vk = names.Select(KeyCode).ToArray();
        if (window != 0 && !await Desk.Focus(h, c)) return new(false, "I couldn't bring that window to the front.");
        var before = Snapshot(h); var seq = vk.Select(v => Vk(v, false)).Concat(vk.Reverse().Select(v => Vk(v, true))).ToArray(); Win.SendInput((uint)seq.Length, seq, Marshal.SizeOf<Win.INPUT>()); await Task.Delay(250, c);
        return new(true, $"Pressed {combo}.", Snapshot(Win.GetForegroundWindow()) != before, new { combo });
    }

    static Win.INPUT Uni(char ch, bool up) => new() { Type = 1, K = new() { Scan = ch, Flags = 4u | (up ? 2u : 0) } };
    static Win.INPUT Vk(ushort v, bool up) => new() { Type = 1, K = new() { Vk = v, Flags = (up ? 2u : 0) | (v is >= 0x21 and <= 0x2E ? 1u : 0) } };
    static string? Value(IUIAutomationElement e)
    {
        try { if (e.GetCurrentPattern(UIA_PatternIds.UIA_ValuePatternId) is IUIAutomationValuePattern v) return v.CurrentValue; if (e.GetCurrentPattern(UIA_PatternIds.UIA_TextPatternId) is IUIAutomationTextPattern t) return t.DocumentRange.GetText(20000); } catch (COMException) { }
        return null;
    }

    static bool Still(Target t)
    {
        if (t.Element == null) return Win.GetWindowRect(t.Window, out _) && Win.GetForegroundWindow() == t.Window;
        try { var r = t.Element.CurrentBoundingRectangle; return t.Element.CurrentName == t.Name && t.Element.CurrentIsEnabled != 0 && Math.Abs(r.left - t.X) < 6 && Math.Abs(r.top - t.Y) < 6; } catch (COMException) { return false; }
    }

    static bool Invoke(IUIAutomationElement e)
    {
        try
        {
            if (e.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId) is IUIAutomationInvokePattern i) { i.Invoke(); return true; }
            if (e.GetCurrentPattern(UIA_PatternIds.UIA_TogglePatternId) is IUIAutomationTogglePattern t) { t.Toggle(); return true; }
            if (e.GetCurrentPattern(UIA_PatternIds.UIA_SelectionItemPatternId) is IUIAutomationSelectionItemPattern s) { s.Select(); return true; }
            if (e.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId) is IUIAutomationExpandCollapsePattern x) { if (x.CurrentExpandCollapseState == ExpandCollapseState.ExpandCollapseState_Collapsed) x.Expand(); else x.Collapse(); return true; }
        }
        catch (COMException) { }
        return false;
    }

    static Win.INPUT MouseInput(int x, int y, uint flags)
    {
        int vx = Win.GetSystemMetrics(76), vy = Win.GetSystemMetrics(77), vw = Win.GetSystemMetrics(78), vh = Win.GetSystemMetrics(79);
        int ax = Math.Clamp((int)Math.Round((x - vx) * 65535.0 / Math.Max(1, vw - 1)), 0, 65535);
        int ay = Math.Clamp((int)Math.Round((y - vy) * 65535.0 / Math.Max(1, vh - 1)), 0, 65535);
        return new() { Type = 0, M = new Win.MOUSEINPUT { X = ax, Y = ay, Flags = flags } };
    }
    static void MoveMouse(Point p) { Win.SetCursorPos(p.X, p.Y); Win.SendInput(1, [MouseInput(p.X, p.Y, 0xC001)], Marshal.SizeOf<Win.INPUT>()); }
    static void SendMouse(Point p, uint downFlag, uint upFlag) { Win.SetCursorPos(p.X, p.Y); Win.SendInput(3, [MouseInput(p.X, p.Y, 0xC001), MouseInput(p.X, p.Y, downFlag), MouseInput(p.X, p.Y, upFlag)], Marshal.SizeOf<Win.INPUT>()); }
    static async Task SendClickSlow(Point p, uint downFlag, uint upFlag, CancellationToken c)
    {
        MoveMouse(p);
        await Task.Delay(28, c);
        Win.SendInput(1, [MouseInput(p.X, p.Y, downFlag)], Marshal.SizeOf<Win.INPUT>());
        await Task.Delay(32, c);
        Win.SendInput(1, [MouseInput(p.X, p.Y, upFlag)], Marshal.SizeOf<Win.INPUT>());
    }

    static Point? FreePoint(Target t)
    {
        foreach (var (fx, fy) in new[] { (.5, .5), (.25, .5), (.75, .5), (.12, .5), (.5, .25), (.5, .75) })
        {
            var p = new Point { X = t.X + (int)(t.W * fx), Y = t.Y + (int)(t.H * fy) };
            if (Win.GetAncestor(Win.WindowFromPoint(p), 2) == t.Window) return p;
        }
        return null;
    }

    static async Task<bool> Hover(Target t, CancellationToken c)
    {
        if (!await Desk.Focus(t.Window, c) || FreePoint(t) is not { } p) return false;
        MoveMouse(p); await Task.Delay(60, c); return true;
    }

    static async Task<bool> ClickMouse(Target t, bool right, bool doubleClick, bool keepCursor, CancellationToken c)
    {
        if (!await Desk.Focus(t.Window, c) || FreePoint(t) is not { } p) return false;
        Win.GetCursorPos(out var home);
        uint down = right ? 0x0008u : 0x0002u, up = right ? 0x0010u : 0x0004u;
        SendMouse(p, down, up);
        if (doubleClick) { await Task.Delay(60, c); SendMouse(p, down, up); }
        await Task.Delay(50, c);
        if (!keepCursor) Win.SetCursorPos(home.X, home.Y);
        return true;
    }

    static Task<bool> Click(Target t, CancellationToken c) => ClickMouse(t, right: false, doubleClick: false, keepCursor: false, c);

    /// <summary>A cheap fingerprint of what a window shows, so "did it work?" has an answer.</summary>
    static string Snapshot(nint h)
    {
        var s = new System.Text.StringBuilder(); s.Append(h).Append('|').Append(Win.Title(h));
        try
        {
            var req = Uia.Auto.CreateCacheRequest(); foreach (var p in new[] { UIA_PropertyIds.UIA_NamePropertyId, UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_PropertyIds.UIA_IsEnabledPropertyId, UIA_PropertyIds.UIA_ToggleToggleStatePropertyId, UIA_PropertyIds.UIA_SelectionItemIsSelectedPropertyId, UIA_PropertyIds.UIA_ExpandCollapseExpandCollapseStatePropertyId }) req.AddProperty(p);
            var all = Uia.Auto.ElementFromHandle(h).FindAllBuildCache(TreeScope.TreeScope_Descendants, Uia.Auto.ControlViewCondition, req);
            for (int i = 0; i < Math.Min(all.Length, 600); i++) { var e = all.GetElement(i); s.Append('\n').Append(e.CachedName).Append(e.CachedControlType).Append(e.CachedIsEnabled).Append(e.GetCachedPropertyValue(UIA_PropertyIds.UIA_ToggleToggleStatePropertyId)).Append(e.GetCachedPropertyValue(UIA_PropertyIds.UIA_SelectionItemIsSelectedPropertyId)).Append(e.GetCachedPropertyValue(UIA_PropertyIds.UIA_ExpandCollapseExpandCollapseStatePropertyId)); }
        }
        catch (COMException) { }
        return Core.Ids.Hash(s.ToString());
    }

    // ---------------------------------------------------------------- programs and pages

    static readonly Dictionary<string, string> Nick = new() { ["vs code"] = "visual studio code", ["vscode"] = "visual studio code", ["code"] = "visual studio code", ["chrome"] = "google chrome", ["edge"] = "microsoft edge", ["obs"] = "obs studio", ["calc"] = "calculator", ["explorer"] = "file explorer", ["files"] = "file explorer", ["terminal"] = "terminal", ["premiere"] = "adobe premiere pro", ["photoshop"] = "adobe photoshop", ["क्रोम"] = "google chrome", ["फाइलें"] = "file explorer" };
    static List<(string Name, string Id)>? _apps; static DateTime _read;

    public static List<(string Name, string Id)> Apps()
    {
        if (_apps != null && DateTime.Now - _read < TimeSpan.FromMinutes(10)) return _apps;
        var list = new List<(string, string)>();
        var t = new Thread(() =>
        {
            dynamic sh = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")!)!;
            foreach (dynamic i in sh.NameSpace("shell:AppsFolder").Items()) list.Add(((string)i.Name, (string)i.Path));
        }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(8000); _read = DateTime.Now; return _apps = list;
    }

    public async Task<Outcome> Open(string app, CancellationToken c = default)
    {
        var q = Match.Norm(app); if (Nick.TryGetValue(q, out var full)) q = full;
        if (Desk.Find(q) is { } up && Match.Score(q, Desk.Name(up)) >= .9) { var ok = await Desk.Focus(up.Handle, c); return new(ok, ok ? $"{Desk.Name(up)} is in front." : $"{Desk.Name(up)} is open, but Windows wouldn't let me bring it forward.", ok, new { up.Title, already = true }); }
        var hits = (await Task.Run(Apps, c)).Where(a => !a.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)).Select(a => (a, s: Match.Score(q, a.Name))).Where(x => x.s >= .74).OrderByDescending(x => x.s).ThenBy(x => x.a.Name.Length).ToList();
        if (hits.Count == 0) return new(false, $"I can't find an app called {app}.");
        var pick = hits[0].a; var was = Desk.All().Select(w => w.Handle).ToHashSet();
        Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{pick.Id}") { UseShellExecute = false })?.Dispose();
        for (var w = Stopwatch.StartNew(); w.Elapsed < TimeSpan.FromSeconds(12);)
        {
            await Task.Delay(120, c);
            if (Desk.All().FirstOrDefault(x => !was.Contains(x.Handle) && !Desk.Own.Contains(x.Pid)) is { } n) return new(true, $"{pick.Name} is open.", true, new { n.Title, n.App, ms = w.ElapsedMilliseconds });
        }
        return new(true, $"I started {pick.Name}, but no window has appeared yet.", false, new { pick.Id });
    }

    public async Task<Outcome> Browse(string url, CancellationToken c = default)
    {
        if (!Uri.TryCreate(url.Contains("://") ? url : "https://" + url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return new(false, "That isn't a web address I can open.");
        var before = Desk.Front()?.Title; Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        for (int i = 0; i < 50; i++) { await Task.Delay(120, c); var f = Desk.Front(); if (f != null && f.Title != before && !Desk.Own.Contains(f.Pid)) return new(true, $"Opened {u.Host}.", true, new { f.Title }); }
        return new(true, $"I asked your browser to open {u.Host}, but I can't confirm it loaded.", false);
    }

    public static async Task<Outcome> Media(bool play, CancellationToken c = default)
    {
        if (!InputArmed) return new(false, "Nothing is playing."); // a unit test must never reach the player the owner is really using
        var m = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); var s = m.GetCurrentSession(); if (s == null) return new(false, "Nothing is playing.");
        var want = play ? global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing : global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
        if (s.GetPlaybackInfo().PlaybackStatus == want) return new(true, play ? "It's already playing." : "It's already paused.", true);
        if (!(play ? await s.TryPlayAsync() : await s.TryPauseAsync())) return new(false, "That player doesn't accept remote control.");
        for (int i = 0; i < 12; i++) { await Task.Delay(100, c); if (s.GetPlaybackInfo().PlaybackStatus == want) return new(true, play ? "Playing." : "Paused.", true, new { s.SourceAppUserModelId }); }
        return new(true, "I sent it, but the player hasn't confirmed.", false);
    }
}

/// <summary>Global keys on their own thread, so the emergency stop answers even if everything else is stuck.</summary>
public sealed class Hotkeys : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out MSG m, nint h, uint a, uint b);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] static extern bool PostThread(uint t, uint m, nint w, nint l);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint H; public uint M; public nint W, L; public uint T; public Point P; }
    uint _thread; public bool Ready { get; private set; }

    /// <param name="keys">Virtual key and action; all use Ctrl+Alt.</param>
    public Hotkeys(params (uint Vk, Action Do)[] keys)
    {
        var up = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            _thread = Win.GetCurrentThreadId(); Ready = true; for (int i = 0; i < keys.Length; i++) Ready &= RegisterHotKey(0, i + 1, 0x4003, keys[i].Vk); up.Set();
            while (GetMessage(out var m, 0, 0, 0) > 0) if (m.M == 0x312 && m.W >= 1 && m.W <= keys.Length) keys[m.W - 1].Do();
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "hotkeys" }; t.Start(); up.Wait(2000);
    }
    public void Dispose() => PostThread(_thread, 0x12, 0, 0);
}
