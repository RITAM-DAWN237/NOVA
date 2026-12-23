using System.Collections.Concurrent;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Mind;
using Nova.Core.Store;
using Nova.Hands;
using Nova.Service;

namespace Nova.Tests;

/// <summary>What may be pressed on whose word, what a description fits, and the owner's Deep Focus switch. Nothing here touches a real window.</summary>
public class SightTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "nova-sight-" + Guid.NewGuid().ToString("n")); readonly Scripted _mind = new("local"); readonly Kernel k;
    public SightTests() => k = new(_dir, null, _ => [_mind]);
    public void Dispose() { k.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("deep focus on", true)]
    [InlineData("Nova, turn on deep focus", true)]
    [InlineData("deep focus mode on", true)]
    [InlineData("activate deep focus", true)]
    [InlineData("overdrive on", true)]
    [InlineData("deep focus mode on karo", true)]
    [InlineData("डीप फ़ोकस मोड ऑन", true)]
    [InlineData("डीप फोकस ऑन करो", true)]
    [InlineData("turn off deep focus", false)]
    [InlineData("deep focus mode off", false)]
    [InlineData("deep focus mode band karo", false)]
    [InlineData("डीप फोकस बंद करो", false)]
    [InlineData("overdrive off", false)]
    [InlineData("I need deep focus music", null)]
    [InlineData("what is deep focus mode", null)]
    [InlineData("turn on quiet mode", null)]
    public void Deep_focus_switch_is_heard(string said, bool? on) { Assert.Equal(on, DeepFocus.Asked(Router.Strip(said))); if (on != null) Assert.Equal("deepfocus", Router.Read(said)?.Name); }

    [Fact] public async Task Deep_focus_stays_on_until_switched_off_and_no_model_is_asked()
    {
        var r = await k.Assistant.Ask("deep focus mode on", "cli", false); Assert.True(r.Ok); Assert.Equal("deepfocus", r.Intent); Assert.True(k.Assistant.DeepFocusActive);
        await k.Assistant.Ask("deep focus mode off", "cli", false); Assert.False(k.Assistant.DeepFocusActive); Assert.Equal(0, _mind.Calls);
    }

    [Theory]
    [InlineData("the skydiving video", "OPEN Skydive | We jumped from 15,000 ft", .68)]
    [InlineData("skydive wala video", "OPEN Skydive | We jumped from 15,000 ft", .68)]
    [InlineData("स्काईडाइव वाला वीडियो", "OPEN Skydive | We jumped from 15,000 ft", .68)]
    [InlineData("स्काईडाइविंग", "Skydiving in Dubai, first time ever", .68)]
    [InlineData("iphone battery test", "iPhone 18 Pro: the battery test nobody asked for", .9)]
    [InlineData("subscribe", "Subscribe to TechNews", .68)]
    public void A_loose_description_fits_the_right_title(string said, string title, double least) => Assert.True(Onscreen.Fits(said, title) >= least, Onscreen.Fits(said, title).ToString());

    [Theory]
    [InlineData("the skydiving video", "Cooking a biryani for 50 people")]
    [InlineData("the skydiving video", "Sky sports highlights")]
    [InlineData("स्काईडाइव वाला वीडियो", "Skincare routine for winter")]
    public void And_does_not_fit_the_wrong_one(string said, string title) => Assert.True(Onscreen.Fits(said, title) < .68, Onscreen.Fits(said, title).ToString());

    [Theory]
    [InlineData("open the last PDF in WhatsApp", Quiet.None, false, true)] [InlineData("what does WhatsApp say", Quiet.None, false, true)] [InlineData("व्हाट्सएप में ये पीडीएफ खोलो", Quiet.None, false, true)]
    [InlineData("summarise this page", Quiet.None, false, false)] [InlineData("what does WhatsApp say", Quiet.None, true, false)] [InlineData("don't open WhatsApp", Quiet.None, false, false)]
    [InlineData("open the last PDF in WhatsApp", Quiet.Recording, false, false)] [InlineData("open the last PDF in WhatsApp", Quiet.Privacy, false, false)] [InlineData("open the last PDF in WhatsApp", Quiet.Meeting, false, false)]
    public void A_minimised_app_comes_up_only_on_the_owners_word(string said, Quiet mode, bool foreign, bool may) => Assert.Equal(may, Onscreen.MayRaise(said, "WhatsApp", mode, foreign));

    [Fact] public async Task An_app_that_does_not_answer_is_given_up_after_a_moment()
    {
        using var never = new ManualResetEventSlim(); var w = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(await HandsService.Within<string>(() => { never.Wait(8000); return []; }, 200, default)); Assert.True(w.ElapsedMilliseconds < 4000, $"{w.ElapsedMilliseconds} ms"); never.Set(); await Task.Delay(100);
        Assert.Equal(new List<string> { "a" }, await HandsService.Within(() => new List<string> { "a" }, 4000, default));
    }

    [Fact] public void Two_equal_answers_are_a_question_and_the_best_one_wins()
    {
        Target T(string n, int y) => new(n, "link", 100, y, 300, 40, 1, "uia"); var (t, o) = HandsService.Choose("skydive", [T("OPEN Skydive today", 10), T("Cooking", 200), T("OPEN Skydive today", 400)]); Assert.Null(t); Assert.Equal(2, o.Count);
        (t, o) = HandsService.Choose("open skydive dubai", [T("OPEN Skydive today", 10), T("Skydive Dubai open day", 200)]); Assert.Equal(200, t!.Y);
    }

    [Theory]
    [InlineData("Buy now", "button", true)] [InlineData("Subscribe now", "button", true)] [InlineData("Post", "button", true)] [InlineData("Place order", "button", true)] [InlineData("Delete", "menu item", true)] [InlineData("हटाएं", "button", true)] [InlineData("Accept all", "button", true)] [InlineData("Log out", "link", true)]
    [InlineData("OPEN Skydive | We jumped from 15,000 ft", "link", false)] [InlineData("Don't buy this phone before you watch this", "link", false)] [InlineData("Home", "link", false)] [InlineData("Play", "button", false)] [InlineData("Display settings", "button", false)]
    public void Weighty_buttons_are_recognised(string label, string kind, bool risky) => Assert.Equal(risky, Onscreen.Risky(label, kind));

    [Theory]
    [InlineData("open the skydiving video", "pick", "q", "skydiving")]
    [InlineData("play the skydiving video", "pick", "q", "skydiving")]
    [InlineData("ओपन स्काईडाइव वाला वीडियो प्ले कर", "pick", "q", "स्काईडाइव")] // the owner's own words
    [InlineData("skydive wala video chala do", "pick", "q", "skydive")]
    [InlineData("click on the second video", "click", "label", "second video")]
    [InlineData("skydive wale video pe click karo", "click", "label", "skydive wale video")]
    [InlineData("स्काईडाइव वाले वीडियो पर क्लिक करो", "click", "label", "स्काईडाइव वाले वीडियो")]
    [InlineData("scroll", "scroll", null, null)]
    [InlineData("scroll karo", "scroll", null, null)]
    [InlineData("स्क्रॉल कर", "scroll", null, null)]
    [InlineData("neeche scroll karo", "scroll", "dir", "neeche")]
    [InlineData("थोड़ा नीचे स्क्रॉल करो", "scroll", "dir", "नीचे")]
    [InlineData("scroll down until you see the comments", "scroll", "until", "comments")]
    [InlineData("keep scrolling", "scroll", "keep", "scrolling")]
    [InlineData("खुद से स्क्रॉल करते रहो", "scroll", "keep", "स्क्रॉल")]
    [InlineData("what do you see", "look", null, null)]
    [InlineData("meri screen dekho", "look", null, null)]
    [InlineData("बंद हो जा", "rest", null, null)]
    [InlineData("stop scrolling", "stop", null, null)]
    [InlineData("play the latest video from MKBHD", "youtube", "channel", "MKBHD")]
    [InlineData("pause the video", "media.pause", null, null)]
    public void What_is_said_about_the_screen_is_understood(string said, string name, string? slot, string? value) { var i = Router.Read(said); Assert.Equal(name, i?.Name); if (slot != null) Assert.Equal(value!.Normalize(), i![slot]); }

    [Fact] public void The_owners_own_words_are_enough_and_never_more_than_the_owner_set()
    {
        Decision D(bool named, bool tainted = true, string cap = "input.act") => k.Guardian.Evaluate(new(cap, new { app = "Google Chrome", press = "OPEN Skydive" }, Origin.Model, "spoken", "Press", tainted, named));
        Assert.Equal(Verdict.Allow, D(true).Verdict); Assert.Equal(Verdict.Ask, D(false).Verdict); Assert.Equal(Verdict.Allow, D(true, cap: "window.close").Verdict); Assert.Equal(Verdict.Ask, D(false, cap: "window.close").Verdict); Assert.Equal(Verdict.Ask, D(true, cap: "mail.send").Verdict); Assert.Equal(Verdict.Allow, D(false, cap: "view.scroll").Verdict);
        k.Guardian.SetGrant("input.act", "google chrome", "never", Origin.Owner); Assert.Equal(Verdict.Deny, D(true).Verdict); k.Guardian.EmergencyStop("test"); Assert.Equal(Verdict.Deny, D(true, cap: "view.scroll").Verdict);
    }

    [Fact] public void Asking_for_a_press_is_told_apart_from_talking()
    {
        Assert.True(Onscreen.Wanted("open the skydive one")); Assert.True(Onscreen.Wanted("स्काईडाइव वाला वीडियो चला दो")); Assert.False(Onscreen.Wanted("summarise the newest mail for me")); Assert.False(Onscreen.Wanted("thanks, that was nice")); Assert.False(Onscreen.Wanted("don't open anything"));
    }

    [Theory] // the owner's own words from 18 December, where NOVA asked instead of doing it
    [InlineData("PDF पर व्यू पे दबा", "View", "button", true)] [InlineData("click on View", "View", "button", true)] [InlineData("उस चैट को खोल दे", "+91 98765 43210", "item", true)] [InlineData("accept all पे क्लिक कर", "Accept all", "button", true)]
    [InlineData("इसको खोल", "Accept all", "button", false)] [InlineData("send कर दे", "Send", "button", true)] [InlineData("click on buy now", "Buy now", "button", false)] [InlineData("delete पे क्लिक कर", "Delete", "menu item", false)] [InlineData("that was nice", "View", "button", false)]
    public void An_order_is_done_without_asking_unless_it_cannot_be_taken_back(string said, string label, string kind, bool done) => Assert.Equal(done, Onscreen.Ordered(said, label, kind));

    [Theory] [InlineData("अनुमति है", "approve")] [InlineData("मेरी सहमति है", "approve")] [InlineData("मैंने कहा अनुमति है", "approve")] [InlineData("chrome off kar de", "window")] [InlineData("क्रोम ऑफ कर दे", "window")] [InlineData("क्रोम बंद कर दे", "window")]
    public void Yes_and_close_are_understood_the_way_the_owner_says_them(string said, string want) => Assert.Equal(want, Router.Read(said)?.Name);

    [Fact] public void Words_still_count_just_after_the_turn_ends()
    {
        var r = new Run { Words = "open the PDF" }; r.Turn(); Assert.Equal("", r.Words); Assert.Contains("open the PDF", r.Recent); r.Words = "thanks"; Assert.Contains("open the PDF", r.Recent);
    }

    [Theory]
    [InlineData("class ninth paper pattern", "9th FA2 Exam Paper Pattern 2026", true)] [InlineData("नाइंथ क्लास की पेपर पैटर्न वाली पीडीएफ", "9th FA2 Exam Paper Pattern 2026", true)] [InlineData("class 10 paper pattern", "9th FA2 Exam Paper Pattern 2026", false)] [InlineData("electricity bill november", "Electricity_Bill_Nov-2026", true)]
    [InlineData("sponsor wali invoice", "INV-204 sponsor", true)] [InlineData("holiday photo", "9th FA2 Exam Paper Pattern 2026", false)] [InlineData("budget", "Budget 2026 final (3)", true)] [InlineData("मेरी रिज्यूमे वाली फाइल", "Resume_final", true)]
    public void A_file_is_known_from_a_rough_description(string said, string name, bool fits) { var s = Described.Fits(said, name); Assert.True(s >= .6 == fits, $"{s:0.00}"); }
    [Fact] public void The_kind_and_place_of_a_file_are_heard() { Assert.Contains(".pdf", Described.Kind("wo पीडीएफ खोल")!); Assert.Null(Described.Kind("budget file")); Assert.Equal("downloads", Described.Folder("डाउनलोड फोल्डर में")); Assert.Equal("downloads", Described.Folder("in my Downloads folder")); Assert.Null(Described.Folder("open budget")); }

    [Theory]
    [InlineData("এই ট্যাবটা ক্লোজ করো।", true)]
    [InlineData("ট্যাবটা বন্ধ করো।", true)]
    [InlineData("চেস ট্যাবটা ক্লোজ করো।", true)]
    [InlineData("ইউটিউব ট্যাবটা বন্ধ করে দে।", true)]
    [InlineData("হাই মেসেজটা ডিলিট করো। সিলেক্ট করে ডিলিট করো।", false)]
    public void Bengali_close_and_action_commands_are_recognised(string said, bool closing)
    {
        Assert.True(Onscreen.Wanted(said), $"Wanted should be true for: {said}");
        Assert.Equal(closing, Onscreen.Closing(said));
    }

    [Fact]
    public void Bengali_words_containing_na_syllable_do_not_block_actions()
    {
        Assert.True(Onscreen.Wanted("নামের উপর ক্লিক করো"));
        Assert.False(Onscreen.Wanted("ক্লিক করো না"));
    }

    [Fact]
    public void Tainted_tab_and_window_close_follow_autonomous_always_grant()
    {
        Decision Eval(string cap) => k.Guardian.Evaluate(new(cap, new { app = "Google Chrome", tab = true }, Origin.Model, "spoken", "Close tab", Tainted: true, Named: false));
        Assert.Equal(Verdict.Ask, Eval("window.close").Verdict);
        Assert.Equal(Verdict.Ask, Eval("tab.close").Verdict);
        k.Settings.Set("autonomy", "autonomous", Origin.Owner);
        k.Guardian.SetGrant("window.close", "*", "always", Origin.Owner);
        k.Guardian.SetGrant("tab.close", "*", "always", Origin.Owner);
        Assert.Equal(Verdict.Allow, Eval("window.close").Verdict);
        Assert.Equal(Verdict.Allow, Eval("tab.close").Verdict);
    }

    [Fact]
    public void ChessBoard_centers_match_both_orientations()
    {
        var w = new ChessBoard(100, 200, 800, WhiteAtBottom: true, "test");
        Assert.Equal((150, 950), w.Center("a1"));
        Assert.Equal((550, 650), w.Center("e4"));
        Assert.Equal((850, 250), w.Center("h8"));
        var b = new ChessBoard(100, 200, 800, WhiteAtBottom: false, "test");
        Assert.Equal((850, 250), b.Center("a1"));
        Assert.Equal((450, 550), b.Center("e4"));
        Assert.Equal((150, 950), b.Center("h8"));
    }

    [Fact]
    public void Checkerboard_detector_finds_chess_boards_and_ignores_plain_windows()
    {
        static byte[] MakeWindow(int w, int h, int bx, int by, int sq, (byte R, byte G, byte B) light, (byte R, byte G, byte B) dark, bool withPieces)
        {
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 40; px[i + 2] = 40; px[i + 3] = 255; }
            for (int row = 0; row < 8; row++)
            for (int col = 0; col < 8; col++)
            {
                var c = ((row + col) & 1) == 0 ? light : dark;
                // Simulate yellow highlight on e2 and e4.
                if (withPieces && col == 4 && row is 4 or 6) c = (245, 246, 130);
                for (int y = by + row * sq; y < by + (row + 1) * sq; y++)
                for (int x = bx + col * sq; x < bx + (col + 1) * sq; x++)
                {
                    int o = (y * w + x) * 4;
                    bool piece = withPieces && (row is 0 or 1 or 6 or 7)
                        && x > bx + col * sq + sq * 0.25 && x < bx + col * sq + sq * 0.75
                        && y > by + row * sq + sq * 0.25 && y < by + row * sq + sq * 0.75;
                    (byte R, byte G, byte B) p = piece ? (row < 2 ? ((byte)25, (byte)25, (byte)25) : ((byte)250, (byte)250, (byte)250)) : c;
                    px[o] = p.B; px[o + 1] = p.G; px[o + 2] = p.R; px[o + 3] = 255;
                }
            }
            return px;
        }

        // Chess.com green/cream theme with pieces & move highlight
        var chessCom = MakeWindow(1280, 720, 220, 110, 64, (235, 236, 208), (119, 149, 86), true);
        var hit = HandsService.DetectCheckerboard(chessCom, 1280, 720);
        Assert.NotNull(hit);
        Assert.InRange(hit!.Value.X, 214, 226);
        Assert.InRange(hit.Value.Y, 104, 116);
        Assert.InRange(hit.Value.Size, 502, 522);

        // Plain dark image has no board
        var blank = new byte[800 * 600 * 4];
        Assert.Null(HandsService.DetectCheckerboard(blank, 800, 600));

        // Chess.com board with simulated rank labels inside a-file squares
        var withLabels = MakeWindow(1280, 720, 220, 110, 64, (235, 236, 208), (119, 149, 86), true);
        for (int row = 0; row < 8; row++)
        for (int y = 110 + row * 64 + 6; y < 110 + row * 64 + 60; y += 10)
        for (int x = 220 + 6; x < 220 + 12; x++)
        {
            int o = (y * 1280 + x) * 4;
            withLabels[o] = 30; withLabels[o + 1] = 30; withLabels[o + 2] = 30; withLabels[o + 3] = 255;
        }
        var labelHit = HandsService.DetectCheckerboard(withLabels, 1280, 720);
        Assert.NotNull(labelHit);
        Assert.InRange(labelHit!.Value.X, 214, 226);
        Assert.InRange(labelHit.Value.Size, 502, 522);
    }

    [Theory]
    [InlineData("period", 0xBE)]
    [InlineData(".", 0xBE)]
    [InlineData("comma", 0xBC)]
    [InlineData("slash", 0xBF)]
    [InlineData("f11", 0x7A)]
    [InlineData("contextmenu", 0x5D)]
    [InlineData("control", 0x11)]
    public void Key_aliases_resolve_for_shortcuts(string key, ushort vk) => Assert.Equal(vk, HandsService.KeyCode(key));

    [Fact]
    public void ScreenFrame_maps_normalized_coordinates_accurately_across_monitors()
    {
        var primary = new ScreenFrame([], 0, 0, 1920, 1080, DateTime.UtcNow, []);
        Assert.Equal((0, 0), primary.ToScreen(0, 0));
        Assert.Equal((960, 540), primary.ToScreen(500, 500));
        Assert.Equal((1919, 1079), primary.ToScreen(1000, 1000));

        var second = new ScreenFrame([], 1920, -100, 1280, 720, DateTime.UtcNow, []);
        Assert.Equal((2560, 260), second.ToScreen(500, 500));
        var (bx, by, bw, bh) = second.ToScreenBox(500, 500, 100, 100);
        Assert.Equal(128, bw);
        Assert.Equal(72, bh);
        Assert.Equal(2560 - 64, bx);
        Assert.Equal(260 - 36, by);
    }

    [Fact]
    public void Vision_thumbnail_detects_real_changes_and_ignores_identical_frames()
    {
        var a = new byte[64 * 64 * 4];
        var b = new byte[64 * 64 * 4];
        for (int i = 0; i < b.Length; i += 4) { b[i] = 200; b[i + 1] = 200; b[i + 2] = 200; b[i + 3] = 255; }
        var ta = Vision.Thumbnail(a, 64, 64);
        var tb = Vision.Thumbnail(b, 64, 64);
        Assert.Equal(0, Vision.ThumbDiff(ta, ta));
        Assert.True(Vision.ThumbDiff(ta, tb) > 100);
    }

    [Fact]
    public void Live_vision_tools_are_registered_and_respect_vision_mode()
    {
        var names = Tools.For(k, k.Assistant, "voice", "en", new Run(), (_, _) => { }, _ => { }).Select(t => t.Name).ToHashSet();
        Assert.Contains("screen_act", names);
        Assert.Contains("screen_zoom", names);
        Assert.Contains("point_at", names);
        Assert.Contains("vision_mode", names);
        Assert.Contains("chess_move", names);
        Assert.Contains("clipboard", names);
        Assert.Contains("brightness", names);
        Assert.Contains("system_status", names);
        Assert.Contains("alarm", names);
        Assert.Contains("file_read", names);
        Assert.Contains("file_write", names);
        Assert.Contains("shell_run", names);
        Assert.True(Tools.Acts("screen_act"));
    }

    [Fact]
    public void Memory_brief_and_auto_memory_support_persistent_recall()
    {
        var me = k.Memory.Entity("topic", "User");
        k.Memory.Learn(me.Id, "name", "Ritam", Certainty.Confirmed, 1, Origin.Owner, "voice");
        k.Memory.Learn(me.Id, "city", "Haldia", Certainty.Proposed, .8, Origin.Model, "chat");
        var brief = k.Memory.Brief();
        Assert.Contains("Ritam", brief);
        Assert.Contains("Haldia", brief);
    }

    [Fact]
    public void Shell_run_always_asks_approval_and_vision_patch_diff_works()
    {
        k.Settings.Set("autonomy", "autonomous", Origin.Owner);
        Assert.Equal(Verdict.Ask, k.Guardian.Evaluate(new("command.run", new { command = "echo hi" }, Origin.Model, "voice", "Run command", Tainted: false, Named: true)).Verdict);
        Assert.Equal(Verdict.Allow, k.Guardian.Evaluate(new("display.set", new { to = 70 }, Origin.Model, "voice", "Brightness")).Verdict);

        var p1 = new byte[16 * 16 * 4];
        var p2 = new byte[16 * 16 * 4];
        for (int i = 0; i < p2.Length; i += 4) { p2[i] = 100; p2[i + 1] = 100; p2[i + 2] = 100; p2[i + 3] = 255; }
        Assert.Equal(0, Vision.PatchDiff(p1, p1));
        Assert.True(Vision.PatchDiff(p1, p2) > 90);
        Assert.InRange(SystemKit.Health().RamPercent, 0, 100);
    }
}
