using System.Text.Json;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Mind;
using Nova.Core.Planning;
using Nova.Core.Store;
using Nova.Core.Wire;
using Nova.Hands;

namespace Nova.Service;

public interface IVoice
{
    /// <summary>Says something aloud. Completes when it has been said, interrupted or declined.</summary>
    Task Say(string text, string lang, CancellationToken c = default);
    void Hush();
    Task Listen();
    object Status();
    /// <summary>Talks through the open explainer window, from one place to the end, pointing as it goes.</summary>
    Task Tour((int Tab, int Card) from, string lang) => Task.CompletedTask;
    /// <summary>Lets go of the offline voice and hearing, so their files can be changed.</summary>
    void Release() { }
    /// <summary>Stops talking through it; the window stays.</summary>
    void Pause() { }
    /// <summary>The most recent full-screen frame streamed to live vision, for exact normalized-to-pixel mapping.</summary>
    ScreenFrame? LastFrame => null;
    /// <summary>The most recent zoomed crop frame sent to live vision (valid for ~20s), for exact space="zoom" mapping.</summary>
    ScreenFrame? LastZoom => null;
    /// <summary>Requests an immediate fresh screen frame after an action so live vision sees the updated state right away.</summary>
    void PulseVision() { }
    /// <summary>Whether live screen streaming to Gemini Live is enabled.</summary>
    bool VisionOn { get => false; set { } }
    /// <summary>Whether live webcam streaming to Gemini Live is enabled.</summary>
    bool CameraOn { get => false; set { } }
    /// <summary>Pushes an explicit screen/zoom frame into the active live vision session.</summary>
    Task<bool> SendFrame(ScreenFrame frame) => Task.FromResult(false);
    /// <summary>Pushes a raw JPEG frame (e.g. from the webcam) into the active live vision session.</summary>
    Task<bool> SendJpeg(byte[] jpeg) => Task.FromResult(false);
    /// <summary>Injects a user-triggered prompt (e.g. uploaded file/folder analysis) into the active live voice session.</summary>
    Task<bool> TellLive(string text) => Task.FromResult(false);
}

/// <summary>Everything that exists once. Each part can be tested alone; this only introduces them to each other.</summary>
public sealed class Kernel : IDisposable
{
    public IClock Clock { get; }
    public Db Db { get; }
    public EventLog Events { get; }
    public Settings Settings { get; }
    public Memory Memory { get; }
    public Work Work { get; }
    public GuardianService Guardian { get; }
    public Briefer Briefer { get; }
    public Attention Attention { get; }
    public DisciplineKeeper Keeper { get; }
    public Predictor Predictor { get; }
    public Secrets Secrets { get; }
    public Usage Usage { get; }
    public LocalMind Local { get; }
    public CloudMind Cloud { get; }
    public Parts Parts { get; } = new();
    public Cortex Cortex { get; }
    public HandsService Hands { get; }
    public Eyes Eyes { get; } = new();
    public PipeServer Pipe { get; }
    public Assistant Assistant { get; } public Explainer Explainer { get; }
    public IVoice? Voice { get; set; }
    /// <summary>Stops NOVA completely (overlay, settings, voice, and core background service).</summary>
    public Action? Terminate { get; set; }
    public Chats Chats { get; }
    public Workflows Workflows { get; }
    public Reminders Reminders { get; }
    public CameraService Camera { get; }
    public UploadBox Uploads { get; }
    public StudyKit Study { get; }
    public ChessKit Chess { get; }
    /// <summary>How many of NOVA's own windows can be closed right now, as the screen reports it; -1 when it doesn't say.</summary>
    public int Panels { get; set; } = -1;
    public Connectors? Connectors { get; set; }
    public Presence? Presence { get; set; }
    public List<Core.Planning.Span> Busy { get; set; } = [];
    public List<Tool> MoreTools { get; } = [];
    public DateTimeOffset Started { get; }
    /// <summary>Until when the screen belongs to the conversation; nothing unprompted may replace an answer being read.</summary>
    public DateTimeOffset TalkingUntil { get; set; }
    /// <summary>When NOVA itself last pressed or typed, so its own input isn't mistaken for the owner's presence.</summary>
    public DateTimeOffset ActedAt { get; set; }
    /// <summary>Exact screen box most recently highlighted by point_at, so a follow-up "open it / click it" hits 0-pixel-exact.</summary>
    public (nint Window, int X, int Y, int W, int H, string Label, DateTime At)? LastPointed { get; set; }
    /// <summary>Staged Bluetooth/Phone Link call waiting for explicit owner confirmation.</summary>
    public (string Name, string Number, DateTime At)? PendingCall { get; set; }
    readonly Dictionary<string, Func<JsonElement, Task<object?>>> _calls = [];

    public Kernel(string data, IClock? clock = null, Func<Kernel, IEnumerable<IMind>>? minds = null)
    {
        Clock = clock ?? new SystemClock(); Started = Clock.Now; Paths.Data = data; Directory.CreateDirectory(data);
        Db = new(Path.Combine(data, "nova.db")); Events = new(Db, Clock); Settings = new(Db, Clock); Memory = new(Db, Events, Clock); Work = new(Db, Events, Memory, Clock); Guardian = new(Db, Events, Settings, Clock);
        Briefer = new(Settings, Db, Clock); Attention = new(Db, Settings, Clock); Keeper = new(Settings, Attention, Clock); Predictor = new(Memory); Secrets = new(Path.Combine(data, "secrets")); Usage = new(Db, Settings, Clock);
        if (Settings.Get("models.folder") is { Length: > 0 } models && Directory.Exists(models)) Paths.Models = models; Cloud = new(Settings, Secrets, Usage); Local = new(Settings); Local.Loading += () => { if (Clock.Now < TalkingUntil) Core("step", "Loading the local model"); }; Cortex = new(minds?.Invoke(this) ?? [Local, Cloud], Settings, Usage);
        Pipe = new(Handle); Pipe.Failed += (w, e) => Log.Error("pipe " + w, e); Events.Failed += (w, e) => Log.Error("event " + w, e);
        Hands = new(new PipePointer(Pipe)); Assistant = new(this); Explainer = new(this); Chats = new(this); Workflows = new(this); Reminders = new(this); Camera = new(this); Uploads = new(this); Study = new(this); Chess = new(this); MoreTools.AddRange(Chats.Tools());
    }

