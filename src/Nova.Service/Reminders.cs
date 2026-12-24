using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Mind;
using Nova.Core.Planning;
using Nova.Core.Store;

namespace Nova.Service;

public sealed record Reminder(string Id, DateTimeOffset At, string Text, string Kind, string Lang);
public sealed record TimerState(string Id, string Label, double TotalSeconds, DateTimeOffset EndsAt, bool Paused, double RemainingSeconds);

/// <summary>Timers and reminders. They are saved, so one that came due while NOVA was closed is still delivered, once, and said to be late.</summary>
public sealed partial class Reminders(Kernel k)
{
    readonly Lock _gate = new(); DateTimeOffset? _next; bool _read;
    readonly Dictionary<string, double> _totals = [];
    readonly Dictionary<string, (double Total, double Remaining)> _paused = [];

    [GeneratedRegex(@"^(?:(?<h>\d+):)?(?<m>\d{1,2}):(?<s>\d{2})$")] private static partial Regex ClockSpan();
    [GeneratedRegex(@"(?<n>\d+(?:\.\d+)?)\s*(?<u>h(?:ours?|rs?)?|m(?:in(?:ute)?s?)?|s(?:ec(?:ond)?s?)?)", RegexOptions.IgnoreCase)] private static partial Regex CompactSpan();

