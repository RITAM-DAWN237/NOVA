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
    [InlineData("“Play” link", "Play")]
    [InlineData("button", "")]
    [InlineData("here", "")]
    [InlineData("close icon", "")]
    public void Clean_label_strips_ui_role_words_and_rejects_generics(string raw, string expected)
        => Assert.Equal(expected, HandsService.CleanLabel(raw));
}