    sealed class PipePointer(PipeServer pipe) : IPointer
    {
        (int X, int Y)? _at;
        public int Move(int x, int y) { var d = _at is { } a ? Math.Sqrt(Math.Pow(a.X - x, 2) + Math.Pow(a.Y - y, 2)) : 900; _at = (x, y); var ms = (int)Math.Clamp(190 + d * .34, 190, 720); pipe.Broadcast("pointer.move", new { x, y, ms }); return pipe.Clients == 0 ? 0 : ms; }
        public void Press() { pipe.Broadcast("pointer.press"); pipe.Broadcast("sound", new { name = "tick" }); }
        public void Scroll(int x, int y, bool down) => pipe.Broadcast("pointer.scroll", new { x, y, down });
        public void Mark(string kind, Target t, string? label) => pipe.Broadcast("pointer.mark", new { kind, x = t.X, y = t.Y, w = t.W, h = t.H, label = string.Equals(label, t.Name, StringComparison.OrdinalIgnoreCase) ? null : label }); // a label that repeats the button says nothing
        public void Clear() { _at = null; pipe.Broadcast("pointer.clear"); }
    }

    public WorkTime Time => new(Routine.From(Settings), Busy);
    public Plan Plan() => Planner.Make(Clock.Now, Work.All(), Work.Deps(), Time);
    public Surroundings Around() { double? gb = null; try { gb = new DriveInfo(Path.GetPathRoot(Paths.Data)!).AvailableFreeSpace / 1e9; } catch (IOException) { } return new(gb, [.. Db.Query("SELECT id,detail FROM connectors WHERE state='broken'", null, r => (r.Str("id"), r.Str("detail")))]); }
    public List<Issue> Issues(Plan plan) => Predictor.Look(plan, Work.Deals(), Work.Payments(), Around());
    public string[] ProjectWords() => ActivityReader.Keywords(Work.All().Select(t => t.Title).Concat(Memory.Entities("video").Take(12).Select(e => e.Name)));

    // ---- presentation: the one place where things become visible or audible
    public void Show(Scene s) => Pipe.Broadcast("scene", new { scene = s.Checked(Paths.In("media")) });
    public void Core(string state, string? step = null) => Pipe.Broadcast("core", new { state, step });
    int _pointSeq;
    /// <summary>Moves NOVA's visual cursor and draws a temporary highlight mark without clicking or taking the owner's mouse.</summary>
    public void PointAt(int x, int y, int w, int h, string kind = "ring", string? label = null, int seconds = 5)
    {
        Pipe.Broadcast("pointer.move", new { x = x + w / 2, y = y + h / 2, ms = 320 });
        Pipe.Broadcast("pointer.mark", new { kind, x, y, w, h, label });
        var seq = Interlocked.Increment(ref _pointSeq);
        _ = Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 20))).ContinueWith(_ => { if (Volatile.Read(ref _pointSeq) == seq) Pipe.Broadcast("pointer.clear"); }, TaskScheduler.Default);
    }
    /// <summary>The steps of something being done, as they really happen. <paramref name="at"/> is the one in progress; past the end means finished.</summary>
    public void Steps(string title, IReadOnlyList<string> items, int at, string state = "working") => Pipe.Broadcast("task", new { title, items, at, state });
    public void Sound(string name) { if (Attention.Mode(Presence).Mode is Quiet.None or Quiet.Break) Pipe.Broadcast("sound", new { name }); }
    public void Mood(string mood) => Pipe.Broadcast("mood", new { mood });

    /// <summary>Speech the owner didn't ask for. It exists only if the attention gate agrees, and is remembered either way.</summary>
    public async Task Offer(string key, Severity severity, string text, Scene? scene, string sound = "reveal", TimeSpan? again = null, bool routine = false)
    {
        if (Clock.Now < TalkingUntil) return; // it will be offered again
        var (speak, show, why) = Attention.Allow(key, severity, Presence, again, routine);
        Events.Publish("attention.decided", new { key, severity, speak, show, why });
        if (!speak && !show) return;
        Attention.Said(key); if (speak) Sound(severity == Severity.Info ? sound : "warn"); Show(scene ?? new("notice", [new Notice(text, severity == Severity.Info ? "normal" : "warn")], null, 10));
        if (speak && Voice != null) await Voice.Say(text, Settings.Get("lang", "en"));
    }

    // ---- requests from the overlay, the command line and the settings window
    public void On(string method, Func<JsonElement, Task<object?>> f) => _calls[method] = f;
    async Task<object?> Handle(string method, JsonElement a) => _calls.TryGetValue(method, out var f) ? await f(a) : throw new KeyNotFoundException($"Unknown request “{method}”.");

    public void Dispose() { Uploads.Clear(); Camera.Dispose(); Pipe.Dispose(); Local.Dispose(); Db.Dispose(); }
}
