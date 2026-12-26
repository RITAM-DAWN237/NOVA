using System.Numerics;
using System.Text.Json;
using Nova.Core;
using Nova.Core.Mind;
using Nova.Shell;
using Nova.Shell.Interop;

namespace Nova.Spatial;

/// <summary>What happens when something is pressed, said, or reported by the core.</summary>
public sealed partial class App
{
    Vector2? _gaze, _cursor, _cursorTo; Vector2 _cursorFrom; float _cursorT, _press = -1, _markAge; (float X, float Y, float W, float H, string? L)? _mark;

    void Boot() { CloseAll(); Hud(false); _hidden = false; _greeted = false; _eye.X.Jump(_w / 2f); _eye.Y.Jump(_h * .45f); _eye.R.Jump(168); _eye.Look(0, 0); _eye.Boot(_still ? null : _s.Play("startup")); }
    void Reached(string what)
    {
        if (what == "travel") { var (x, y, r) = Rest; _eye.X.To = x; _eye.Y.To = y; _eye.R.To = r; if (!_greeted) { _greeted = true; if (_live && !_online) _askBy = _now + 25; else Demo("today"); } /* a cold core needs a few seconds; samples must not stand in for the real day */ }
        if (what == "set") Home();
        if (what == "ready") { Home(); if (_waiting is { } s) { _waiting = null; Show(s); } if (!_rest) Hud(true); }
    }
    void OpenReview() => Open(new Review(_e, _t, id => id switch
    {
        "wake" => _wakeOn, "still" => _still, "mute" => _s.Muted, "dim" => _pit.Dim, "deep" => _eye.Deep, "listen" => _eye.State == State.Listening, "speak" => _eye.State == State.Speaking, "work" => _eye.State == State.Thinking && !_eye.Deep,
        _ when id.StartsWith("type.") => (int)_t.Type == id[5] - '0', _ when id.StartsWith("show.") => Of(id[5..]) is { Leaving: < 0 }, _ => false,
    }) { Sounds = _s.Names });

    /// <summary>The explainer is going away, so its talk stops too.</summary>
    void Unguide() { if (_guiding) { _guiding = false; _cursor = _cursorTo = null; _leaveAt = 0; } if (_online) _ = Send("guide", new { closed = true }); }