    /// <summary>Parses a countdown duration like "5m", "90s", "1h 15m", "2:30", or "1:02:03".</summary>
    public static TimeSpan? ParseDuration(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (ClockSpan().Match(t) is { Success: true } cm)
        {
            var h = cm.Groups["h"].Success ? int.Parse(cm.Groups["h"].Value) : 0;
            var m = int.Parse(cm.Groups["m"].Value);
            var s = int.Parse(cm.Groups["s"].Value);
            var span = new TimeSpan(h, m, s);
            return span > TimeSpan.Zero ? span : null;
        }
        var found = Spans.Find(t);
        if (found is { } f && f.Span > TimeSpan.Zero) return f.Span;
        var matches = CompactSpan().Matches(t);
        if (matches.Count > 0)
        {
            double secs = 0;
            foreach (Match mt in matches)
            {
                var n = double.Parse(mt.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                var u = mt.Groups["u"].Value.ToLowerInvariant();
                secs += n * (u[0] == 'h' ? 3600 : u[0] == 'm' ? 60 : 1);
            }
            if (secs > 0) return TimeSpan.FromSeconds(secs);
        }
        return null;
    }

    static Reminder Map(Row r) => new(r.Str("id"), r.Time("at"), r.Str("text"), r.Str("kind"), r.Str("lang"));
    public List<Reminder> Waiting() => k.Db.Query("SELECT * FROM reminders WHERE state='waiting' ORDER BY at", null, Map);
    void Again() { lock (_gate) { _next = Waiting().FirstOrDefault()?.At; _read = true; } }

    void BroadcastTimer(TimerState s) => k.Pipe.Broadcast("timer.set", new
    {
        id = s.Id,
        label = s.Label,
        totalSeconds = s.TotalSeconds,
        endsAt = s.EndsAt,
        paused = s.Paused,
        remainingSeconds = s.RemainingSeconds,
    });

    public List<TimerState> ActiveTimers()
    {
        var now = k.Clock.Now;
        var rows = k.Db.Query("SELECT id,at,text,state,created FROM reminders WHERE kind='timer' AND state IN ('waiting','paused') ORDER BY at", null,
            r => (Id: r.Str("id"), At: r.Time("at"), Text: r.Str("text"), State: r.Str("state"), Created: r.Time("created")));
        var list = new List<TimerState>();
        lock (_gate)
        {
            foreach (var r in rows)
            {
                var label = r.Text.Length > 0 ? r.Text : "Timer";
                var fallbackTotal = Math.Max(1, (r.At - r.Created).TotalSeconds);
                if (r.State == "paused")
                {
                    var (tot, rem) = _paused.TryGetValue(r.Id, out var p) ? p : (fallbackTotal, Math.Max(1, (r.At - now).TotalSeconds));
                    list.Add(new(r.Id, label, tot, now.AddSeconds(rem), true, rem));
                }
                else
                {
                    var rem = Math.Max(0, (r.At - now).TotalSeconds);
                    var tot = _totals.TryGetValue(r.Id, out var t) ? Math.Max(t, rem) : Math.Max(fallbackTotal, rem);
                    list.Add(new(r.Id, label, tot, r.At, false, rem));
                }
            }
        }
        return list;
    }

    public Reminder Add(DateTimeOffset at, string text, string kind, string lang)
    {
        var now = k.Clock.Now;
        var r = new Reminder(Ids.New("rem"), at, text, kind, lang);
        k.Db.Exec("INSERT INTO reminders VALUES($Id,$At,$Text,$Kind,$Lang,'waiting',$now)", new { r.Id, r.At, r.Text, r.Kind, r.Lang, now });
        if (kind == "timer")
        {
            var total = Math.Max(1, (at - now).TotalSeconds);
            lock (_gate) { _totals[r.Id] = total; _paused.Remove(r.Id); }
            BroadcastTimer(new(r.Id, r.Text.Length > 0 ? r.Text : "Timer", total, r.At, false, total));
        }
        Again();
        return r;
    }

    public bool Cancel(string id)
    {
        var kind = k.Db.Scalar("SELECT kind FROM reminders WHERE id=$id", new { id }) as string;
        var n = k.Db.Exec("UPDATE reminders SET state='cancelled' WHERE id=$id AND state IN ('waiting','paused')", new { id });
        lock (_gate) { _totals.Remove(id); _paused.Remove(id); }
        Again();
        if (n > 0 && kind == "timer") k.Pipe.Broadcast("timer.cancel", new { id });
        return n > 0;
    }

    public TimerState? Extend(string id, TimeSpan extra)
    {
        if (extra <= TimeSpan.Zero) return null;
        var row = k.Db.Query("SELECT id,at,text,state,created FROM reminders WHERE id=$id AND kind='timer'", new { id },
            r => (Id: r.Str("id"), At: r.Time("at"), Text: r.Str("text"), State: r.Str("state"), Created: r.Time("created"))).FirstOrDefault();
        if (row.Id == null) return null;
        var now = k.Clock.Now;
        var label = row.Text.Length > 0 ? row.Text : "Timer";
        TimerState updated;
        lock (_gate)
        {
            if (row.State == "paused")
            {
                var (tot, rem) = _paused.TryGetValue(id, out var p) ? p : (Math.Max(1, (row.At - row.Created).TotalSeconds), Math.Max(1, (row.At - now).TotalSeconds));
                var newRem = rem + extra.TotalSeconds;
                var newTot = Math.Max(tot, newRem);
                _paused[id] = (newTot, newRem);
                _totals[id] = newTot;
                var ends = now.AddSeconds(newRem);
                k.Db.Exec("UPDATE reminders SET at=$ends WHERE id=$id", new { ends, id });
                updated = new(id, label, newTot, ends, true, newRem);
            }
            else
            {
                var baseAt = row.State == "waiting" && row.At > now ? row.At : now;
                var ends = baseAt + extra;
                var newRem = Math.Max(1, (ends - now).TotalSeconds);
                var prevTot = _totals.TryGetValue(id, out var t) ? t : Math.Max(1, (row.At - row.Created).TotalSeconds);
                var newTot = row.State == "waiting" && row.At > now ? Math.Max(prevTot, newRem) : newRem;
                _totals[id] = newTot;
                _paused.Remove(id);
                k.Db.Exec("UPDATE reminders SET at=$ends, state='waiting' WHERE id=$id", new { ends, id });
                updated = new(id, label, newTot, ends, false, newRem);
            }
        }
        Again();
        BroadcastTimer(updated);
        return updated;
    }

    public TimerState? TogglePause(string id, bool? paused = null, double? remainingSeconds = null)
    {
        var row = k.Db.Query("SELECT id,at,text,state,created FROM reminders WHERE id=$id AND kind='timer' AND state IN ('waiting','paused')", new { id },
            r => (Id: r.Str("id"), At: r.Time("at"), Text: r.Str("text"), State: r.Str("state"), Created: r.Time("created"))).FirstOrDefault();
        if (row.Id == null) return null;
        var now = k.Clock.Now;
        var label = row.Text.Length > 0 ? row.Text : "Timer";
        var wantPaused = paused ?? (row.State == "waiting");
        TimerState updated;
        lock (_gate)
        {
            if (wantPaused)
            {
                var rem = Math.Max(1, remainingSeconds ?? (row.State == "paused" && _paused.TryGetValue(id, out var p) ? p.Remaining : (row.At - now).TotalSeconds));
                var tot = _totals.TryGetValue(id, out var t) ? Math.Max(t, rem) : Math.Max(rem, (row.At - row.Created).TotalSeconds);
                _paused[id] = (tot, rem);
                _totals[id] = tot;
                var ends = now.AddSeconds(rem);
                k.Db.Exec("UPDATE reminders SET state='paused', at=$ends WHERE id=$id", new { ends, id });
                updated = new(id, label, tot, ends, true, rem);
            }
            else
            {
                var rem = Math.Max(1, remainingSeconds ?? (_paused.TryGetValue(id, out var p) ? p.Remaining : (row.At - now).TotalSeconds));
                var tot = _totals.TryGetValue(id, out var t) ? Math.Max(t, rem) : Math.Max(rem, (row.At - row.Created).TotalSeconds);
                _paused.Remove(id);
                _totals[id] = tot;
                var ends = now.AddSeconds(rem);
                k.Db.Exec("UPDATE reminders SET state='waiting', at=$ends WHERE id=$id", new { ends, id });
                updated = new(id, label, tot, ends, false, rem);
            }
        }
        Again();
        BroadcastTimer(updated);
        return updated;
    }

    /// <summary>Called every second. Almost always it only compares two times.</summary>
    public async Task Due()
    {
        if (!_read) Again(); var now = k.Clock.Now; lock (_gate) if (_next == null || _next > now) return;
        // While recording or in privacy mode nothing may appear on screen. It waits, and is delivered as soon as that ends.
        if (k.Attention.Mode(k.Presence).Mode is Quiet.Recording or Quiet.Privacy) return;
        var due = Waiting().Where(x => x.At <= now).ToList();
        foreach (var d in due)
        {
            k.Db.Exec("UPDATE reminders SET state='done' WHERE id=$Id", new { d.Id });
            if (d.Kind == "timer")
            {
                lock (_gate) { _totals.Remove(d.Id); _paused.Remove(d.Id); }
                k.Pipe.Broadcast("timer.done", new { id = d.Id, label = d.Text.Length > 0 ? d.Text : "Timer" });
            }
        }
        Again(); if (due.Count == 0) return;
        string Say(Reminder d) { var late = now - d.At > TimeSpan.FromMinutes(2) ? $" This was for {Phrase.Clock(d.At)}." : ""; return d.Lang == "hi" ? d.Kind == "timer" ? "समय पूरा हो गया।" + d.Text : $"याद दिला रहा हूँ: {d.Text}।" : d.Lang == "hinglish" ? d.Kind == "timer" ? "Time ho gaya. " + d.Text : $"Yaad dila raha hoon: {d.Text}." : (d.Kind == "timer" ? d.Text.Length > 0 ? $"Time's up: {d.Text}." : "Time's up." : d.Kind == "wake" ? $"Good morning. It's {Phrase.Clock(now)}." : $"Reminder: {d.Text}.") + late; }
        var text = string.Join(" ", due.Select(Say)).Trim(); k.Events.Publish("reminder.due", new { n = due.Count }); k.Sound("warn");
        // Only show the plain notice panel when something other than a live timer finished; timers already pulse in their own holographic window.
        var nonTimers = due.Where(d => d.Kind != "timer").ToList();
        if (nonTimers.Count > 0 || k.Panels <= 0)
            k.Show(new("notice", [new Agenda([.. due.Take(5).Select(d => new AgendaItem(d.Text.Length > 0 ? d.Text : d.Kind == "wake" ? "Wake up" : "Timer finished", Phrase.Clock(d.At), now - d.At > TimeSpan.FromMinutes(2) ? "Came due while I was away" : null, "warn"))], due.All(d => d.Kind == "timer") ? "Timer" : "Reminder")], null, 45));
        if (k.Voice != null && k.Attention.Mode(k.Presence).Mode is not (Quiet.Meeting or Quiet.Gaming)) await k.Voice.Say(text, due[0].Lang);
    }
}
