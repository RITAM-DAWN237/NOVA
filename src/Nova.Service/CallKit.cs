using System.Diagnostics;
using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Store;

namespace Nova.Service;

public sealed record ContactEntry(string Name, string Number);

/// <summary>
/// Bluetooth / Phone Link calling helper using Windows' built-in tel: and ms-phone: handlers (zero extra packages).
/// Always stages calls through a visible confirmation card before dialing so misheard speech can never place a call.
/// </summary>
public static partial class CallKit
{
    public const string ContactsEntity = "Contacts";

    [GeneratedRegex(@"[^\d+]")]
    private static partial Regex NonDialChars();

    /// <summary>Validates and normalizes a phone number. Returns null for unsafe or invalid input.</summary>
    public static string? CleanNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        // Reject letters or URL/command characters to prevent tel: injection.
        if (s.Any(ch => char.IsLetter(ch) || ch is ';' or ':' or '/' or '\\' or '?' or '&' or '=')) return null;
        var cleaned = NonDialChars().Replace(s, "");
        if (cleaned.Count(ch => ch == '+') > 1 || (cleaned.Contains('+') && !cleaned.StartsWith('+'))) return null;
        var digits = cleaned.Count(char.IsDigit);
        return digits is >= 3 and <= 15 ? cleaned : null;
    }

    public static string FormatDisplay(string number)
    {
        if (number.StartsWith("+91") && number.Length == 13)
            return $"+91 {number[3..8]} {number[8..]}";
        if (number.StartsWith("+1") && number.Length == 12)
            return $"+1 ({number[2..5]}) {number[5..8]}-{number[8..]}";
        if (number.Length == 10 && number.All(char.IsDigit))
            return $"{number[..5]} {number[5..]}";
        return number;
    }

    public static bool SaveContact(Kernel k, string name, string rawNumber)
    {
        var clean = CleanNumber(rawNumber);
        if (clean == null) return false;
        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 48) return false;
        var entity = k.Memory.Find(ContactsEntity) ?? k.Memory.Entity("contacts", ContactsEntity);
        k.Memory.Learn(entity.Id, trimmed.ToLowerInvariant(), $"{trimmed} | {clean}", Certainty.Confirmed, 1.0, Origin.Owner, "contacts");
        return true;
    }

    public static List<ContactEntry> ListContacts(Kernel k)
    {
        var entity = k.Memory.Find(ContactsEntity);
        if (entity == null) return [];
        var list = new List<ContactEntry>();
        foreach (var f in k.Memory.About(entity.Id))
        {
            var parts = f.Value.Split('|', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && CleanNumber(parts[1]) is { } num)
                list.Add(new(parts[0], num));
            else if (CleanNumber(f.Value) is { } rawNum)
                list.Add(new(f.Key, rawNum));
        }
        return list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static ContactEntry? FindContact(Kernel k, string query)
    {
        var q = query.Trim();
        if (q.Length == 0) return null;
        var all = ListContacts(k);
        return all.FirstOrDefault(c => c.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || q.Contains(c.Name, StringComparison.OrdinalIgnoreCase));
    }

    public static bool RemoveContact(Kernel k, string name)
    {
        var entity = k.Memory.Find(ContactsEntity);
        if (entity == null) return false;
        var q = name.Trim().ToLowerInvariant();
        var hit = k.Memory.About(entity.Id).FirstOrDefault(f => f.Key.Equals(q, StringComparison.OrdinalIgnoreCase) || f.Value.StartsWith(name.Trim() + " |", StringComparison.OrdinalIgnoreCase));
        if (hit == null) return false;
        k.Memory.Forget(hit.Id, Origin.Owner);
        return true;
    }

    public static bool PhoneLinkRunning()
    {
        try { return Process.GetProcessesByName("PhoneExperienceHost").Length > 0; }
        catch { return false; }
    }

    /// <summary>Launches Windows tel: protocol (routed to Phone Link over Bluetooth when paired).</summary>
    public static (bool Ok, string Message) Dial(string rawNumber)
    {
        var clean = CleanNumber(rawNumber);
        if (clean == null) return (false, "Invalid phone number.");
        try
        {
            Process.Start(new ProcessStartInfo("tel:" + clean) { UseShellExecute = true })?.Dispose();
            return (true, $"Dialing {FormatDisplay(clean)} via Phone Link.");
        }
        catch (Exception e)
        {
            Log.Error("call dial", e);
            return (false, "Couldn't open the Windows dialer. Make sure Phone Link is set up and paired via Bluetooth.");
        }
    }

    /// <summary>Opens Windows Phone Link app directly (for Bluetooth pairing, call controls, and call history).</summary>
    public static (bool Ok, string Message) OpenPhoneLink()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-phone:") { UseShellExecute = true })?.Dispose();
            return (true, "Opened Windows Phone Link.");
        }
        catch (Exception e)
        {
            Log.Error("phone link open", e);
            return (false, "Couldn't open Windows Phone Link.");
        }
    }

    /// <summary>Builds a safe WhatsApp deep link (desktop protocol or WhatsApp Web) with optional pre-filled draft text.</summary>
    public static string? BuildWhatsAppUrl(string rawNumber, string? text = null, bool web = false)
    {
        var clean = CleanNumber(rawNumber);
        if (clean == null) return null;
        var digits = clean.TrimStart('+');
        if (digits.Length < 6) return null;
        var msg = string.IsNullOrWhiteSpace(text) ? "" : "&text=" + Uri.EscapeDataString(text.Trim());
        return web ? $"https://web.whatsapp.com/send?phone={digits}{msg}" : $"whatsapp://send?phone={digits}{msg}";
    }

    /// <summary>Opens a WhatsApp chat (with optional pre-filled draft — never auto-sends).</summary>
    public static (bool Ok, string Message) OpenWhatsApp(string rawNumber, string? text = null)
    {
        var appUrl = BuildWhatsAppUrl(rawNumber, text, web: false);
        var webUrl = BuildWhatsAppUrl(rawNumber, text, web: true);
        if (appUrl == null || webUrl == null) return (false, "Invalid phone number for WhatsApp.");
        try
        {
            Process.Start(new ProcessStartInfo(appUrl) { UseShellExecute = true })?.Dispose();
            return (true, string.IsNullOrWhiteSpace(text) ? "Opened WhatsApp chat." : "Opened WhatsApp with your draft ready (review and press Send).");
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo(webUrl) { UseShellExecute = true })?.Dispose();
                return (true, string.IsNullOrWhiteSpace(text) ? "Opened WhatsApp Web." : "Opened WhatsApp Web with your draft ready (review and press Send).");
            }
            catch (Exception e)
            {
                Log.Error("whatsapp open", e);
                return (false, "Couldn't open WhatsApp.");
            }
        }
    }

    /// <summary>Opens Discord desktop app (or Discord web fallback).</summary>
    public static (bool Ok, string Message) OpenDiscord()
    {
        try
        {
            Process.Start(new ProcessStartInfo("discord://") { UseShellExecute = true })?.Dispose();
            return (true, "Opened Discord.");
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://discord.com/app") { UseShellExecute = true })?.Dispose();
                return (true, "Opened Discord in browser.");
            }
            catch (Exception e)
            {
                Log.Error("discord open", e);
                return (false, "Couldn't open Discord.");
            }
        }
    }
}