    string Act(string from, string id)
    {
        _hudSince = _now;
        switch (id)
        {
            case "close": if (Of(from) is { } p) { if (p is GuidePanel) Unguide(); if (p is CameraPanel && _online) _ = Send("camera.close"); p.Dismiss(); _s.Play("dismiss"); Rects(); } break;
            case "close.last": if (_panels.LastOrDefault(x => x.Leaving < 0 && x is not Review) is { } q) { if (q is GuidePanel) Unguide(); q.Dismiss(); _s.Play("dismiss"); Rects(); } break;
            case "clear": CloseAll(false); break;
            case "clear.all": if (_hud) { CloseAll(); Hud(false); } else CloseAll(); break;
            case "hud": Hud(!_hud); break;
            case "hud.on": Hud(true); break;
            case "dim": _pit.Dim = !_pit.Dim; break;
            case "review": if (Of("review") is { Leaving: < 0 } c) { c.Dismiss(); Rects(); } else OpenReview(); break;
            case "boot": Boot(); break;
            case "talk": if (_online) _ = Send("listen"); else return "the core isn't connected"; break;
            case "type": TypeLine(); break;
            case "stop": CloseAll(false); if (_online) _ = Send("stop"); else _s.Play("warning"); break;
            case "listen": Demonstrated(State.Listening, "Nova, what's left to do today?", ""); if (_eye.State == State.Listening) _s.Play("listen"); break;
            case "speak": Demonstrated(State.Speaking, "Nova, what's left to do today?", "Two things. Finish the script first, then film it before the light goes."); break;
            case "work":
                _preview = true; _levelDemo = false; _speakTill = 0; _cap.To = 0; if (_eye.Deep) { _eye.Relax(); _s.Play("relax"); _eye.Set(State.Thinking); } else if (_eye.State == State.Thinking) _eye.Set(State.Ambient); else { _eye.Set(State.Thinking); _s.Play("activate"); } Home(); break;
            case "eye.original": _e.Original = true; break;
            case "deep" when _online: _ = Send("deepfocus", new { on = !_held }); break;
            case "deep":
                _preview = true; _levelDemo = false; _speakTill = 0; _cap.To = 0; if (_eye.Deep) { _eye.Relax(); _s.Play("relax"); _eye.Set(State.Ambient); } else { _eye.Set(State.Thinking); _eye.Deepen(_still ? null : _s.Play("advanced")); } Home(); break;
            case "approve": case "decline": if (Of("approval") is Approval a) { a.Dismiss(); Rects(); _ = Send(id, new { id = a.Key, by = "screen" }); } break;
            case "wake": if (!_online) return "the core isn't connected"; _wakeOn = !_wakeOn; _ = Send("settings.set", new { key = "voice.wake", value = _wakeOn ? "true" : "false" }); break;
            case "still": _still = !_still; _eye.Still = _still; foreach (var x in _panels) x.Still = _still; break;
            case "mute": _s.Muted = !_s.Muted; if (_s.Muted) _s.Stop(); break;
            case "exit": if (_exitAt > 0) break; CloseAll(); Hud(false); _eye.Relax(); _eye.Set(State.Ambient); if (!_still) _s.Play("shutdown"); _eye.X.To = _w / 2f; _eye.Y.To = Bottom - 118; _eye.R.To = 1; _exitAt = _now + (_still || _s.Muted ? .4 : 1.9); break;
            case "timer.pause":
                if (Of(from) is TimerPanel tp && !tp.Done)
                {
                    var rem = tp.RemainingNow();
                    var nextPaused = !tp.Paused;
                    tp.Apply(tp.Label, tp.TotalSeconds, DateTimeOffset.Now.AddSeconds(rem), nextPaused, rem);
                    if (_online) _ = Send("timer.pause", new { id = tp.Key, paused = nextPaused, remaining = rem });
                }
                break;
            case "timer.extend":
                if (Of(from) is TimerPanel tpe)
                {
                    var rem = tpe.Done ? 60 : tpe.RemainingNow() + 60;
                    var tot = tpe.Done ? 60 : Math.Max(tpe.TotalSeconds, rem);
                    tpe.Apply(tpe.Label, tot, DateTimeOffset.Now.AddSeconds(rem), tpe.Paused && !tpe.Done, rem);
                    if (_online) _ = Send("timer.extend", new { id = tpe.Key, seconds = 60 });
                }
                break;
            case "timer.cancel":
                if (Of(from) is TimerPanel tpc)
                {
                    tpc.Dismiss(); Rects(); _s.Play("dismiss");
                    if (_online) _ = Send("timer.cancel", new { id = tpc.Key });
                }
                break;
            case "camera.snapshot":
                if (Of("camera") is CameraPanel cps)
                {
                    cps.Status = "Snapshot saved.";
                    if (_online) _ = Send("camera.snapshot");
                }
                break;
            case "camera.screen":
                if (Of("camera") is CameraPanel cpsc) { cpsc.Dismiss(); Rects(); _s.Play("dismiss"); }
                _pit.Camera = false;
                if (_online) _ = Send("camera.screen");
                break;
            case "camera.close":
                if (Of("camera") is CameraPanel cpc) { cpc.Dismiss(); Rects(); _s.Play("dismiss"); }
                _pit.Camera = false;
                if (_online) _ = Send("camera.close");
                break;
            case "camera.lens_web":
                if (Of("camera") is CameraPanel cpl) cpl.Status = "Copied for Google Lens — press Ctrl+V in browser";
                if (_online) _ = Send("camera.lens_web");
                break;
            case "lens.copy":
                if (Of("lens") is LensPanel lp && _online)
                {
                    var copy = lp.Summary.Length > 0 ? $"{lp.Query}\n{lp.Summary}" : lp.Query;
                    _ = Send("lens.copy", new { text = copy });
                    _s.Play("tick");
                }
                break;
            case "upload.pick_file":
                Pickers.PickAsync(false, paths => Draw(() => DroppedFiles(paths)));
                break;
            case "upload.pick_folder":
                Pickers.PickAsync(true, paths => Draw(() => DroppedFiles(paths, "folder")));
                break;
            case "upload.clear":
                if (Of("upload") is UploadPanel upc) { upc.Items = []; upc.FileCount = upc.FolderCount = upc.MoreCount = 0; upc.TotalBytes = 0; upc.Status = "Cleared — drop a file or folder"; }
                if (_online) _ = Send("upload.clear");
                break;
            case "call.confirm":
                if (Of("call") is CallPanel cpl_) { cpl_.State = "dialing"; cpl_.Status = "Dialing via Bluetooth / Phone Link…"; }
                if (_online) _ = Send("call.confirm");
                break;
            case "call.open_app":
                if (_online) _ = Send("call.open_app");
                break;
            case "call.cancel":
                if (Of("call") is CallPanel cpc_) { cpc_.Dismiss(); Rects(); _s.Play("dismiss"); }
                if (_online) _ = Send("call.cancel");
                break;
            case "call.whatsapp":
                if (Of("call") is CallPanel cpw && _online) _ = Send("call.whatsapp", new { number = cpw.Number });
                break;
            case "deck.media.prev": if (_online) _ = Send("deck.media", new { op = "prev" }); break;
            case "deck.media.next": if (_online) _ = Send("deck.media", new { op = "next" }); break;
            case "deck.media.toggle":
                if (Of("deck") is DeckPanel dpt) dpt.Playing = !dpt.Playing;
                if (_online) _ = Send("deck.media", new { op = "toggle" });
                break;
            case "deck.vol.up":
                if (Of("deck") is DeckPanel dvu) { dvu.Volume = Math.Min(100, dvu.Volume + 8); dvu.Muted = false; }
                if (_online) _ = Send("deck.vol", new { op = "up" });
                break;
            case "deck.vol.down":
                if (Of("deck") is DeckPanel dvd) { dvd.Volume = Math.Max(0, dvd.Volume - 8); dvd.Muted = false; }
                if (_online) _ = Send("deck.vol", new { op = "down" });
                break;
            case "deck.vol.mute":
                if (Of("deck") is DeckPanel dvm) dvm.Muted = !dvm.Muted;
                if (_online) _ = Send("deck.vol", new { op = "mute" });
                break;
            case "deck.bright.up":
                if (Of("deck") is DeckPanel dbu && dbu.Brightness >= 0) dbu.Brightness = Math.Min(100, dbu.Brightness + 10);
                if (_online) _ = Send("deck.bright", new { delta = 10 });
                break;
            case "deck.bright.down":
                if (Of("deck") is DeckPanel dbd && dbd.Brightness >= 0) dbd.Brightness = Math.Max(5, dbd.Brightness - 10);
                if (_online) _ = Send("deck.bright", new { delta = -10 });
                break;
            case "deck.dark.toggle":
                if (Of("deck") is DeckPanel ddk) ddk.DarkMode = !ddk.DarkMode;
                if (_online) _ = Send("deck.dark");
                break;
            case "deck.humour.up":
                if (Of("deck") is DeckPanel dhu) dhu.Humour = Math.Min(100, dhu.Humour + 10);
                if (_online) _ = Send("deck.humour", new { delta = 10 });
                break;
            case "deck.humour.down":
                if (Of("deck") is DeckPanel dhd) dhd.Humour = Math.Max(0, dhd.Humour - 10);
                if (_online) _ = Send("deck.humour", new { delta = -10 });
                break;
            case "deck.cyber":
                if (Of("deck") is DeckPanel dcy) dcy.Cyber = !dcy.Cyber;
                _eye.Cyber = !_eye.Cyber;
                if (_online) _ = Send("cyber", new { on = _eye.Cyber });
                break;
            case "deck.normal":
                if (Of("deck") is DeckPanel dnm) dnm.Cyber = false;
                _eye.Cyber = false;
                _eye.Chess = false;
                if (_held) { _held = false; _eye.Relax(); }
                if (_online) { _ = Send("cyber", new { on = false }); _ = Send("chess", new { on = false }); _ = Send("deepfocus", new { on = false }); }
                break;
            case "study.pomo.25": if (_online) _ = Send("study.pomo", new { minutes = 25, phase = "focus" }); break;
            case "study.pomo.50": if (_online) _ = Send("study.pomo", new { minutes = 50, phase = "focus" }); break;
            case "study.pomo.break": if (_online) _ = Send("study.pomo", new { minutes = 5, phase = "break" }); break;
            case "study.flashcards": if (_online) _ = Send("study.flashcards"); else Demo("flashcards"); break;
            case "study.upload": if (_online) _ = Send("upload.open", new { mode = "file" }); else Demo("upload"); break;
            case "study.note":
                if (_online) _ = Send("study.note.pin", new { title = "Quick Study Note", body = "Say: “Pin a note with …” to keep formulas or key points right here." });
                else Demo("note");
                break;
            case "study.guard":
                if (Of("study") is StudyPanel sg) sg.GuardOn = !sg.GuardOn;
                if (_online) _ = Send("study.guard");
                break;
            case "study.exit":
                if (Of("study") is StudyPanel se) { se.Dismiss(); Rects(); }
                if (_online) _ = Send("study.exit");
                break;
            case "fc.flip":
                if (Of("flashcards") is FlashcardPanel fcf) fcf.Flipped = !fcf.Flipped;
                if (_online) _ = Send("study.fc.flip");
                break;
            case "fc.prev": if (_online) _ = Send("study.fc.step", new { delta = -1 }); break;
            case "fc.next": if (_online) _ = Send("study.fc.step", new { delta = 1 }); break;
            case "fc.got": if (_online) _ = Send("study.fc.grade", new { got = true }); break;
            case "fc.again": if (_online) _ = Send("study.fc.grade", new { got = false }); break;
            case "note.copy":
                if (Of("note") is NotePanel nc && _online) { _ = Send("study.note.copy", new { body = nc.Body }); _s.Play("tick"); }
                break;
            case "note.close":
                if (Of("note") is NotePanel ncl) { ncl.Dismiss(); Rects(); _s.Play("dismiss"); }
                if (_online) _ = Send("study.note.close");
                break;
            case "quiz.reveal": if (_online) _ = Send("quiz.reveal"); break;
            case "quiz.next": if (_online) _ = Send("quiz.next"); break;
            case "quiz.retry": if (_online) _ = Send("quiz.retry"); break;
            case "quiz.toggle": if (_online) _ = Send("quiz.toggle"); break;
            case "quiz.got": if (_online) _ = Send("quiz.answer", new { choice = "recalled", correct = true }); break;
            case "quiz.missed": if (_online) _ = Send("quiz.answer", new { choice = "missed", correct = false }); break;
            case "quiz.close":
                if (Of("quiz") is QuizPanel qcl) { qcl.Dismiss(); Rects(); _s.Play("dismiss"); }
                if (_online) _ = Send("quiz.close");
                break;
            case "cyber.copy":
                if (Of("cyber") is CyberPanel cyc && _online) { _ = Send("cyber.copy", new { text = cyc.Output }); _s.Play("tick"); }
                break;
            case "cyber.upload":
                if (_online) _ = Send("upload.open", new { mode = "file" }); else Demo("upload");
                break;
            case "cyber.exit":
                if (Of("cyber") is CyberPanel cye) { cye.Dismiss(); Rects(); _s.Play("dismiss"); }
                if (_online) _ = Send("cyber.exit");
                break;
            case "chess.mode.play": if (_online) _ = Send("chess.submode", new { mode = "play" }); break;
            case "chess.mode.coach": if (_online) _ = Send("chess.submode", new { mode = "coach" }); break;
            case "chess.mode.review": if (_online) _ = Send("chess.submode", new { mode = "review" }); break;
            case "chess.lock":
                if (Of("chess") is ChessPanel chlk) chlk.Note = "Scanning screen for 8×8 chessboard…";
                if (_online) _ = Send("chess.lock");
                break;
            case "chess.flip": if (_online) _ = Send("chess.flip"); break;
            case "chess.undo": if (_online) _ = Send("chess.undo"); break;
            case "chess.reset": if (_online) _ = Send("chess.reset"); break;
            case "chess.copy_pgn": if (_online) { _ = Send("chess.copy_pgn"); _s.Play("tick"); } break;
            case "chess.analyze":
                if (Of("chess") is ChessPanel chan) chan.Note = "Running local Stockfish analysis…";
                if (_online) _ = Send("chess.analyze");
                break;
            case "chess.upload":
                if (_online) _ = Send("upload.open", new { mode = "file" }); else Demo("upload");
                break;
            case "chess.exit":
                if (Of("chess") is ChessPanel chex) { chex.Dismiss(); Rects(); _s.Play("dismiss"); }
                if (_online) _ = Send("chess.exit");
                break;
            case "deck.open.wifi": if (_online) _ = Send("deck.open", new { page = "wifi" }); break;
            case "deck.open.bluetooth": if (_online) _ = Send("deck.open", new { page = "bluetooth" }); break;
            case "deck.open.sound": if (_online) _ = Send("deck.open", new { page = "sound" }); break;
            default:
                if (from == "cyber" && id.StartsWith("cyber.run."))
                {
                    var op = id[10..];
                    if (Of("cyber") is CyberPanel cyr) cyr.Output = $"Running {op} check…";
                    if (_online) _ = Send("cyber.run", new { op });
                }
                else if (from == "quiz" && id.StartsWith("quiz.opt.") && int.TryParse(id[9..], out var qi) && Of("quiz") is QuizPanel qp && qi >= 0 && qi < qp.Options.Length)
                {
                    if (_online) _ = Send("quiz.answer", new { choice = ((char)('A' + qi)).ToString() });
                }
                else if (from == "upload" && id.StartsWith("upload.ask.") && Of("upload") is UploadPanel upa)
                {
                    var act = id[11..];
                    if (upa.Items.Length == 0) upa.Status = "Drop or browse a file/folder first.";
                    else { upa.Status = $"Asking NOVA to {act}…"; if (_online) _ = Send("upload.ask", new { action = act }); }
                }
                else if (from == "lens" && id.StartsWith("lens.open.") && int.TryParse(id[10..], out var li) && Of("lens") is LensPanel ol && li >= 0 && li < ol.Results.Length) { if (_online) _ = Send("lens.open", new { url = ol.Results[li].Url }); }
                else if (from == "guide" && Of("guide") is GuidePanel gp && (id.StartsWith("tab.") || id.StartsWith("card."))) { var n = int.Parse(id[(id.IndexOf('.') + 1)..]); var (ta, ca) = id[0] == 't' ? (n, 0) : (gp.Tab, n); gp.Go(ta, id[0] == 't' ? -1 : ca); Touch(gp); Rects(); _s.Play("tick", .6f); if (_online) _ = Send("guide", new { tab = ta, card = ca }); }
                else if (id.StartsWith("type.") && id.Length == 6) { _t.Type = (Type)Math.Clamp(id[5] - '0', 0, 2); foreach (var x in _panels.ToArray()) { x.Build(); Touch(x); } Rects(); }
                else if (id.StartsWith("sound.")) _s.Play(id[6..]);
                else if (id.StartsWith("show.")) { if (Of(id[5..]) is { Leaving: < 0 } x) { x.Dismiss(); _s.Play("dismiss"); Rects(); } else Demo(id[5..]); }
                else if (id.StartsWith("say ")) Request(id[4..].Trim());
                else if (id.StartsWith("typing ")) { if (!_typing) TypeLine(); _typed = id[7..]; _typedAt = _typed.Length; }
                else if (id.StartsWith("snap ")) _e.Snap = id[5..];
                else if (id.StartsWith("pose ")) { var at = double.Parse(id[5..], System.Globalization.CultureInfo.InvariantCulture); _preview = true; _eye.Set(State.Thinking); if (!_eye.Deep) _eye.Deepen(() => at); else _eye.DeepClock = () => at; Home(); } // holds the change at one moment, for tests
                else if (id.StartsWith("point ")) { var g = id[6..].Split(' ').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); _leaveAt = 0; _cursor = new(g[0], g[1]); _cursorTo = null; _wheel = (int)g[2]; _wheelAge = 0; } // shows the pointer, for tests; nothing is pressed
                else if (id.StartsWith("gaze ")) { var g = id[5..].Split(' ').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); _gaze = new(g[0], g[1]); _eye.Look(g[0], g[1]); }
                else if (id.StartsWith("luma ")) { _pit.Luma = float.Parse(id[5..], System.Globalization.CultureInfo.InvariantCulture); foreach (var x in _panels) x.Luma = float.Parse(id[5..], System.Globalization.CultureInfo.InvariantCulture); }
                else if (id.StartsWith("open.")) { var w = id[5..]; if (Of(w) is not { Leaving: < 0 }) { if (w == "review") OpenReview(); else Demo(w); } }
                else if (id.StartsWith("shut.")) { if (Of(id[5..]) is { Leaving: < 0 } x) { x.Dismiss(); _s.Play("dismiss"); Rects(); } }
                else return "unknown: " + id;
                break;
        }
        Draw(() => { }); return "ok";
    }

    void Demonstrated(State s, string heard, string said) { if (_eye.State == s && _speakTill > 0) { _speakTill = _now - 1; return; } if (_eye.Deep) _eye.Relax(); _levelDemo = _preview = true; _eye.Set(s); _heard = heard; _said = said; _step = ""; _capAge = 0; _cap.To = 1; _capTill = 0; _speakTill = _now + 7; Home(); }

    /// <summary>Sample contents, always marked as such on screen. System is the exception: its values are live.</summary>
    void Demo(string what)
    {
        if (Widget(what)) return;
        var n = DateTimeOffset.Now; var d0 = new DateTimeOffset(n.Year, n.Month, n.Day, 13, 0, 0, n.Offset);
        switch (what)
        {
            case "today":
                if (_live && _online) { _ = Send("ask", new { text = "what should I do today", via = "screen", speak = false }); return; }
                Open(new Today(_e, _t) { Demo = true, Items = [new("Finish the script for “iPhone 18 review”", "3 – 5 pm", "The hook and the battery section are still open."), new("Film the b-roll", "5:30 pm", "Daylight ends at 5:50."), new("Reply to the sponsor", "by 8 pm", "They asked for a rate on Tuesday.", "warn")],
                    Line_ = new(d0, d0.AddHours(9), [new(d0.AddHours(2), d0.AddHours(4), "Finish the script"), new(d0.AddHours(4.5), d0.AddHours(5.25), "Film the b-roll"), new(d0.AddHours(7), null, "Reply to the sponsor", "warn")]) }); break;
            case "knowledge":
                if (_live && _online) { _ = Send("ask", new { text = "who was Mahatma Gandhi", via = "screen", speak = false }); return; }
                var img = Path.Combine(Assets.Root, "demo", "gandhi.jpg");
                Open(new Knowledge(_e, _t) { Demo = true, Title = "Mahatma Gandhi", Line_ = "Leader of India's independence movement", Image = File.Exists(img) ? img : null, Facts = [new("Born", "2 October 1869, Porbandar"), new("Died", "30 January 1948, New Delhi"), new("Known for", "Nonviolent resistance"), new("हिन्दी", "मोहनदास करमचंद गांधी")], Source = "Text: Wikipedia", Credit = "Photo: public domain, Wikimedia Commons" }); break;
            case "system": Open(new Instrument(_e, _t)); break;
            case "timer":
            {
                var tp = new TimerPanel(_e, _t) { Key = "demo", Demo = true };
                tp.Apply("Focus session", 90, DateTimeOffset.Now.AddSeconds(90), false);
                Open(tp); break;
            }
            case "camera":
            {
                var cp = new CameraPanel(_e, _t) { Demo = true, Status = "Preview mode — say 'open camera' for live feed" };
                cp.SetBoxes([new("Demo Object", 260, 220, 420, 520)], _now, 60);
                Open(cp); break;
            }
            case "lens":
            {
                Open(new LensPanel(_e, _t)
                {
                    Demo = true,
                    Query = "Logitech MX Master 3S",
                    Mode = "product",
                    Summary = "Ergonomic wireless mouse with 8K DPI sensor, MagSpeed wheel, and USB-C fast charging.",
                    Results =
                    [
                        new("Logitech MX Master 3S – Official Specs", "logitech.com", "8000 DPI Darkfield sensor, quiet clicks, multi-device Flow.", "https://www.logitech.com"),
                        new("MX Master 3S Review & Price Comparison", "rtings.com", "Top-rated productivity mouse with 70-day battery life.", "https://www.rtings.com"),
                    ],
                }); break;
            }
            case "upload":
            {
                var up = new UploadPanel(_e, _t) { Demo = true, Mode = "file", Status = "Preview mode — drop any file or folder" };
                Open(up); break;
            }
            case "call":
            {
                Open(new CallPanel(_e, _t) { Demo = true, Contact = "Mom", Number = "+91 98765 43210", State = "ready", Status = "Preview — click Call or WhatsApp" });
                break;
            }
            case "deck":
            {
                Open(new DeckPanel(_e, _t) { Demo = true, Track = "Interstellar – Cornfield Chase", Artist = "Hans Zimmer", AppName = "Spotify", Playing = true, HasMedia = true, Volume = 68, Brightness = 80, DarkMode = true, HasBattery = true, Battery = 84, Charging = true, Humour = 75 });
                break;
            }
            case "study":
            {
                Open(new StudyPanel(_e, _t) { Demo = true, Subject = "Maths III", Goal = "Laplace Transforms & practice", TodayMinutes = 45, SessionsDone = 2, StreakDays = 5, GuardOn = true, CardCount = 8, NextExam = "Maths III in 12d", QuizScore = "4/5" });
                break;
            }
            case "flashcards":
            {
                Open(new FlashcardPanel(_e, _t) { Demo = true, Topic = "DSA", Count = 5, Index = 0, Front = "What is the time complexity of binary search on a sorted array?", Back = "O(log n) time and O(1) iterative space.", Hits = 3, Misses = 1 });
                break;
            }
            case "note":
            {
                Open(new NotePanel(_e, _t) { Demo = true, Title = "Laplace Identities", Body = "L{1} = 1/s\nL{t^n} = n! / s^(n+1)\nL{e^(at)} = 1 / (s - a)\nL{sin(wt)} = w / (s^2 + w^2)" });
                break;
            }
            case "quiz":
            {
                Open(new QuizPanel(_e, _t) { Demo = true, Topic = "DSA", Count = 4, Index = 1, WithOptions = true, HasOptions = true, Prompt = "Which data structure uses FIFO ordering?", Options = ["Stack", "Queue", "Binary Heap", "Graph"], Answer = "Queue", Explanation = "First In, First Out.", RunCorrect = 1, RunTotal = 1 });
                break;
            }
            case "cyber":
            {
                Open(new CyberPanel(_e, _t) { Demo = true, PublicIp = "203.0.113.42", Geo = "Kolkata, West Bengal, India", LocalIp = "192.168.1.14", OpenPorts = 9, RiskPorts = 0, LanCount = 4, Output = "Hardening Audit\nFirewall: 3/3 profiles enabled\nDefender RTP: Active\nOpen TCP ports: 9 | Risk-watch: none" });
                break;
            }
            case "chess":
            {
                Open(new ChessPanel(_e, _t) { Demo = true, SubMode = "coach", WhiteAtBottom = true, BoardLocked = true, BoardSize = 512, MoveCount = 5, Opening = "Italian Game", MovesText = "1. e2e4 e7e5  2. g1f3 b8c6  3. f1c4", EvalText = "+0.38", EvalScore = 0.38f, BestMove = "f8c5", Depth = 14, EngineReady = true, Note = "Demo preview — White & Platinum Chess Mode." });
                break;
            }
            case "research":
                _s.Play("research", .8f); Open(new Research(_e, _t) { Demo = true, Question = "Does the new phone slow down?", Finding = "It slows by about a fifth after ten minutes of 4K recording. Short clips are unaffected.", From = [("Lab test", "Frame rate drops after 10 minutes at 25 °C", true), ("Owner forum", "Says it never slows; no test given", false), ("Maker's notes", "Thermal limit applies above 4K 60", true)] }); break;
            case "steps":
                Open(new Steps(_e, _t) { Demo = true, Title = "Play the latest video", Items = ["Open Chrome", "Go to YouTube", "Find the channel", "Start the newest upload"] }); _demoSteps = 4; _demoAt = _now + 2.0; _s.Play("task", .7f); Demonstrate(0); break;
        }
    }

    bool StepTask(float dt)
    {
        var m = false;
        if (_demoSteps > 0)
        {
            m = true; if (Of("steps") is not Steps { Leaving: < 0 } s) { _demoSteps = 0; _mark = null; _cursor = _cursorTo = null; }
            else if (_now > _demoAt) { s.At++; _demoSteps--; _demoAt = _now + 1.2; if (_demoSteps == 0) { _s.Play("done"); _mark = null; _cursor = _cursorTo = null; s.Until = _now + 6; } else { _s.Play("tick"); Demonstrate(s.At); } }
        }
        if (_cursorTo is { } to) { _cursorT += dt; var q = Mo.Ease(_cursorT / .7f); _cursor = Vector2.Lerp(_cursorFrom, to, q) + new Vector2(0, -28 * MathF.Sin(q * MathF.PI)); m = true; if (_cursorT >= .7f) _cursorTo = null; }
        if (_cursor != null || _mark != null || _leaveAt > 0) { m = true; _wheelAge += dt; if (_leaveAt > 0 && _now > _leaveAt) { _leaveAt = 0; _mark = null; _cursor = _cursorTo = null; _wheel = 0; } }
        if (_held) { if (_eye.State != State.Ambient || _eye.Changing) _heldAt = _now; var was = _eye.Parked; _eye.Parked = _now - _heldAt > 20; var rest = Resting; if (rest != _rested) { _rested = rest; Home(); m = true; } m |= was != _eye.Parked || !rest; } else _eye.Parked = _rested = false;
        if (_press >= 0) { m = true; if ((_press += dt) > .5f) _press = -1; }
        if (_mark != null) { _markAge += dt; m |= _markAge < .6f; }
        return m;
    }

    /// <summary>Points at the window really in front, so the frame and pointer are judged on real apps. Nothing is clicked.</summary>
    void Demonstrate(int i)
    {
        var h = Native.GetForegroundWindow(); if (h == 0 || !Native.GetWindowRect(h, out var r) || r.Width < 300 || r.Height < 200) r = new RECT { Left = 400, Top = 200, Right = 1400, Bottom = 800 };
        float x = Math.Max(10, r.Left), y = Math.Max(10, r.Top), w = Math.Min(_w - 10, r.Right) - x, hh = Math.Min(Bottom - 4, r.Bottom) - y;
        (float X, float Y, float W, float H, string L)[] a = [(x, y, w, hh, "Window in front"), (x + w * .30f, y + 8, w * .36f, 34, "Address"), (x + w * .34f, y + hh * .30f, w * .30f, hh * .26f, "Channel"), (x + w * .40f, y + hh * .42f, w * .20f, hh * .18f, "Newest upload")]; var t = a[Math.Min(i, 3)];
        _mark = t; _markAge = 0; _cursorFrom = _cursor ?? new(_eye.X.V, _eye.Y.V); _cursorTo = new(t.X + t.W * .5f, t.Y + t.H * .55f); _cursorT = 0;
    }

    // ---- NOVA's own pointer, so it is never confused with yours, and the frame around whatever it is working on ----
    static Vtx[] Unit() => [new(new(0, -.5f, 0), -Vector3.UnitZ, new(0, 0)), new(new(1, -.5f, 0), -Vector3.UnitZ, new(1, 0)), new(new(0, .5f, 0), -Vector3.UnitZ, new(0, 1)), new(new(0, .5f, 0), -Vector3.UnitZ, new(0, 1)), new(new(1, -.5f, 0), -Vector3.UnitZ, new(1, 0)), new(new(1, .5f, 0), -Vector3.UnitZ, new(1, 1))];
    static Vtx[] Dart()
    {
        Vector3 tip = new(0, 0, 0), l = new(5, 31, 4), r = new(25, 20, 4), b = new(12.5f, 20.5f, -5); var v = new List<Vtx>();
        void T(Vector3 x, Vector3 y, Vector3 z) { var n = Vector3.Normalize(Vector3.Cross(y - x, z - x)); if (n.Z > 0) n = -n; v.AddRange([new(x, n, default), new(y, n, default), new(z, n, default)]); }
        T(tip, b, l); T(tip, r, b); return [.. v];
    }
    bool _held, _rested; double _heldAt, _leaveAt; float _wheelAge; int _wheel; string _markKind = "box";
    /// <summary>With Deep Focus left on and nothing going on, the eye goes back to its small place, still glowing gold.</summary>
    bool Resting => _held && _eye.State == State.Ambient && !_eye.Changing && _now - _heldAt > 5;
    static double Cued(double t) { (double C, double E)[] k = [(0, 0), (.55, Cue.Unlock), (.75, Cue.DeepCage[0]), (.93, Cue.DeepCage[1]), (1.10, Cue.DeepCage[2]), (1.22, Cue.Spin), (2.12, Cue.Peak), (2.97, Cue.DeepEnd)]; for (int i = 1; i < k.Length; i++) if (t < k[i].C) return k[i - 1].E + (t - k[i - 1].C) / (k[i].C - k[i - 1].C) * (k[i].E - k[i - 1].E); return Cue.DeepEnd + t - 2.97; }
    void DeepFocusMode(bool on, string? clip, float gain)
    {
        _preview = _levelDemo = false; _speakTill = 0; _heldAt = _now; _hudSince = _now; if (!on) { _held = false; if (_eye.Deep) { _eye.Relax(); _s.Play("relax"); } Home(); return; }
        _held = true; _cap.To = 0; _said = _step = ""; if (_eye.Deep) _eye.Relax(); Func<double>? t = null; var own = false; try { own = clip != null && _s.Load("owner.deepfocus", clip); } catch (IOException e) { Log.Error("clip", e); }
        if (own) { _s.Stop(); var c = _s.Play("owner.deepfocus", Math.Min(2, gain / Math.Max(.05f, _s.Volume))); t = () => Cued(c()); } else t = _s.Play("advanced"); _eye.Deepen(_still ? null : t); Home();
    }
    void Pointer()
    {
        _e.Layer(); float away = _leaveAt > 0 ? Mo.Sat((float)(_leaveAt - _now) / .35f) : 1;
        if (_mark is { } k)
        {
            var q = Mo.Out(_markAge / .45f); float o = (1 - q) * 40, x = k.X - o, y = k.Y - o, w = k.W + 2 * o, h = k.H + 2 * o, arm = Math.Min(34, Math.Min(w, h) * .3f); var c = Tone.Cyan.Al(q * away);
            void L(float ax, float ay, float bx, float by) { float dx = bx - ax, dy = by - ay, len = MathF.Sqrt(dx * dx + dy * dy); _e.Put(Fx.Line, _e.Shape("line", Unit), Matrix4x4.CreateScale(len, 18, 1) * Matrix4x4.CreateRotationZ(MathF.Atan2(dy, dx)) * Matrix4x4.CreateTranslation(ax, ay, 0), c, new(1, .35f, 0, 0), new(len, 18, 2.4f, 0)); }
            foreach (var (px, py, sx, sy) in new[] { (x, y, 1, 1), (x + w, y, -1, 1), (x, y + h, 1, -1), (x + w, y + h, -1, -1) }) { L(px, py, px + arm * sx, py); L(px, py, px, py + arm * sy); }
            if (_markKind == "look") { var u = _markAge / .8f; if (u < 1) { float sy = k.Y + k.H * Mo.Ease(u); c = Tone.Cyan.Al(.8f * MathF.Sin(u * MathF.PI)); L(k.X, sy, k.X + k.W, sy); } } // one pass down the window, as it is read
            if (k.L is { Length: > 0 } s && away > .3f) { var b = _t.Set(s, Role.Label, 15, 420, 1); float by = y > 44 ? y - 36 : y + h + 60 < Bottom ? y + h + 10 : y + 12, bx = x + 6; _e.Quad(Fx.Glass, bx, by, b.W + 26, 28, Tone.Ice.Al(q), new(q, 0, .78f, 9), new(b.W + 26, 28, 1, 0)); _e.Quad(Fx.Text, bx + 12 - Words.Pad, by + 4 - Words.Pad, b.TexW, b.TexH, Tone.Ice.Al(q), new(1, .4f, 0, 0), new(b.TexW, b.TexH, 0, 0), tex: b.View, z: -1); }
        }
        if (_cursor is not { } p) return; _e.Layer(); var red = _eye.Red; var hue = Vector4.Lerp(Tone.Cyan, Tone.Crimson, red); var beat = .5f + .5f * MathF.Sin((float)(_now % 100) * 5.2f);
        _e.Quad(Fx.Disc, p.X - 58, p.Y - 58, 116, 116, Tone.Black.Al(.34f * away), new(34, 1, 0, 0), new(116, 0, 0, 0)); // reads on a white page as well as a dark one
        _e.Quad(Fx.Glow, p.X - 62, p.Y - 62, 124, 124, hue.Al((.42f + .16f * beat) * away));
        _e.Quad(Fx.Arc, p.X - 60, p.Y - 60, 120, 120, hue.Al(.85f * away), new(24 + 2 * beat, 2.2f, (float)(_now % 100) * .22f, .62f), new(120, .8f, 0, 0));
        if (_press >= 0) { var u = _press / .5f; _e.Quad(Fx.Arc, p.X - 90, p.Y - 90, 180, 180, hue.Al((1 - u) * away), new(10 + 66 * Mo.Out(u), 4, 0, 1), new(180, 1, 0, 0)); }
        if (_wheel != 0 && _wheelAge < 1.1f) for (int i = 0; i < 3; i++)
        {
            var u = (_wheelAge * 1.9f + i / 3f) % 1; float y = p.Y + _wheel * (34 + 46 * u), o = MathF.Sin(u * MathF.PI) * away * Mo.Sat((1.1f - _wheelAge) / .25f);
            void Leg(float dx) { float ax = p.X, ay = y + _wheel * 9, bx = p.X + dx, by = y, ex = bx - ax, ey = by - ay, len = MathF.Sqrt(ex * ex + ey * ey); _e.Put(Fx.Line, _e.Shape("line", Unit), Matrix4x4.CreateScale(len, 18, 1) * Matrix4x4.CreateRotationZ(MathF.Atan2(ey, ex)) * Matrix4x4.CreateTranslation(ax, ay, 0), hue.Al(o), new(1, .5f, 0, 0), new(len, 18, 3, 0)); } Leg(-15); Leg(15);
        }
        _e.Put(Fx.Metal, _e.Shape("dart", Dart), Matrix4x4.CreateScale((_press is >= 0 and < .12f ? .88f : 1) * 1.35f * Math.Max(.01f, away)) * Matrix4x4.CreateRotationY(.28f) * Matrix4x4.CreateTranslation(p.X, p.Y, -20), Vector4.Lerp(new(.30f, .66f, 1, 1), new(1, .22f, .20f, 1), red), new(1, 1.1f, .25f, 0));
        if (away > .5f) { var b = _t.Set("NOVA", Role.Label, 13, 120, 1); float x = Math.Min(p.X + 30, _w - b.W - 34), y = p.Y + 40 < Bottom ? p.Y + 34 : p.Y - 58; _e.Quad(Fx.Glass, x, y, b.W + 20, 23, Tone.Ice, new(1, 0, .86f, 7), new(b.W + 20, 23, 1, 0)); _e.Quad(Fx.Text, x + 10 - Words.Pad, y + 3 - Words.Pad, b.TexW, b.TexH, Tone.Ice, new(1, .4f, 0, 0), new(b.TexW, b.TexH, 0, 0), tex: b.View, z: -1); }
    }

    // ---- what the core reports ----
    void Event(string n, JsonElement d)
    {
        if (n is not ("sound" or "volume")) _hudSince = _now;
        switch (n)
        {
            case "scene": Prepare(d.GetProperty("scene").Deserialize<Scene>(Json.Options)!); break;
            case "clear": CloseAll(false); break;
            case "panels": Act("voice", d.Str("op") ?? ""); break;
            case "core":
                _preview = false;
                switch (d.Str("state"))
                {
                    case "open": _step = d.Str("step") ?? ""; _levelDemo = false; _eye.Set(State.Thinking); break;
                    case "deep": _step = d.Str("step") ?? ""; _levelDemo = false; _eye.Set(State.Thinking); if (!_eye.Deep) _eye.Deepen(_still ? null : _s.Play("advanced")); break;
                    case "close": case "cut": _step = ""; if (_eye.Deep && !_held) { _eye.Relax(); _s.Play("relax"); } if (_eye.State == State.Thinking) _eye.Set(State.Ambient); break;
                }
                if (_step.Length > 0) { _said = ""; _capAge = 0; _cap.To = 1; _capTill = 0; } else if (_said.Length == 0) _cap.To = 0; Home(); break;
            case "task": TaskNow(d.Str("title") ?? "", d.TryGetProperty("items", out var its) ? [.. its.EnumerateArray().Select(x => x.GetString() ?? "")] : [], (int)(d.Num("at") ?? 0), d.Str("state") ?? "working"); break;
            case "sound": if (!_hidden && Map(d.Str("name")) is { } s) _s.Play(s); break;
            case "volume": _s.Volume = (float)(d.Num("interface") ?? _s.Volume); _s.Muted = d.Bool("mute") ?? _s.Muted; break;
            case "mood":
            {
                _levelDemo = _preview = false; _speakTill = 0; var st = d.Str("mood")?.ToLowerInvariant() switch { "listening" => State.Listening, "thinking" => State.Thinking, "speaking" => State.Speaking, _ => State.Ambient }; _eye.Set(st);
                if (st == State.Ambient) { if (_cap.To > 0) _capTill = (float)_now + 2.5f; } else { _capTill = 0; if (st == State.Listening) { _heard = _said = _step = ""; _cap.To = 0; } } Home(); break;
            }
            case "level": _levelTo = Mo.Sat((float)(d.Num("v") ?? 0) * 1.4f); break;
            case "mic": _mic = d.Bool("open") == true; break;
            case "vision": _vision = d.Bool("on") == true; break;
            case "caption":
            {
                var t = d.Str("text") ?? ""; var more = d.Bool("more") == true; if (d.Str("who") == "owner") { _heard = more ? _heard + t : t; _said = ""; } else { _said = more ? _said + t : t; _step = ""; if (!more) _capAge = 0; }
                _cap.To = 1; _capTill = (float)_now + 9; Home(); break;
            }
            case "hide": _hidden = d.Bool("on") == true; if (_hidden) { if (_typing) Ui(() => CloseLine(true)); CloseAll(); _s.Stop(); } break;
            case "eye": _e.Original = true; break;
            case "deepfocus": DeepFocusMode(d.Bool("on") == true, d.Str("clip"), (float)(d.Num("gain") ?? .9)); break;
            case "cyber":
            {
                var cyberOn = d.Bool("on") == true;
                if (cyberOn && _held) { _held = false; _eye.Relax(); }
                _eye.Cyber = cyberOn;
                if (cyberOn) _eye.Chess = false;
                if (Of("deck") is DeckPanel cyDeck) cyDeck.Cyber = cyberOn;
                _s.Play(cyberOn ? "activate" : "relax");
                Home();
                break;
            }
            case "chess":
            {
                var chessOn = d.Bool("on") == true;
                if (chessOn && _held) { _held = false; _eye.Relax(); }
                _eye.Chess = chessOn;
                if (chessOn) { _eye.Cyber = false; if (Of("deck") is DeckPanel chDeck) chDeck.Cyber = false; }
                _s.Play(chessOn ? "activate" : "relax");
                Home();
                break;
            }
            case "pointer.scroll": _leaveAt = 0; _wheel = d.Bool("down") == true ? 1 : -1; _wheelAge = 0; break;
            case "pointer.move": if (_hud) Hud(false); _leaveAt = 0; _cursorFrom = _cursor ?? new(_eye.X.V, _eye.Y.V); _cursorTo = new((float)d.Num("x")!, (float)d.Num("y")!); _cursorT = 0; break;
            case "pointer.press": _press = 0; break;
            case "pointer.mark": if (_hud) Hud(false); _leaveAt = 0; _markKind = d.Str("kind") ?? "box"; _mark = ((float)d.Num("x")!, (float)d.Num("y")!, (float)d.Num("w")!, (float)d.Num("h")!, d.Str("label")); _markAge = 0; break;
            case "pointer.clear": if (d.Bool("now") == true) { _leaveAt = 0; _mark = null; _cursor = _cursorTo = null; } else if (_cursor != null || _mark != null) _leaveAt = _now + (_cursor != null ? 1.8 : Math.Max(.35, 1.0 - _markAge)); break; // it lingers a moment, so the owner sees where it worked
            case "timer.set": UpsertTimer(d); break;
            case "timer.cancel": if (d.Str("id") is { Length: > 0 } tid && Of("timer." + tid) is { Leaving: < 0 } tp) { tp.Dismiss(); Rects(); _s.Play("dismiss"); } break;
            case "timer.done": if (d.Str("id") is { Length: > 0 } did && Of("timer." + did) is TimerPanel dtp) { dtp.MarkDone(); dtp.Until = _now + 22; _s.Play("warning"); } break;
            case "camera.state":
            {
                var open = d.Bool("open") == true;
                _pit.Camera = open;
                var err = d.Str("error");
                if (open)
                {
                    var cp = Of("camera") as CameraPanel ?? (CameraPanel)Open(new CameraPanel(_e, _t));
                    cp.Error = null;
                    cp.Active = true;
                    cp.Status = d.Str("device") is { Length: > 0 } dv ? $"Live · {dv}" : "Streaming to Gemini Vision";
                }
                else if (!string.IsNullOrEmpty(err))
                {
                    var cp = Of("camera") as CameraPanel ?? (CameraPanel)Open(new CameraPanel(_e, _t));
                    cp.Error = err;
                    cp.Active = false;
                }
                else if (Of("camera") is CameraPanel { Leaving: < 0, Demo: false } closeCam)
                {
                    closeCam.Dismiss();
                    Rects();
                }
                break;
            }
            case "camera.frame":
                if (d.Str("path") is { Length: > 0 } camPath && Of("camera") is CameraPanel { Leaving: < 0 } camP)
                    camP.QueueFrame(camPath, (int)(d.Num("seq") ?? 0));
                break;
            case "camera.boxes":
                if (Of("camera") is CameraPanel { Leaving: < 0 } boxP && d.TryGetProperty("boxes", out var barr) && barr.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<HudBox>();
                    foreach (var it in barr.EnumerateArray())
                        if (it.Str("label") is { Length: > 0 } lb)
                            list.Add(new HudBox(lb, (float)(it.Num("x") ?? 0), (float)(it.Num("y") ?? 0), (float)(it.Num("w") ?? 100), (float)(it.Num("h") ?? 100)));
                    boxP.SetBoxes([.. list], _now, 12);
                }
                break;
            case "lens.result":
            {
                var hits = new List<LensCard>();
                if (d.TryGetProperty("results", out var rarr) && rarr.ValueKind == JsonValueKind.Array)
                    foreach (var it in rarr.EnumerateArray())
                        if (it.Str("title") is { Length: > 0 } rt && it.Str("url") is { Length: > 0 } ru)
                            hits.Add(new LensCard(rt, it.Str("domain") ?? "", it.Str("snippet") ?? "", ru));
                var img = d.Str("image");
                Open(new LensPanel(_e, _t)
                {
                    Image = img,
                    Query = d.Str("query") ?? "Lens Search",
                    Mode = d.Str("mode") ?? "info",
                    Summary = d.Str("summary") ?? "",
                    Results = [.. hits],
                });
                _s.Play("reveal");
                break;
            }
            case "upload.show":
            {
                var mode = d.Str("mode") == "folder" ? "folder" : "file";
                var up = Of("upload") as UploadPanel ?? (UploadPanel)Open(new UploadPanel(_e, _t) { Mode = mode });
                up.Mode = mode;
                if (up.Items.Length == 0) up.Status = mode == "folder" ? "Drop a folder or click Browse Folder" : "Drop file(s) or click Browse File";
                _s.Play("reveal");
                break;
            }
            case "upload.state":
                ApplyUploadState(d);
                break;
            case "upload.hide":
                if (Of("upload") is { Leaving: < 0 } hu) { hu.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "call.show":
            case "call.state":
            {
                var cp = Of("call") as CallPanel ?? (CallPanel)Open(new CallPanel(_e, _t));
                cp.Contact = d.Str("contact") ?? "Phone Call";
                cp.Number = d.Str("number") ?? "";
                cp.State = d.Str("state") ?? "ready";
                cp.Status = d.Str("status") ?? "Confirm to dial via Bluetooth / Phone Link";
                cp.Until = cp.State == "dialing" ? _now + 18 : double.MaxValue;
                if (n == "call.show") _s.Play("reveal");
                break;
            }
            case "call.hide":
                if (Of("call") is { Leaving: < 0 } hc) { hc.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "deck.show":
            case "deck.state":
            {
                var dp = Of("deck") as DeckPanel ?? (n == "deck.show" ? (DeckPanel)Open(new DeckPanel(_e, _t)) : null);
                if (dp != null)
                {
                    dp.Track = d.Str("track") ?? "Nothing playing";
                    dp.Artist = d.Str("artist") ?? "";
                    dp.AppName = d.Str("app") ?? "";
                    dp.Playing = d.Bool("playing") == true;
                    dp.HasMedia = d.Bool("hasMedia") == true;
                    dp.Volume = (int)(d.Num("volume") ?? dp.Volume);
                    dp.Muted = d.Bool("muted") == true;
                    dp.Brightness = (int)(d.Num("brightness") ?? -1);
                    dp.DarkMode = d.Bool("darkMode") != false;
                    dp.Battery = (int)(d.Num("battery") ?? -1);
                    dp.Charging = d.Bool("charging") == true;
                    dp.HasBattery = d.Bool("hasBattery") == true;
                    dp.Humour = (int)(d.Num("humour") ?? dp.Humour);
                    dp.Cyber = d.Bool("cyber") ?? dp.Cyber;
                    if (n == "deck.show") _s.Play("reveal");
                }
                break;
            }
            case "deck.humour":
                if (Of("deck") is DeckPanel dhp) dhp.Humour = (int)(d.Num("level") ?? dhp.Humour);
                break;
            case "deck.hide":
                if (Of("deck") is { Leaving: < 0 } hd) { hd.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "study.show":
            case "study.state":
            {
                var sp = Of("study") as StudyPanel ?? (n == "study.show" ? new StudyPanel(_e, _t) : null);
                if (sp != null)
                {
                    sp.Subject = d.Str("subject") ?? "General Study";
                    sp.Goal = d.Str("goal") ?? "Focused session";
                    sp.TodayMinutes = (int)(d.Num("todayMinutes") ?? 0);
                    sp.SessionsDone = (int)(d.Num("sessionsDone") ?? 0);
                    sp.StreakDays = (int)(d.Num("streakDays") ?? 0);
                    sp.GuardOn = d.Bool("guardOn") != false;
                    sp.Phase = d.Str("phase") ?? "idle";
                    sp.CardCount = (int)(d.Num("cardCount") ?? 0);
                    sp.NextExam = d.Str("nextExam") ?? "";
                    sp.QuizScore = d.Str("quizScore") ?? "";
                    if (Of("study") != sp) { Open(sp); _s.Play("reveal"); }
                }
                break;
            }
            case "study.hide":
                if (Of("study") is { Leaving: < 0 } hst) { hst.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "flashcards.show":
            case "flashcards.state":
            {
                var fp = Of("flashcards") as FlashcardPanel ?? (n == "flashcards.show" ? new FlashcardPanel(_e, _t) : null);
                if (fp != null)
                {
                    fp.Count = (int)(d.Num("count") ?? 0);
                    fp.Index = (int)(d.Num("index") ?? 0);
                    fp.Flipped = d.Bool("flipped") == true;
                    fp.Topic = d.Str("topic") ?? "Study";
                    fp.Front = d.Str("front") ?? "";
                    fp.Back = d.Str("back") ?? "";
                    fp.Hits = (int)(d.Num("hits") ?? 0);
                    fp.Misses = (int)(d.Num("misses") ?? 0);
                    if (Of("flashcards") != fp) { Open(fp); _s.Play("reveal"); }
                }
                break;
            }
            case "flashcards.hide":
                if (Of("flashcards") is { Leaving: < 0 } hfc) { hfc.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "note.show":
            {
                var np = Of("note") as NotePanel ?? new NotePanel(_e, _t);
                np.Title = d.Str("title") ?? "Study Note";
                np.Body = d.Str("body") ?? "";
                if (Of("note") != np) Open(np); else np.Build();
                _s.Play("reveal");
                break;
            }
            case "note.hide":
                if (Of("note") is { Leaving: < 0 } hn) { hn.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "quiz.show":
            case "quiz.state":
            {
                var qp = Of("quiz") as QuizPanel ?? (n == "quiz.show" ? new QuizPanel(_e, _t) : null);
                if (qp != null)
                {
                    var wasFin = qp.Finished;
                    var wasOpts = qp.WithOptions;
                    qp.Topic = d.Str("topic") ?? "Quiz";
                    qp.Count = (int)(d.Num("count") ?? 0);
                    qp.Index = (int)(d.Num("index") ?? 0);
                    qp.WithOptions = d.Bool("withOptions") != false;
                    qp.HasOptions = d.Bool("hasOptions") == true;
                    qp.Revealed = d.Bool("revealed") == true;
                    qp.Finished = d.Bool("finished") == true;
                    qp.RunCorrect = (int)(d.Num("runCorrect") ?? 0);
                    qp.RunTotal = (int)(d.Num("runTotal") ?? 0);
                    qp.Prompt = d.Str("prompt") ?? "";
                    qp.Answer = d.Str("answer") ?? "";
                    qp.Explanation = d.Str("explanation") ?? "";
                    qp.UserAnswer = d.Str("userAnswer") ?? "";
                    qp.Correct = d.TryGetProperty("correct", out var cv) && cv.ValueKind is JsonValueKind.True or JsonValueKind.False ? cv.GetBoolean() : null;
                    qp.Options = d.TryGetProperty("options", out var oa) && oa.ValueKind == JsonValueKind.Array ? [.. oa.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
                    qp.WeakTopics = d.TryGetProperty("weakTopics", out var wa) && wa.ValueKind == JsonValueKind.Array ? [.. wa.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
                    qp.Marks = d.TryGetProperty("marks", out var ma) && ma.ValueKind == JsonValueKind.Array ? [.. ma.EnumerateArray().Select(x => x.ValueKind is JsonValueKind.True ? true : x.ValueKind is JsonValueKind.False ? false : (bool?)null)] : [];
                    if (Of("quiz") != qp) { Open(qp); _s.Play("reveal"); }
                    else if (wasFin != qp.Finished || wasOpts != qp.WithOptions) { qp.Build(); Touch(qp); Rects(); }
                }
                break;
            }
            case "quiz.hide":
                if (Of("quiz") is { Leaving: < 0 } hq) { hq.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "cyber.show":
            case "cyber.state":
            {
                var cyp = Of("cyber") as CyberPanel ?? (n == "cyber.show" ? new CyberPanel(_e, _t) : null);
                if (cyp != null)
                {
                    cyp.PublicIp = d.Str("publicIp") ?? cyp.PublicIp;
                    cyp.Geo = d.Str("geo") ?? cyp.Geo;
                    cyp.LocalIp = d.Str("localIp") ?? cyp.LocalIp;
                    cyp.OpenPorts = (int)(d.Num("openPorts") ?? cyp.OpenPorts);
                    cyp.RiskPorts = (int)(d.Num("riskPorts") ?? cyp.RiskPorts);
                    cyp.LanCount = (int)(d.Num("lanCount") ?? cyp.LanCount);
                    cyp.Output = d.Str("output") ?? cyp.Output;
                    if (Of("cyber") != cyp) { Open(cyp); _s.Play("reveal"); }
                }
                break;
            }
            case "cyber.hide":
                if (Of("cyber") is { Leaving: < 0 } hcy) { hcy.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            case "chess.show":
            case "chess.state":
            {
                var chp = Of("chess") as ChessPanel ?? (n == "chess.show" ? new ChessPanel(_e, _t) : null);
                if (chp != null)
                {
                    chp.SubMode = d.Str("subMode") ?? chp.SubMode;
                    chp.WhiteAtBottom = d.Bool("whiteAtBottom") ?? chp.WhiteAtBottom;
                    chp.BoardLocked = d.Bool("boardLocked") ?? chp.BoardLocked;
                    chp.BoardSize = (int)(d.Num("boardSize") ?? chp.BoardSize);
                    chp.Opening = d.Str("opening") ?? chp.Opening;
                    chp.MoveCount = (int)(d.Num("moveCount") ?? chp.MoveCount);
                    chp.MovesText = d.Str("movesText") ?? chp.MovesText;
                    chp.EvalText = d.Str("evalText") ?? chp.EvalText;
                    chp.EvalScore = (float)(d.Num("evalScore") ?? chp.EvalScore);
                    chp.BestMove = d.Str("bestMove") ?? chp.BestMove;
                    chp.Depth = (int)(d.Num("depth") ?? chp.Depth);
                    chp.EngineReady = d.Bool("engineReady") ?? chp.EngineReady;
                    chp.Note = d.Str("note") ?? chp.Note;
                    if (Of("chess") != chp) { Open(chp); _s.Play("reveal"); }
                }
                break;
            }
            case "chess.hide":
                if (Of("chess") is { Leaving: < 0 } hch) { hch.Dismiss(); Rects(); _s.Play("dismiss"); }
                break;
            // These wait their turn behind the window itself, which is read from disk first.
            case "guide.at" or "guide.rest" when !_inTurn: Disk(n, () => Draw(() => { _inTurn = true; try { Event(n, d); } finally { _inTurn = false; } })); break;
            case "guide.at": if (Of("guide") is GuidePanel { Leaving: < 0 } gp) { gp.Talking = true; var t0 = gp.Tab; gp.Go((int)(d.Num("tab") ?? 0), (int)(d.Num("card") ?? -1)); if (gp.Tab != t0) { _s.Play("tick", .6f); Touch(gp); Rects(); } Lead(); } break;
            case "guide.rest": if (Of("guide") is GuidePanel g2) g2.Talking = false; if (_guiding) { _guiding = false; _cursorTo = null; _leaveAt = _now + .9; } break;
            case "quit": _stop = true; _core.Dispose(); _s.Play("shutdown"); Ui(() => Native.PostQuitMessage(0)); break;
        }
    }
    bool _guiding, _inTurn;
    /// <summary>Takes the pointer to what is being talked about. It moves over NOVA's own window only, and never touches the owner's mouse.</summary>
    void Lead() { if (Of("guide") is not GuidePanel { Leaving: < 0 } p || p.Spot() is not { } at) return; _guiding = true; _mark = null; _leaveAt = 0; _cursorFrom = _cursor ?? new(_eye.X.V, _eye.Y.V); _cursorTo = new(p.X.To + at.X, p.Y.To + at.Y); _cursorT = 0; }
    void DroppedFiles(string[] paths, string? mode = null)
    {
        if (paths.Length == 0) return;
        var up = Of("upload") as UploadPanel ?? (UploadPanel)Open(new UploadPanel(_e, _t));
        up.Status = $"Loading {paths.Length} item{(paths.Length == 1 ? "" : "s")}…";
        if (mode != null) up.Mode = mode;
        if (_online) _ = Send("upload.load", new { paths, mode });
    }
    void ApplyUploadState(JsonElement d)
    {
        var up = Of("upload") as UploadPanel ?? (UploadPanel)Open(new UploadPanel(_e, _t));
        var list = new List<UploadListItem>();
        if (d.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var it in arr.EnumerateArray())
                if (it.Str("name") is { Length: > 0 } nm)
                    list.Add(new(nm, it.Str("kind") ?? "file", (long)(it.Num("size") ?? 0), it.Str("note")));
        up.Mode = d.Str("mode") ?? up.Mode;
        up.Items = [.. list];
        up.FileCount = (int)(d.Num("fileCount") ?? 0);
        up.FolderCount = (int)(d.Num("folderCount") ?? 0);
        up.MoreCount = (int)(d.Num("more") ?? 0);
        up.TotalBytes = (long)(d.Num("totalBytes") ?? 0);
        up.Status = up.FileCount == 0 && up.FolderCount == 0
            ? "Drag & drop files or folders here"
            : "Ready — click Summarize, Solve, Explain, or Find Bugs";
    }
    void UpsertTimer(JsonElement d)
    {
        if (d.Str("id") is not { Length: > 0 } id) return;
        var label = d.Str("label") ?? "Timer";
        var total = Math.Max(1, d.Num("totalSeconds") ?? 60);
        var paused = d.Bool("paused") == true;
        var rem = d.Num("remainingSeconds");
        var endsAt = d.TryGetProperty("endsAt", out var ev) && DateTimeOffset.TryParse(ev.ToString(), out var parsed)
            ? parsed
            : DateTimeOffset.Now.AddSeconds(rem ?? total);
        if (Of("timer." + id) is TimerPanel { Leaving: < 0 } existing)
        {
            existing.Apply(label, total, endsAt, paused, rem);
            return;
        }
        var panel = new TimerPanel(_e, _t) { Key = id };
        panel.Apply(label, total, endsAt, paused, rem);
        Open(panel);
    }
    static string? Map(string? n) => n switch { "listen" => "listen", "heard" => "wake", "start" => "task", "reveal" => "reveal", "tick" or "agent" => "tick", "done" => "done", "warn" or "error" => "warning", "dismiss" => "dismiss", _ => null };

    /// <summary>Checks a scene and reads its picture away from the drawing thread, then shows it.</summary>
    void Prepare(Scene raw) => Disk("scene", () =>
    {
        Scene s; try { s = raw.Checked(Path.Combine(Paths.Data, "media")); } catch (ArgumentException e) { Log.Error("scene refused", e); return; }
        foreach (var p in s.Parts.OfType<Portrait>()) if (File.Exists(p.Image)) _ = File.ReadAllBytes(p.Image); Draw(() => Show(s));
    });
    /// <summary>Turns what the core wants shown into the kind of window that suits it.</summary>
    void Show(Scene s)
    {
        if (_hidden) return; if (_eye.Booting && !_greeted) { _waiting = s; return; }
        var head = s.Parts.OfType<Headline>().FirstOrDefault(); var notes = s.Parts.OfType<Notice>().ToArray(); var body = string.Join("\n", notes.Select(x => x.Text)); var keep = Math.Max(s.Seconds, 14);
        if (s.Parts.OfType<Ask>().FirstOrDefault() is { } ask) { Open(new Approval(_e, _t) { Ask = ask.Text, Detail = ask.Detail ?? body, Key = ask.ApprovalId }); return; }
        if (s.Parts.OfType<Guide>().FirstOrDefault() is { } gd)
        {
            if (_hud) Hud(false); var old = Of("guide") as GuidePanel; var same = old is { Leaving: < 0 } && old.G.Title == gd.Title; if (!same) foreach (var x in _panels) if (x.Leaving < 0 && x.Id is "knowledge" or "answer" or "guide") x.Dismiss();
            var gp = new GuidePanel(_e, _t) { G = gd, Tab = same ? old!.Tab : gd.Tab, Card = same ? old!.Card : gd.Card, Talking = same && old!.Talking, Source = s.Source, Room = Bottom - 70 }; var was = same ? (old!.H, old.Y.To) : default; Open(gp); if (same) gp.Y.To = Math.Max(54, Math.Min(was.Item2, Bottom - 24 - gp.Most)); Touch(gp); Rects(); if (gp.Talking) Lead(); return;
        }
        var pic = s.Parts.OfType<Portrait>().FirstOrDefault();
        if (pic != null || s.Mode == "knowledge" && head != null) { Open(new Knowledge(_e, _t) { Title = pic?.Name ?? head!.Text, Line_ = pic?.Line ?? head?.Sub ?? "", Image = pic?.Image, Credit = pic?.Credit, Facts = s.Parts.OfType<Facts>().FirstOrDefault()?.Items ?? [], Body = body, Source = s.Source }, keep + 10); return; }
        if (s.Parts.OfType<Agenda>().FirstOrDefault() is { } a) { Open(new Today(_e, _t) { Items = a.Items, Heading = a.Heading ?? "Today", Line_ = s.Parts.OfType<Timeline>().FirstOrDefault() }, s.Mode == "mission" ? 0 : keep); return; }
        if (body.Length == 0 && head == null) return;
        var title = head?.Text ?? (notes.Length > 1 ? notes[0].Text : ""); if (head == null && notes.Length > 1) body = string.Join("\n", notes.Skip(1).Select(x => x.Text)); if (head?.Sub != null) body = head.Sub + (body.Length > 0 ? "\n" + body : "");
        if (title.Length == 0 && body.Length < 110) { _said = body; _step = ""; _capAge = 0; _cap.To = 1; _capTill = (float)_now + Math.Max(5, s.Seconds); Home(); return; }
        Open(new Answer(_e, _t) { Title = title, Body = body, Source = s.Source, Tone_ = notes.FirstOrDefault()?.Tone ?? "normal" }, keep + body.Length / 14);
    }
}
