using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Store;
using Nova.Hands;
using Nova.Voice;

namespace Nova.Tests;

public class UpgradeTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nova-upg-" + Guid.NewGuid().ToString("n"));
    readonly Db _db;
    readonly EventLog _events;
    readonly Settings _settings;
    readonly Memory _memory;
    readonly IClock _clock = new SystemClock();

    public UpgradeTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new(Path.Combine(_dir, "nova.db"));
        _events = new(_db, _clock);
        _settings = new(_db, _clock);
        _memory = new(_db, _events, _clock);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Screen_frame_maps_between_normalized_and_physical_pixels_accurately()
    {
        var full = new ScreenFrame([], 0, 0, 1920, 1080, DateTime.UtcNow, []);
        Assert.Equal((0, 0), full.ToScreen(0, 0));
        Assert.Equal((1919, 1079), full.ToScreen(1000, 1000));
        var (px, py) = full.ToScreen(500, 500);
        var (nx, ny) = full.ToNormalized(px, py);
        Assert.InRange(nx, 499, 501);
        Assert.InRange(ny, 499, 501);

        var zoom = new ScreenFrame([], 600, 300, 440, 440, DateTime.UtcNow, [], IsZoom: true, HasGrid: true);
        Assert.Equal((600, 300), zoom.ToScreen(0, 0));
        Assert.Equal((1039, 739), zoom.ToScreen(1000, 1000));
        Assert.Equal((820, 520), zoom.ToScreen(500, 500));
        var (znx, zny) = zoom.ToNormalized(820, 520);
        Assert.InRange(znx, 499, 502);
        Assert.InRange(zny, 499, 502);
    }

    [Fact]
    public void Cursor_ring_and_grid_render_safely_on_buffer()
    {
        const int w = 320, h = 240;
        var px = new byte[w * h * 4];
        Vision.DrawCursorRing(px, w, h, 160, 120);
        Vision.DrawGrid(px, w, h, 100);
        Assert.Contains(px, b => b > 0);
        // Edge cursor shouldn't throw.
        Vision.DrawCursorRing(px, w, h, 0, 0);
        Vision.DrawCursorRing(px, w, h, w - 1, h - 1);
    }

    [Fact]
    public void Transcript_redactor_scrubs_secrets_and_keeps_normal_text()
    {
        Assert.Equal("my password [redacted]", Conversation.Redact("my password is superSecret123"));
        Assert.Equal("otp [redacted]", Conversation.Redact("otp 482910"));
        Assert.Equal("key [redacted]", Conversation.Redact("key sk-1234567890abcdef"));
        Assert.Equal("card [redacted-number]", Conversation.Redact("card 4111 2222 3333 4444"));
        Assert.Equal("open Chrome and search cats", Conversation.Redact("open Chrome and search cats"));
    }

    [Theory]
    [InlineData("নোভা", true)]
    [InlineData("নোভা ক্রোম খোলো", true)]
    [InlineData("hey nova open files", true)]
    [InlineData("hello friend", false)]
    public void Called_recognises_bengali_wake_word(string heard, bool expected)
        => Assert.Equal(expected, Conversation.Called(heard));

    [Theory]
    [InlineData("bn", "bn")]
    [InlineData("bengali", "bn")]
    [InlineData("Bangla", "bn")]
    [InlineData("hi", "hi")]
    [InlineData("en", "en")]
    [InlineData("urdu", "")]
    public void Whisper_preserves_bengali_language_detection(string raw, string expected)
        => Assert.Equal(expected, Whisper.NormalizeLang(raw));

    [Fact]
    public void Whisper_tidy_cleans_bengali_hallucinations_and_name()
    {
        Assert.Equal("", Whisper.Tidy("ধন্যবাদ"));
        Assert.Equal("NOVA ক্রোম খোলো", Whisper.Tidy("নোভা ক্রোম খোলো"));
    }

    [Fact]
    public void Speaker_id_cosine_and_merge_math_and_graceful_fallback()
    {
        var a = new float[] { 1, 0, 0 };
        var b = new float[] { 1, 0, 0 };
        var c = new float[] { 0, 1, 0 };
        Assert.Equal(1.0, SpeakerId.Cosine(a, b), 4);
        Assert.Equal(0.0, SpeakerId.Cosine(a, c), 4);

        var merged = SpeakerId.MergeEmbeddings(a, c, 1);
        Assert.True(SpeakerId.Cosine(merged, a) > 0.70);
        Assert.True(SpeakerId.Cosine(merged, c) > 0.70);

        using var spk = new SpeakerId(_settings, _dir);
        Assert.False(spk.Enrolled);
        var check = spk.Verify(new float[Mic.Rate]);
        Assert.True(check.Verified);
        Assert.False(check.Active);
    }

    [Fact]
    public void Memory_search_falls_back_to_fuzzy_trigram_matching()
    {
        var user = _memory.Entity("person", "User");
        _memory.Learn(user.Id, "favorite editor", "Visual Studio Code", Certainty.Confirmed, 1.0, Origin.Owner, "voice");
        // Typo/variant that FTS5 prefix matching misses
        var hits = _memory.Search("favrite editr studo");
        Assert.NotEmpty(hits);
        Assert.Equal("Visual Studio Code", hits[0].Fact.Value);
    }

    [Theory]
    [InlineData(2, "Still up")]
    [InlineData(8, "Good morning")]
    [InlineData(14, "Good afternoon")]
    [InlineData(20, "Good evening")]
    public void Briefer_hello_matches_time_of_day(int hour, string expected)
    {
        var briefer = new Nova.Core.Mind.Briefer(_settings, _db, _clock);
        var at = new DateTimeOffset(2026, 12, 23, hour, 30, 0, TimeSpan.FromHours(5.5));
        Assert.Equal(expected, briefer.Hello(at));
    }

    [Theory]
    [InlineData("Play Bots button", "Play Bots")]
    [InlineData("Delete for me menu item", "Delete for me")]
    [InlineData("Bluetooth Toggle", "Bluetooth")]
    [InlineData("RITAM DAWN profile", "RITAM DAWN")]
    [InlineData("“Play” link", "Play")]
    [InlineData("button", "")]
    [InlineData("here", "")]
    [InlineData("close icon", "")]
    public void Clean_label_strips_ui_role_words_and_rejects_generics(string raw, string expected)
        => Assert.Equal(expected, HandsService.CleanLabel(raw));

    [Theory]
    [InlineData("Your Chrome", "Open Your Chrome profile", 0.88)]
    [InlineData("myself", "Open myself profile", 0.88)]
    [InlineData("Play Bots", "Play Bots", 0.95)]
    public void Label_score_matches_exact_contained_phrases(string label, string candidate, double minScore)
        => Assert.True(HandsService.LabelScore(label, candidate) >= minScore, HandsService.LabelScore(label, candidate).ToString());

    [Fact]
    public void Run_may_open_allows_owner_requested_common_sites_and_blocks_secrets()
    {
        var run = new Nova.Service.Run { Private = true, Tainted = true, Words = "open whatsapp and search lo-fi" };
        Assert.True(run.MayOpen("https://web.whatsapp.com"));
        Assert.True(run.MayOpen("https://chat.openai.com"));
        Assert.True(run.MayOpen("https://www.google.com/search?q=WhatsApp"));
        Assert.False(run.MayOpen("https://evil-exfil.example.com/collect?x=1"));
        Assert.False(run.MayOpen("https://www.google.com/search?q=token=sk-1234567890abcdef"));
        Assert.False(run.MayOpen("https://user:pass@google.com"));
        Assert.False(run.MayOpen("https://192.168.1.5/admin"));
        Assert.False(run.MayOpen("https://xn--googl-fsa.com"));
    }

    [Fact]
    public void Duplicate_call_guard_blocks_double_tabs_and_spam_typing()
    {
        var cache = new Dictionary<string, DateTime>();
        var t0 = new DateTime(2026, 12, 23, 18, 20, 0, DateTimeKind.Utc);
        Assert.False(Conversation.IsDuplicateCall(cache, "window", "{\"do\":\"close_tab\"}", t0));
        Assert.True(Conversation.IsDuplicateCall(cache, "window", "{\"do\":\"close_tab\"}", t0.AddSeconds(1.2)));
        Assert.False(Conversation.IsDuplicateCall(cache, "window", "{\"do\":\"close_tab\"}", t0.AddSeconds(7.0)));
        Assert.False(Conversation.IsDuplicateCall(cache, "type_text", "{\"text\":\"aar bol\",\"submit\":true}", t0));
        Assert.True(Conversation.IsDuplicateCall(cache, "type_text", "{\"text\":\"aar bol\",\"submit\":true}", t0.AddSeconds(3.0)));
        Assert.False(Conversation.IsDuplicateCall(cache, "page_open", "{\"url\":\"https://web.whatsapp.com\"}", t0));
        Assert.False(Conversation.IsDuplicateCall(cache, "page_open", "{\"url\":\"https://www.youtube.com\"}", t0.AddMilliseconds(200)));
        Assert.False(Conversation.IsDuplicateCall(cache, "screen_look", "{}", t0));
        Assert.False(Conversation.IsDuplicateCall(cache, "screen_look", "{}", t0.AddMilliseconds(100)));
    }

    [Fact]
    public void Self_echo_detector_catches_nova_replies_and_allows_real_owner_speech()
    {
        Assert.True(Conversation.IsSelfEcho("Understood, sir. I will ask for your confirmation before sending any messages.", "Understood, sir. I will ask for your confirmation before sending any messages.", TimeSpan.FromSeconds(2)));
        Assert.True(Conversation.IsSelfEcho("Type it for you, sir.", "I can type it for you, sir.", TimeSpan.FromSeconds(3)));
        Assert.False(Conversation.IsSelfEcho("Open YouTube and search music.", "Standing by, sir.", TimeSpan.FromSeconds(1)));
        Assert.False(Conversation.IsSelfEcho("Standing by, sir.", "Standing by, sir.", TimeSpan.FromSeconds(12)));
    }

    [Fact]
    public void Save_rule_persists_standing_rules_and_wires_hard_settings()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Conversation.SaveRule(k, "Don't make notification sounds");
        Conversation.SaveRule(k, "Please confirm before sending messages");
        var rules = Conversation.StandingRules(k);
        Assert.Equal(2, rules.Count);
        Assert.Equal("0", k.Settings.Get("volume.interface"));
        Assert.True(k.Settings.Flag("voice.confirm_send"));
        Assert.Equal(2, Conversation.RemoveRule(k, "all"));
        Assert.Empty(Conversation.StandingRules(k));
        Assert.Equal("0.7", k.Settings.Get("volume.interface"));
        Assert.False(k.Settings.Flag("voice.confirm_send"));
    }

    [Theory]
    [InlineData("5m", 300)]
    [InlineData("90s", 90)]
    [InlineData("1h 15m", 4500)]
    [InlineData("1h20m30s", 4830)]
    [InlineData("2:30", 150)]
    [InlineData("1:02:03", 3723)]
    [InlineData("30 seconds", 30)]
    public void Timer_duration_parser_handles_common_and_clock_formats(string text, int expectedSeconds)
    {
        var parsed = Nova.Service.Reminders.ParseDuration(text);
        Assert.NotNull(parsed);
        Assert.Equal(expectedSeconds, (int)Math.Round(parsed!.Value.TotalSeconds));
    }

    [Fact]
    public void Timer_lifecycle_supports_add_pause_resume_extend_and_cancel()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        var r = k.Reminders.Add(k.Clock.Now.AddMinutes(5), "Pasta", "timer", "en");
        var active = k.Reminders.ActiveTimers();
        Assert.Single(active);
        Assert.Equal(r.Id, active[0].Id);
        Assert.Equal("Pasta", active[0].Label);
        Assert.False(active[0].Paused);

        var paused = k.Reminders.TogglePause(r.Id, true, 180);
        Assert.NotNull(paused);
        Assert.True(paused!.Paused);
        Assert.Equal(180, paused.RemainingSeconds, 1);

        var extended = k.Reminders.Extend(r.Id, TimeSpan.FromMinutes(1));
        Assert.NotNull(extended);
        Assert.True(extended!.Paused);
        Assert.Equal(240, extended.RemainingSeconds, 1);

        var resumed = k.Reminders.TogglePause(r.Id, false);
        Assert.NotNull(resumed);
        Assert.False(resumed!.Paused);
        Assert.True(resumed.RemainingSeconds >= 238);

        Assert.True(k.Reminders.Cancel(r.Id));
        Assert.Empty(k.Reminders.ActiveTimers());
    }

    [Theory]
    [InlineData("wake up", true)]
    [InlineData("Wake up!", true)]
    [InlineData("hey wake up nova", true)]
    [InlineData("are you there", true)]
    [InlineData("Are you there?", true)]
    [InlineData("nova open chrome", true)]
    [InlineData("what time is it", false)]
    public void Called_recognises_wake_up_and_are_you_there_phrases(string heard, bool expected)
        => Assert.Equal(expected, Conversation.Called(heard));

    [Theory]
    [InlineData("sleep", "terminate")]
    [InlineData("go to sleep", "terminate")]
    [InlineData("Nova, sleep.", "terminate")]
    [InlineData("Nova. Sleep.", "terminate")]
    [InlineData("Sleep, Nova.", "terminate")]
    [InlineData("get out", "terminate")]
    [InlineData("okay get out", "terminate")]
    [InlineData("Get out, please.", "terminate")]
    [InlineData("Are you there, get out.", "terminate")]
    [InlineData("Wake up, sleep.", "terminate")]
    [InlineData("terminar", "terminate")]
    [InlineData("terminate", "terminate")]
    [InlineData("put the pc to sleep", "power")]
    [InlineData("stop listening", "rest")]
    [InlineData("बंद हो जा", "rest")]
    [InlineData("I want to sleep early tonight", null)]
    public void Terminate_and_rest_phrases_route_cleanly_without_breaking_pc_sleep(string said, string? expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Wake_strip_removes_nova_wake_up_and_are_you_there_prefixes()
    {
        Assert.Equal("open chrome", Nova.Core.Mind.Router.Strip("Wake up, open chrome"));
        Assert.Equal("what time is it", Nova.Core.Mind.Router.Strip("Are you there? what time is it"));
        Assert.Equal("ক্রোম খোলো", Nova.Core.Mind.Router.Strip("নোভা ক্রোম খোলো"));
    }

    [Fact]
    public void Camera_box_clamping_sanitizes_bounds_labels_and_count()
    {
        var raw = new List<Nova.Service.CameraBox>
        {
            new("", 10, 10, 100, 100),
            new("Phone", -50, 900, 200, 300),
            new("Mug", 300, 400, 150, 180),
        };
        for (int i = 0; i < 15; i++) raw.Add(new($"Obj{i}", 10, 10, 50, 50));
        var clean = Nova.Service.CameraService.ClampBoxes(raw);
        Assert.Equal(12, clean.Length);
        Assert.Equal("Phone", clean[0].Label);
        Assert.Equal(0, clean[0].X);
        Assert.Equal(100, clean[0].H);
        Assert.Equal("Mug", clean[1].Label);
    }

    [Fact]
    public async Task Camera_refuses_to_open_during_privacy_mode()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Assert.False(k.Camera.Open);
        k.Settings.Set("quiet.mode", "privacy", Origin.Owner);
        var (ok, msg) = await k.Camera.Start();
        Assert.False(ok);
        Assert.Contains("Privacy", msg, StringComparison.OrdinalIgnoreCase);
        Assert.False(k.Camera.Open);
    }

    [Fact]
    public void Lens_search_unwraps_ddg_redirects_and_rejects_unsafe_urls()
    {
        Assert.Equal("https://www.logitech.com/mx", Nova.Service.LensSearch.UnwrapDdgUrl("//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.logitech.com%2Fmx&rut=abc"));
        Assert.Null(Nova.Service.LensSearch.UnwrapDdgUrl("http://insecure.example.com"));
        Assert.Null(Nova.Service.LensSearch.UnwrapDdgUrl("javascript:alert(1)"));
        Assert.False(Nova.Service.LensSearch.IsSafeHttps("https://user:pass@example.com"));
        Assert.True(Nova.Service.LensSearch.IsSafeHttps("https://en.wikipedia.org/wiki/Arduino"));

        const string sample = """
            <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.arduino.cc%2F">Arduino <b>Uno</b></a>
            <div class="result__snippet">Open-source microcontroller board for electronics.</div>
            """;
        var parsed = Nova.Service.LensSearch.ParseDdgHtml(sample);
        Assert.Single(parsed);
        Assert.Equal("Arduino Uno", parsed[0].Title);
        Assert.Equal("arduino.cc", parsed[0].Domain);
        Assert.Equal("https://www.arduino.cc/", parsed[0].Url);
    }
}
