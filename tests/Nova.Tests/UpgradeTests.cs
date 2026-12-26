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

    [Theory]
    [InlineData("bring file upload", "upload.open")]
    [InlineData("Bring folder upload.", "upload.open")]
    [InlineData("open file upload window", "upload.open")]
    [InlineData("upload a folder", "upload.open")]
    public void Upload_voice_commands_route_to_upload_open(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Upload_box_reads_folder_skips_build_dirs_and_clears_cleanly()
    {
        var proj = Path.Combine(_dir, "sample-proj");
        Directory.CreateDirectory(Path.Combine(proj, "node_modules", "pkg"));
        Directory.CreateDirectory(Path.Combine(proj, "src"));
        File.WriteAllText(Path.Combine(proj, "README.md"), "# Demo Project\nCalculates sums.");
        File.WriteAllText(Path.Combine(proj, "src", "app.py"), "def add(a, b): return a + b");
        File.WriteAllText(Path.Combine(proj, "node_modules", "pkg", "ignored.js"), "ignored()");

        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        k.Uploads.Load([proj], "folder");
        Assert.True(k.Uploads.HasItems);
        Assert.Contains("README.md", k.Uploads.Content);
        Assert.Contains("app.py", k.Uploads.Content);
        Assert.DoesNotContain("ignored.js", k.Uploads.Content);
        var prompt = k.Uploads.BuildPrompt("summarize");
        Assert.Contains("read-only information", prompt);
        k.Uploads.Clear();
        Assert.False(k.Uploads.HasItems);
        Assert.Empty(k.Uploads.Content);
    }

    [Theory]
    [InlineData("+91 98765-43210", "+919876543210")]
    [InlineData("(555) 123-4567", "5551234567")]
    [InlineData("100", "100")]
    [InlineData("987;rm -rf", null)]
    [InlineData("abc1234567", null)]
    [InlineData("12", null)]
    public void Call_kit_cleans_valid_numbers_and_rejects_injection(string raw, string? expected)
        => Assert.Equal(expected, Nova.Service.CallKit.CleanNumber(raw));

    [Fact]
    public void Call_kit_saves_finds_lists_and_removes_contacts()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Assert.True(Nova.Service.CallKit.SaveContact(k, "Mom", "+91 98765 43210"));
        Assert.Single(Nova.Service.CallKit.ListContacts(k));
        var hit = Nova.Service.CallKit.FindContact(k, "mom");
        Assert.NotNull(hit);
        Assert.Equal("+919876543210", hit!.Number);
        Assert.True(Nova.Service.CallKit.RemoveContact(k, "Mom"));
        Assert.Empty(Nova.Service.CallKit.ListContacts(k));
    }

    [Theory]
    [InlineData("call Mom", "call")]
    [InlineData("dial +91 98765 43210", "call")]
    [InlineData("open phone link", "phone.link")]
    [InlineData("call me Nova", null)]
    [InlineData("call back later", null)]
    public void Call_voice_commands_route_safely(string said, string? expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Call_kit_builds_safe_whatsapp_deep_links()
    {
        Assert.Equal("whatsapp://send?phone=919876543210&text=Hi%20there", Nova.Service.CallKit.BuildWhatsAppUrl("+91 98765 43210", "Hi there"));
        Assert.Equal("https://web.whatsapp.com/send?phone=919876543210", Nova.Service.CallKit.BuildWhatsAppUrl("+91 98765 43210", null, web: true));
        Assert.Null(Nova.Service.CallKit.BuildWhatsAppUrl("not-a-number", "hi"));
    }

    [Theory]
    [InlineData("wifi", true)]
    [InlineData("bluetooth", true)]
    [InlineData("sound", true)]
    [InlineData("display", true)]
    [InlineData("cmd.exe", false)]
    public void Deck_kit_only_allows_safe_settings_uris(string key, bool allowed)
        => Assert.Equal(allowed, Nova.Service.DeckKit.IsAllowedSetting(key));

    [Theory]
    [InlineData("open quick settings", "deck.open")]
    [InlineData("open quick panel", "deck.open")]
    [InlineData("open media deck", "deck.open")]
    [InlineData("show media controls", "deck.open")]
    [InlineData("dark mode on", "dark.mode")]
    [InlineData("light mode", "dark.mode")]
    [InlineData("toggle dark mode", "dark.mode")]
    public void Deck_and_dark_mode_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Humour_level_persists_clamps_and_updates_persona_prompt()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Assert.Equal(50, Conversation.GetHumour(k));
        Assert.Equal(100, Conversation.SetHumour(k, 150));
        Assert.Equal(100, Conversation.GetHumour(k));
        Assert.Contains("TARS", Conversation.HumourPrompt(100));
        Assert.Equal(0, Conversation.SetHumour(k, -10));
        Assert.Equal("false", k.Settings.Get("humour"));
        Assert.Contains("strictly serious", Conversation.HumourPrompt(0));
    }

    [Theory]
    [InlineData("set humour to 75%", "humour")]
    [InlineData("humor level 100", "humour")]
    [InlineData("what's your humour level?", "humour")]
    [InlineData("turn humour down", "humour")]
    [InlineData("humour 0%", "humour")]
    public void Humour_voice_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Cyber_mode_toggles_cleanly_is_mutually_exclusive_with_deep_focus_and_hashes_files()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Assert.False(k.Assistant.CyberActive);
        k.Assistant.Eye(true);
        Assert.True(k.Assistant.DeepFocusActive);
        k.Assistant.SetCyber(true);
        Assert.True(k.Assistant.CyberActive);
        Assert.False(k.Assistant.DeepFocusActive);
        Assert.Contains("CYBER MODE", Nova.Service.CyberKit.Prompt(true));
        k.Assistant.Eye(true);
        Assert.True(k.Assistant.DeepFocusActive);
        Assert.False(k.Assistant.CyberActive);

        var f = Path.Combine(_dir, "sample.txt");
        File.WriteAllText(f, "nova-cyber");
        var hashed = Nova.Service.CyberKit.FileHash(f);
        Assert.Contains("SHA-256:", hashed);
    }

    [Theory]
    [InlineData("cyber mode", "cyber.mode")]
    [InlineData("cyber mode on", "cyber.mode")]
    [InlineData("switch to cyber mode", "cyber.mode")]
    [InlineData("cyber mode off", "cyber.mode")]
    [InlineData("exit cyber mode", "cyber.mode")]
    [InlineData("normal mode", "cyber.mode")]
    public void Cyber_mode_voice_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Study_kit_tracks_session_pomodoro_flashcards_exams_quiz_and_distractions()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        k.Study.StartSession("DSA", "Trees & Graphs");
        Assert.True(k.Study.SessionActive);
        Assert.Contains("DSA", k.Study.TutorPrompt());

        var pomo = k.Study.StartPomodoro(25, "focus", "DSA Block");
        Assert.Contains("25 minutes", pomo);
        Assert.NotEmpty(k.Reminders.ActiveTimers());
        k.Study.StopPomodoro();
        Assert.Empty(k.Reminders.ActiveTimers());

        Assert.True(Nova.Service.StudyKit.IsDistracting("Funny Memes - Reddit", "Chrome"));
        Assert.False(Nova.Service.StudyKit.IsDistracting("DSA Tutorial - Binary Trees", "Chrome"));

        k.Study.SetFlashcards([
            new Nova.Service.Flashcard { Front = "Q1", Back = "A1", Topic = "DSA" },
            new Nova.Service.Flashcard { Front = "Q2", Back = "A2", Topic = "DSA" },
        ], open: false);
        k.Study.GradeCard(false); // Q1 missed -> re-queued soon
        k.Study.GradeCard(true);  // Q2 mastered

        var exam = k.Study.AddExam("DSA", _clock.Now.LocalDateTime.AddDays(10).ToString("yyyy-MM-dd"), scheduleReminders: false);
        Assert.Equal("DSA", exam.Subject);
        Assert.True(k.Study.MarkTopic("DSA", "Graphs", "weak"));
        Assert.Contains("Graphs", k.Study.ListExams()[0].WeakTopics);

        Assert.Contains("1/2", k.Study.RecordQuiz(true) is { } ? k.Study.RecordQuiz(false, "Graphs") : "");
        var summary = k.Study.EndSession();
        Assert.Contains("Study session logged", summary);
    }

    [Theory]
    [InlineData("open study hub", "study.hub")]
    [InlineData("start 25 5 pomodoro", "study.pomo")]
    [InlineData("take a 5 minute study break", "study.pomo")]
    [InlineData("show flashcards", "study.flashcards")]
    [InlineData("flip card", "study.flashcards")]
    [InlineData("focus guard off", "study.guard")]
    [InlineData("unpin note", "study.note.close")]
    [InlineData("show quiz", "study.quiz")]
    [InlineData("close quiz", "study.quiz")]
    public void Study_hub_voice_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Quiz_supports_mcq_open_mode_toggle_weak_topics_results_and_retry()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        k.Study.StartQuiz("DSA", [
            new Nova.Service.QuizQuestion { Prompt = "FIFO structure?", Options = ["Stack", "Queue", "Tree", "Graph"], Answer = "Queue", Topic = "Queues" },
            new Nova.Service.QuizQuestion { Prompt = "Binary search time?", Options = ["O(n)", "O(log n)", "O(1)", "O(n^2)"], Answer = "O(log n)", Topic = "Searching" },
        ], withOptions: true);

        var r1 = k.Study.AnswerQuiz("B"); // Queue -> correct
        Assert.True(r1.Correct);
        k.Study.NextQuiz();
        k.Study.ToggleQuizOptions(); // switch to open-ended live
        var r2 = k.Study.AnswerQuiz("wrong guess"); // incorrect
        Assert.False(r2.Correct);
        k.Study.NextQuiz(); // triggers finished / results

        var json = System.Text.Json.JsonSerializer.Serialize(k.Study.QuizPayload());
        Assert.Contains("\"finished\":true", json);
        Assert.Contains("\"runCorrect\":1", json);
        Assert.Contains("Searching", json);

        k.Study.RetryQuiz();
        var reset = System.Text.Json.JsonSerializer.Serialize(k.Study.QuizPayload());
        Assert.Contains("\"finished\":false", reset);
        Assert.Contains("\"runTotal\":0", reset);
    }

    [Fact]
    public async Task Cyber_kit_url_risk_crypto_password_secrets_and_arp_work_offline()
    {
        // UrlRiskCheck
        Assert.Contains("LOW", Nova.Service.CyberKit.UrlRiskCheck("https://example.com/docs"));
        Assert.Contains("HIGH", Nova.Service.CyberKit.UrlRiskCheck("http://user:pass@192.168.1.1/login"));
        Assert.Contains("xn--", Nova.Service.CyberKit.UrlRiskCheck("https://xn--pple-43d.com"));

        // CryptoTool
        var b64 = Nova.Service.CyberKit.CryptoTool("b64_encode", "nova-cyber");
        Assert.Equal("nova-cyber", Nova.Service.CyberKit.CryptoTool("b64_decode", b64));
        var hex = Nova.Service.CyberKit.CryptoTool("hex_encode", "OK");
        Assert.Equal("OK", Nova.Service.CyberKit.CryptoTool("hex_decode", hex));
        Assert.Equal("uryyb", Nova.Service.CyberKit.CryptoTool("rot13", "hello"));
        Assert.Equal(64, Nova.Service.CyberKit.CryptoTool("sha256", "abc").Length);
        var jwt = Nova.Service.CyberKit.CryptoTool("jwt_decode", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJub3ZhIn0.sig");
        Assert.Contains("\"sub\":\"nova\"", jwt);
        var cidr = Nova.Service.CyberKit.CryptoTool("cidr", "192.168.1.0/24");
        Assert.Contains("255.255.255.0", cidr);
        Assert.Contains("254", cidr);

        // PasswordCheck (offline)
        Assert.Contains("WEAK", await Nova.Service.CyberKit.PasswordCheck("12345", checkBreach: false));
        Assert.Contains("VERY STRONG", await Nova.Service.CyberKit.PasswordCheck("Tr0ub4dor&3!Nova#2026", checkBreach: false));

        // ScanSecrets
        var dirty = "const k = 'AIzaSyDummyKeyValueForTesting12345'; MD5(x); eval(y); Access-Control-Allow-Origin: '*'; SELECT * FROM u WHERE id='" + " + id";
        var flagged = Nova.Service.CyberKit.ScanSecrets(dirty);
        Assert.Contains("API key", flagged);
        Assert.Contains("Weak hash", flagged);
        Assert.Contains("eval/exec", flagged);
        Assert.Contains("CORS", flagged);
        Assert.Contains("clean", Nova.Service.CyberKit.ScanSecrets("public int Add(int a, int b) => a + b;"));

        // ParseArp
        const string arpSample = """
            Interface: 192.168.1.14 --- 0x7
              Internet Address      Physical Address      Type
              192.168.1.1           aa-bb-cc-dd-ee-01     dynamic
              192.168.1.255         ff-ff-ff-ff-ff-ff     static
              224.0.0.22            01-00-5e-00-00-16     static
              192.168.1.20          12-34-56-78-9a-bc     dynamic
            """;
        var devices = Nova.Service.CyberKit.ParseArp(arpSample);
        Assert.Equal(2, devices.Count);
        Assert.Equal("192.168.1.1", devices[0].Ip);
        Assert.Equal("192.168.1.20", devices[1].Ip);
    }

    [Theory]
    [InlineData("open cyber panel", "cyber.hub")]
    [InlineData("show cyber hub", "cyber.hub")]
    [InlineData("check my public ip", "cyber.geo")]
    [InlineData("check lan devices", "cyber.lan")]
    [InlineData("list wifi devices", "cyber.lan")]
    public void Cyber_white_hat_voice_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Chess_kit_tracks_moves_openings_pgn_exclusivity_and_uci_info()
    {
        using var k = new Nova.Service.Kernel(_dir, _clock, _ => []);
        Assert.False(k.Assistant.ChessActive);
        k.Assistant.SetCyber(true);
        Assert.True(k.Assistant.CyberActive);
        k.Assistant.SetChess(true);
        Assert.True(k.Assistant.ChessActive);
        Assert.False(k.Assistant.CyberActive);
        Assert.Contains("WHITE & PLATINUM", Nova.Service.ChessKit.Prompt(true));

        k.Chess.RecordMove("e2e4");
        k.Chess.RecordMove("e7e5");
        k.Chess.RecordMove("g1f3");
        k.Chess.RecordMove("b8c6");
        k.Chess.RecordMove("f1c4");
        Assert.Equal("Italian Game", k.Chess.Opening);

        var pgn = k.Chess.BuildPgn("Player", "Bot");
        Assert.Contains("1. e2e4 e7e5", pgn);
        Assert.Contains("Italian Game", pgn);
        Assert.Equal("f1c4", k.Chess.UndoMove());
        k.Chess.ResetGame();
        Assert.Equal("Starting position", k.Chess.Opening);

        // Spoken move parser
        Assert.Equal(("e1", "g1", "O-O"), Nova.Service.ChessKit.ParseSpokenMove("castle kingside", whiteAtBottom: true));
        Assert.Equal(("e8", "c8", "O-O-O"), Nova.Service.ChessKit.ParseSpokenMove("long castle", whiteAtBottom: false));
        Assert.Equal(("e2", "e4", "e2e4"), Nova.Service.ChessKit.ParseSpokenMove("move e2 to e4", whiteAtBottom: true));

        // Phase 2 UCI info parser
        var cp = Nova.Service.ChessKit.ParseUciInfoLine("info depth 14 score cp 38 nodes 12345 pv e2e4 e7e5");
        Assert.NotNull(cp);
        Assert.Equal(14, cp!.Value.Depth);
        Assert.Equal("+0.38", cp.Value.EvalText);
        Assert.Equal("e2e4", cp.Value.PvFirst);

        var mate = Nova.Service.ChessKit.ParseUciInfoLine("info depth 12 score mate -3 pv d8h4");
        Assert.NotNull(mate);
        Assert.Equal("-M3", mate!.Value.EvalText);
        Assert.Equal(-10, mate.Value.EvalScore);

        k.Assistant.Eye(true);
        Assert.False(k.Assistant.ChessActive);
        Assert.True(k.Assistant.DeepFocusActive);
    }

    [Theory]
    [InlineData("chess mode", "chess.mode")]
    [InlineData("chess mode off", "chess.mode")]
    [InlineData("exit chess mode", "chess.mode")]
    [InlineData("open chess panel", "chess.hub")]
    [InlineData("flip the board", "chess.flip")]
    [InlineData("lock the chessboard", "chess.lock")]
    [InlineData("copy pgn", "chess.pgn")]
    public void Chess_mode_voice_commands_route_cleanly(string said, string expected)
        => Assert.Equal(expected, Nova.Core.Mind.Router.Read(said)?.Name);

    [Fact]
    public void Chess_history_persists_deduplicates_syncs_san_and_verifies_square_diff()
    {
        using (var k1 = new Nova.Service.Kernel(_dir, _clock, _ => []))
        {
            Assert.True(k1.Chess.RecordMove("d2d4"));
            Assert.False(k1.Chess.RecordMove("d2d4")); // immediate duplicate suppressed
            Assert.Single(k1.Chess.MovesSnapshot());
            Assert.True(k1.Chess.SyncMoves(["e4", "e5", "Nf3", "Nc6", "Bc4"]));
            Assert.Equal("Italian Game", k1.Chess.Opening);
            k1.Chess.SetSide(false);
        }

        // Reload from SQLite settings on fresh Kernel
        using (var k2 = new Nova.Service.Kernel(_dir, _clock, _ => []))
        {
            Assert.Equal(5, k2.Chess.MovesSnapshot().Count);
            Assert.Equal("Italian Game", k2.Chess.Opening);
            Assert.Contains("1. e4 e5", k2.Chess.SummaryForVoice());
        }

        // ParseMoveList from Chess.com / Lichess DOM tokens (incl. figurines, dotless Lichess, clocks/ratings noise)
        var parsed = HandsService.ParseMoveList(["Play", "1.", "e4", "c5", "2.", "Nf3", "d6", "3.d4", "cxd4"]);
        Assert.Equal(["e4", "c5", "Nf3", "d6", "d4", "cxd4"], parsed);
        var chessComFigurine = HandsService.ParseMoveList(["10:00", "1.", "e4", "e5", "2.", "♘f3", "♞c6", "3.", "♗c4"]);
        Assert.Equal(["e4", "e5", "Nf3", "Nc6", "Bc4"], chessComFigurine);
        var lichessDotless = HandsService.ParseMoveList(["1500", "9:58", "1", "d4", "d5", "2", "Bf4", "Nf6", "3", "e3", "e6"]);
        Assert.Equal(["d4", "d5", "Bf4", "Nf6", "e3", "e6"], lichessDotless);
        var restarted = HandsService.ParseMoveList(["1.", "e4", "e5", "2.", "Nf3", "1.", "d4", "d5"]);
        Assert.Equal(["d4", "d5"], restarted);

        // SquareDiffRatio ignores tiny hover dots (<5% changed) and detects real piece movement
        var a = new byte[400 * 4];
        var b = (byte[])a.Clone();
        for (int i = 0; i < 8 * 4; i += 4) b[i] = 255; // 2% changed
        Assert.True(HandsService.SquareDiffRatio(a, b) < 0.05);
        for (int i = 0; i < 120 * 4; i += 4) b[i] = 255; // 30% changed
        Assert.True(HandsService.SquareDiffRatio(a, b) >= 0.25);
    }

    [Fact]
    public void Chess_board_state_replays_san_catches_illegal_moves_and_ignores_flat_selection_tint()
    {
        var replay = Nova.Service.ChessBoardState.Replay(["e4", "e5", "Nf3", "Nc6", "Bc4", "Bc5", "O-O", "Nf6"]);
        Assert.True(replay.Ok);
        Assert.Equal('w', replay.Turn);
        Assert.Equal(["e2e4", "e7e5", "g1f3", "b8c6", "f1c4", "f8c5", "e1g1", "g8f6"], replay.UciMoves);
        Assert.Equal("r1bqk2r/pppp1ppp/2n2n2/2b1p3/2B1P3/5N2/PPPP1PPP/RNBQ1RK1 w kq - 6 5", replay.Fen);

        // Catches impossible bishop move c1 -> c4 before clicking!
        var st = new Nova.Service.ChessBoardState();
        Assert.Null(st.ApplySan("c1c4"));
        Assert.False(st.IsLegalUci("c1", "c4"));
        Assert.True(st.IsLegalUci("e2", "e4"));

        // PieceEdgeDelta ignores uniform yellow selection highlight (~0 edge delta) vs real piece shape
        const int side = 36;
        var empty = new byte[side * side * 4];
        var tinted = new byte[side * side * 4];
        for (int i = 0; i < tinted.Length; i += 4) { tinted[i] = 40; tinted[i + 1] = 210; tinted[i + 2] = 230; tinted[i + 3] = 255; }
        Assert.Equal(0.0, HandsService.PieceEdgeDelta(empty, tinted, side), 4);

        var withPiece = (byte[])empty.Clone();
        for (int y = 10; y < 26; y++)
            for (int x = 10; x < 26; x++)
            {
                int o = (y * side + x) * 4;
                withPiece[o] = withPiece[o + 1] = withPiece[o + 2] = 240; withPiece[o + 3] = 255;
            }
        Assert.True(HandsService.PieceEdgeDelta(empty, withPiece, side) >= 12.0);
    }
}
