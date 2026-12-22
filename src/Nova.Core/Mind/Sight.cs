using System.Text;
using System.Text.RegularExpressions;

namespace Nova.Core.Mind;

/// <summary>The owner's switch for Deep Focus mode.</summary>
public static partial class DeepFocus
{
    [GeneratedRegex(@"(?<!\w)(?:deep ?focus|overdrive|focus mode)(?!\w)|(?<!\w)(?:डीप ?फ़ोकस|डीप ?फोकस|ओवरड्राइव)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Mode();
    [GeneratedRegex(@"(?<!\w)(?:off|deactivate|disable|stop|close|end|band|bandh|hata\w*|normal|बंद|बन्द|ऑफ|ऑफ़|हटा\w*|नॉर्मल|रोक\w*)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Off();
    [GeneratedRegex(@"(?<!\w)(?:on|activate\w*|enable|start|turn|switch|use|show|mode|chalu|chaalu|dikha\w*|khol\w*|laga\w*|ऑन|ओन|आन|चालू|एक्टिवेट|मोड|शुरू|दिखा\w*|लगा\w*|खोल\w*|जगा\w*)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex On();
    [GeneratedRegex(@"(?<!\w)(?:what|who|why|how|when|which|tell me|explain|about|video|episode|search|remind|music|playlist|song|jab|agar|kya|kaise|kyon|क्या|कैसे|क्यों|कौन|जब|अगर|बताओ|वीडियो|सर्च)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Talk();

    /// <returns>True for on, false for off, null when the sentence isn't about the switch.</returns>
    public static bool? Asked(string text)
    {
        var t = text.Normalize().Trim(); if (t.Length is 0 or > 120) return null;
        var mode = Mode().IsMatch(t);
        if (!mode || Talk().IsMatch(t)) return null; var words = t.Split([' ', ',', '.', '!', '।'], StringSplitOptions.RemoveEmptyEntries).Length; if (words > 14) return null;
        if (Off().IsMatch(t)) return false;
        if (On().IsMatch(Mode().Replace(t, " "))) return true;
        return mode && words <= 4 ? true : null;
    }
}

/// <summary>Rules about things on the screen: what the owner meant, and which buttons are never pressed on a model's word alone.</summary>
public static partial class Onscreen
{
    [GeneratedRegex(@"(?<!\w)(?:buy|purchase|pay|payment|checkout|order|donate|bid|book now|submit|post|publish|go live|tweet|comment|share|upload|delete|remove|erase|trash|discard|clear|reset|format|empty|install|uninstall|download|run|allow|accept|agree|grant|authori[sz]e|approve|confirm|continue to pay|sign ?(?:in|out|up)|log ?(?:in|out)|transfer|withdraw|deposit|unsubscribe|deactivate|join|upgrade|subscribe now|save changes|apply|yes|ok|block|report|kharid\w*|hata\w*|खरीद\w*|ख़रीद\w*|भुगतान|हटा\w*|डिलीट|मिटा\w*|पोस्ट|प्रकाशित|शेयर|साझा|स्वीकार|अनुमति|पुष्टि|सबमिट|साइन|लॉग|अपलोड|डाउनलोड|इंस्टॉल|ऑर्डर|ডিলিট|মুছ\w*|হটা\w*|পোস্ট|শেয়ার|শেয়ার|কিন\w*|পেমেন্ট|সাবমিট|আপলোড|ডাউনলোড|ইন্সটল|অর্ডার)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Weighty();
    // Any wording that orders something done. Which thing is pressed is judged separately.
    [GeneratedRegex(@"(?<!\w)(?:click\w*|press|tap|hit|select|choose|pick|open|play|start|watch|go to|go back|visit|see|show|first|second|third|next|that one|yes|yeah|do it|close|shut|quit|exit|skip|pause|stop|mute|unmute|full ?screen|find|type|write|enter|expand|switch|turn|put|bring|remove|send|reply|edit|clear|replace|move|hover|right ?click|double ?click|drag|khol\w*|chala\w*|chalu|daba\w*|dikha\w*|laga\w*|chun\w*|haan|kar|karo|karna|kariye|kardo|band|dhoond\w*|dhund\w*|likh\w*|bhej\w*|rok\w*|hata\w*|jao|क्लिक|दबा\w*|खोल\w*|चला\w*|चालू|प्ले|ओपन|ऑन|ऑफ|ऑफ़|बंद|बन्द|क्लोज़?|दिखा\w*|लगा\w*|चुन\w*|सेलेक्ट|सिलेक्ट|जा|जाओ|देख\w*|हाँ|हां|पहल\w*|दूसर\w*|तीसर\w*|कर|करो|करना|करिए|कीजिए|कर\w*|ढूँ?ढ\w*|ढूंढ\w*|लिख\w*|टाइप|भेज\w*|रोक\w*|हटा\w*|फुल ?स्क्रीन|स्किप|पॉज़?|म्यूट|ক্লিক|চাপ\w*|দাব\w*|খোল\w*|খুল\w*|চালা\w*|চালু|প্লে|ওপেন|অন|অফ|বন্ধ|ক্লোজ|দেখা\w*|লাগা\w*|সিলেক্ট|বাছ\w*|চুন\w*|যা\w*|দেখ\w*|হ্যাঁ|প্রথম|দ্বিতীয়|দ্বিতীয়|তৃতীয়|তৃতীয়|কর\w*|খোঁজ\w*|খুজ\w*|লেখ\w*|লিখ\w*|টাইপ|পাঠা\w*|থামা\w*|মুছ\w*|ডিলিট|হটা\w*|কাট\w*|হোভার|রাইট ?ক্লিক)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Act();
    [GeneratedRegex(@"(?<!\w)(?:close|quit|exit|shut|kill|end|off|band|bandh|hata\w*|kaat\w*|बंद|बन्द|ऑफ|ऑफ़|क्लोज़?|हटा\w*|क्रॉस|काट\w*|বন্ধ|অফ|ক্লোজ|ক্রস|কাট\w*|হটা\w*|মুছ\w*)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Shut();
    // What reaches other people, costs money or can't be taken back. These wait for a yes even when a model was told to do them.
    [GeneratedRegex(@"(?<!\w)(?:buy|purchase|pay|payment|checkout|order|donate|bid|book now|submit|post|publish|go live|tweet|upload|delete|remove|erase|trash|format|empty|install|uninstall|transfer|withdraw|deposit|deactivate|authori[sz]e|grant|continue to pay|upgrade|kharid\w*|खरीद\w*|ख़रीद\w*|भुगतान|डिलीट|मिटा\w*|पोस्ट|प्रकाशित|सबमिट|अपलोड|इंस्टॉल|ऑर्डर|ডিলিট|মুছ\w*|পোস্ট|সাবমিট|আপলোড|ইন্সটল|অর্ডার|কিন\w*|পেমেন্ট)(?!\w)", RegexOptions.IgnoreCase)] private static partial Regex Heavy();
    static readonly HashSet<string> Filler = ["video", "videos", "wala", "wali", "wale", "the", "a", "an", "that", "this", "one", "link", "button", "tab", "clip", "on", "of", "for", "in", "to", "me", "my", "please", "named", "called", "titled", "about", "with", "which", "says", "is", "ka", "ki", "ke", "ko", "pe", "par", "mein", "woh", "wo", "jo", "ek", "वाला", "वाली", "वाले", "वीडियो", "विडियो", "को", "का", "की", "के", "पर", "पे", "में", "वो", "वह", "यह", "ये", "उस", "जो", "एक", "बटन", "लिंक"];

    /// <summary>A short label that names something hard to take back. A long link is a title to read, so words inside it don't count.</summary>
    public static bool Risky(string label, string kind) => Weighty().IsMatch(label) && !(kind is "link" or "text" && label.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 5);
    /// <summary>What always waits for a yes when a model presses it: sending, paying, publishing, deleting, installing.</summary>
    public static bool Grave(string label, string kind) => Risky(label, kind) && Heavy().IsMatch(label);
    /// <summary>Whether the owner's own words ask for something to be closed.</summary>
    public static bool Closing(string ownersWords) => Shut().IsMatch(ownersWords);
    /// <summary>The owner ordered it, so it is done without asking: anything ordinary, and a weightier button when they said its name.</summary>
    public static bool Ordered(string ownersWords, string label, string kind) => Wanted(ownersWords) && (!Risky(label, kind) || !Grave(label, kind) && Fits(label, ownersWords) >= .8);
    /// <summary>Whether a minimised app may be brought up. It can hold private chats, so only the owner's own words do that, never something read on a page, and never while the screen is being recorded or shared.</summary>
    public static bool MayRaise(string ownersWords, string app, Quiet mode, bool foreign) => !foreign && mode is not (Quiet.Recording or Quiet.Meeting or Quiet.Privacy) && !Never().IsMatch(ownersWords) && (Wanted(ownersWords) || Fits(app, ownersWords) >= .7);
    /// <summary>Whether the owner's own words ask for something to be pressed, opened or played.</summary>
    public static bool Wanted(string ownersWords) => Act().IsMatch(ownersWords) && !Never().IsMatch(ownersWords);
    [GeneratedRegex(@"(?<!\w)(?:don'?t|do not|never|mat|मत)(?!\w)|(?:^|[\s,।!?])(?:না|নয়|নয়|করো না|করবেন না)(?:$|[\s,।!?])", RegexOptions.IgnoreCase)] private static partial Regex Never();

    static string[] Words(string s) { var b = new StringBuilder(); foreach (var ch in s.Normalize().ToLowerInvariant()) b.Append(char.IsLetterOrDigit(ch) || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark ? ch : ' '); return b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries); }

    /// <summary>How well a description fits a title, from 0 to 1. The words may come in any order, and in the other script: "स्काईडाइव वाला वीडियो" fits "OPEN Skydive".</summary>
    public static double Fits(string said, string label)
    {
        // A phone number is written with spaces and a country code, and is easily misheard by a digit or two.
        string a = string.Concat(said.Where(char.IsAsciiDigit)), z = string.Concat(label.Where(char.IsAsciiDigit)); if (a.Length >= 8 && z.Length >= 8) { a = a[^Math.Min(10, a.Length)..]; z = z[^Math.Min(10, z.Length)..]; if (a == z) return .96; if (a.Length == z.Length && a.Zip(z).Count(p => p.First != p.Second) <= 2) return .8; }
        var all = Words(said); var want = all.Where(w => !Filler.Contains(w)).ToArray(); if (want.Length == 0) want = all; var have = Words(label); if (want.Length == 0 || have.Length == 0) return 0;
        double got = 0; var used = new HashSet<int>();
        foreach (var w in want) { var (best, at) = (0.0, -1); for (int i = 0; i < have.Length; i++) if (!used.Contains(i) && Same(w, have[i]) is var s && s > best) (best, at) = (s, i); if (at >= 0) { used.Add(at); got += best; } }
        return .92 * got / want.Length + .08 * Math.Min(1, used.Count / (double)have.Length);
    }

    /// <summary>How alike two single words are, in either script.</summary>
    public static double Alike(string a, string b) => Same(a, b);
    static double Same(string a, string b)
    {
        if (a == b) return 1; var cross = Hindi(a) != Hindi(b); int n = Math.Min(a.Length, b.Length);
        if (!cross) return n >= 4 && (b.StartsWith(a) || a.StartsWith(b)) ? .92 : n >= 5 && (Near(a, b) || Stem(a, b) >= 5 && Stem(a, b) >= .64 * Math.Max(a.Length, b.Length)) ? .85 : 0;
        string x = Bones(a), y = Bones(b); if (x.Length < 2 || y.Length < 2) return 0; return x == y ? .95 : Math.Min(x.Length, y.Length) >= 3 && (y.StartsWith(x) || x.StartsWith(y)) ? .85 : 0;
    }
    static int Stem(string a, string b) { int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; return i; }
    static bool Hindi(string s) => s.Any(c => c is >= 'ऀ' and <= 'ॿ');
    static bool Near(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false; int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; int j = 0; while (j < a.Length - i && j < b.Length - i && a[^(j + 1)] == b[^(j + 1)]) j++; return Math.Max(a.Length, b.Length) - i - j <= 1;
    }
    /// <summary>The consonants of a word, so the same name compares equal in Devanagari and in Latin letters.</summary>
    public static string Bones(string w)
    {
        var s = w.ToLowerInvariant(); var b = new StringBuilder(); void Add(char c) { if (b.Length == 0 || b[^1] != c) b.Append(c); }
        if (Hindi(s)) { foreach (var ch in s.Normalize(NormalizationForm.FormD)) if (Sounds.TryGetValue(ch, out var c)) Add(c); return b.ToString(); }
        s = s.Replace("ph", "f").Replace("sh", "s").Replace("tch", "c").Replace("ch", "C").Replace("ck", "k").Replace("qu", "kv").Replace("x", "ks"); if (s.EndsWith("ge")) s = s[..^2] + "j";
        for (int i = 0; i < s.Length; i++) { var ch = s[i]; if (ch is 'a' or 'e' or 'i' or 'o' or 'u' or 'y' || ch == 'h' && i > 0) continue; Add(ch switch { 'C' => 'c', 'c' => i + 1 < s.Length && s[i + 1] is 'e' or 'i' or 'y' ? 's' : 'k', 'q' => 'k', 'w' => 'v', 'z' => 'j', _ => ch }); }
        return b.ToString();
    }
    static readonly Dictionary<char, char> Sounds = new()
    {
        ['क'] = 'k', ['ख'] = 'k', ['ग'] = 'g', ['घ'] = 'g', ['ङ'] = 'n', ['च'] = 'c', ['छ'] = 'c', ['ज'] = 'j', ['झ'] = 'j', ['ञ'] = 'n', ['ट'] = 't', ['ठ'] = 't', ['ड'] = 'd', ['ढ'] = 'd', ['ण'] = 'n', ['त'] = 't', ['थ'] = 't', ['द'] = 'd', ['ध'] = 'd', ['न'] = 'n',
        ['प'] = 'p', ['फ'] = 'f', ['ब'] = 'b', ['भ'] = 'b', ['म'] = 'm', ['र'] = 'r', ['ल'] = 'l', ['व'] = 'v', ['श'] = 's', ['ष'] = 's', ['स'] = 's', ['ह'] = 'h', ['ं'] = 'n', ['ँ'] = 'n',
    };
}
