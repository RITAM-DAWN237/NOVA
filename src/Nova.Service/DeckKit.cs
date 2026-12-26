using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nova.Core;
using Nova.Hands;
using Windows.Media.Control;

namespace Nova.Service;

public sealed record DeckSnapshot(
    string Track,
    string Artist,
    string App,
    bool Playing,
    bool HasMedia,
    int Volume,
    bool Muted,
    int Brightness,
    bool DarkMode,
    int Battery,
    bool Charging,
    bool HasBattery,
    int Humour = 50,
    bool Cyber = false);

/// <summary>Live Windows Media + Quick Settings controller for NOVA's holographic Media &amp; Quick-Settings Deck.</summary>
public static class DeckKit
{
    static readonly Dictionary<string, string> SettingsUris = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wifi"] = "ms-settings:network-wifi",
        ["bluetooth"] = "ms-settings:bluetooth",
        ["sound"] = "ms-settings:sound",
        ["display"] = "ms-settings:display",
        ["battery"] = "ms-settings:batterysaver",
    };

    static int _cachedBrightness = -1;
    static DateTime _brightnessAt = DateTime.MinValue;

    public static bool IsAllowedSetting(string key) => SettingsUris.ContainsKey(key);

    public static (bool Ok, string Message) OpenSetting(string key)
    {
        if (!SettingsUris.TryGetValue(key.Trim(), out var uri))
            return (false, $"Unknown settings page “{key}”.");
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            return (true, $"Opened {key} settings.");
        }
        catch (Exception e)
        {
            Log.Error("deck setting " + key, e);
            return (false, $"Couldn't open {key} settings.");
        }
    }

    public static bool DarkModeGet()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            var apps = k?.GetValue("AppsUseLightTheme");
            return apps is int v ? v == 0 : true;
        }
        catch { return true; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessageTimeoutW(nint hWnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    public static (bool Ok, bool DarkMode) DarkModeSet(bool dark)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", true);
            if (k == null) return (false, DarkModeGet());
            int val = dark ? 0 : 1;
            k.SetValue("AppsUseLightTheme", val, RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", val, RegistryValueKind.DWord);
            SendMessageTimeoutW(0xFFFF, 0x001A, 0, "ImmersiveColorSet", 0x0002, 500, out _);
            return (true, dark);
        }
        catch (Exception e)
        {
            Log.Error("dark mode", e);
            return (false, DarkModeGet());
        }
    }

    public static async Task<(string Title, string Artist, string App, bool Playing, bool HasMedia)> NowPlaying()
    {
        try
        {
            var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = mgr.GetCurrentSession();
            if (session == null) return ("Nothing playing", "", "", false, false);
            var info = await session.TryGetMediaPropertiesAsync();
            var pb = session.GetPlaybackInfo();
            var playing = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var title = string.IsNullOrWhiteSpace(info?.Title) ? "Active media" : info.Title.Trim();
            var artist = info?.Artist?.Trim() ?? "";
            var app = session.SourceAppUserModelId ?? "";
            if (app.Contains('!')) app = app.Split('!')[0];
            if (app.Contains('.')) app = app.Split('.')[^1];
            return (title, artist, app, playing, true);
        }
        catch
        {
            return ("Nothing playing", "", "", false, false);
        }
    }

    public static async Task<(bool Ok, string Message)> MediaControl(string op)
    {
        try
        {
            var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var s = mgr.GetCurrentSession();
            if (s == null) return (false, "Nothing is playing.");
            var ok = op.ToLowerInvariant() switch
            {
                "toggle" => await s.TryTogglePlayPauseAsync(),
                "play" => await s.TryPlayAsync(),
                "pause" => await s.TryPauseAsync(),
                "next" => await s.TrySkipNextAsync(),
                "prev" or "previous" => await s.TrySkipPreviousAsync(),
                _ => false,
            };
            return ok ? (true, "Done.") : (false, "The player didn't respond.");
        }
        catch (Exception e)
        {
            Log.Error("deck media " + op, e);
            return (false, "Couldn't control media playback.");
        }
    }

    public static int CachedBrightness(bool force = false)
    {
        if (!force && (DateTime.UtcNow - _brightnessAt).TotalSeconds < 8)
            return _cachedBrightness;
        var b = SystemKit.BrightnessGet();
        _cachedBrightness = b ?? -1;
        _brightnessAt = DateTime.UtcNow;
        return _cachedBrightness;
    }

    public static int StepBrightness(int delta)
    {
        var cur = CachedBrightness();
        if (cur < 0) return -1;
        var next = Math.Clamp(cur + delta, 5, 100);
        var res = SystemKit.BrightnessSet(next);
        if (res.Ok) { _cachedBrightness = next; _brightnessAt = DateTime.UtcNow; }
        return _cachedBrightness;
    }

    public static async Task<DeckSnapshot> Snapshot(bool refreshBrightness = false, int humour = 50, bool cyber = false)
    {
        var (title, artist, app, playing, hasMedia) = await NowPlaying();
        int vol = 0; bool muted = false;
        try { (vol, muted) = Sound.Read(); } catch { }
        var bright = CachedBrightness(refreshBrightness);
        var dark = DarkModeGet();
        var hp = SystemKit.Health();
        return new(title, artist, app, playing, hasMedia, vol, muted, bright, dark, hp.BatteryPercent, hp.Charging, hp.HasBattery, Math.Clamp(humour, 0, 100), cyber);
    }
}
