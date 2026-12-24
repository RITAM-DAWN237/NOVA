using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Nova.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Nova.Service;

public sealed record LensHit(string Title, string Domain, string Snippet, string Url);

/// <summary>
/// Google-Lens-style web lookup (zero extra API keys): searches live web results for an identified object/text
/// via DuckDuckGo HTML with Wikipedia fallback, and supports copying a camera snapshot as CF_DIB to the Windows
/// clipboard for instant Ctrl+V paste into lens.google.com.
/// </summary>
public static partial class LensSearch
{
    static readonly HttpClient Http = MakeClient();
    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        return c;
    }

    [GeneratedRegex(@"<a[^>]+class=""result__a""[^>]+href=""(?<url>[^""]+)""[^>]*>(?<title>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DdgLink();
    [GeneratedRegex(@"<a[^>]+class=""result__snippet""[^>]*>(?<snip>.*?)</a>|<div[^>]+class=""result__snippet""[^>]*>(?<snip>.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DdgSnippet();
    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();

    static string CleanHtml(string raw) => WebUtility.HtmlDecode(Tags().Replace(raw, " ")).Replace('\n', ' ').Replace('\r', ' ').Trim();

    public static string? UnwrapDdgUrl(string href)
    {
        href = WebUtility.HtmlDecode(href);
        if (href.StartsWith("//")) href = "https:" + href;
        if (Uri.TryCreate(href, UriKind.Absolute, out var u))
        {
            if (u.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase) && u.Query.Contains("uddg="))
            {
                foreach (var pair in u.Query.TrimStart('?').Split('&'))
                {
                    if (pair.StartsWith("uddg=", StringComparison.OrdinalIgnoreCase))
                    {
                        var target = Uri.UnescapeDataString(pair[5..]);
                        return IsSafeHttps(target) ? target : null;
                    }
                }
            }
            return IsSafeHttps(href) ? href : null;
        }
        return null;
    }

    public static bool IsSafeHttps(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(u.UserInfo)
        && u.Host.Contains('.');

    static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase) : "";

    public static List<LensHit> ParseDdgHtml(string html, int max = 5)
    {
        var results = new List<LensHit>();
        var links = DdgLink().Matches(html);
        var snips = DdgSnippet().Matches(html);
        for (int i = 0; i < links.Count && results.Count < max; i++)
        {
            var url = UnwrapDdgUrl(links[i].Groups["url"].Value);
            if (url == null) continue;
            var title = Regex.Replace(CleanHtml(links[i].Groups["title"].Value), @"\s{2,}", " ");
            if (title.Length < 2) continue;
            var snip = i < snips.Count ? Regex.Replace(CleanHtml(snips[i].Groups["snip"].Value), @"\s{2,}", " ") : "";
            if (snip.Length > 150) snip = snip[..147] + "…";
            if (results.Any(r => r.Url == url)) continue;
            results.Add(new(title.Length > 84 ? title[..81] + "…" : title, HostOf(url), snip, url));
        }
        return results;
    }

    public static async Task<List<LensHit>> Search(string query, string mode = "info", CancellationToken c = default)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        var q = mode.ToLowerInvariant() switch
        {
            "product" => query + " price specs",
            "solve" => query + " solution explanation",
            _ => query,
        };
        if (q.Length > 140) q = q[..140];

        var hits = new List<LensHit>();
        try
        {
            var html = await Http.GetStringAsync("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(q), c);
            hits.AddRange(ParseDdgHtml(html, 5));
        }
        catch (Exception e) { Log.Info("lens ddg search: " + e.Message); }

        // Wikipedia fallback keeps Lens useful even if DDG rate-limits.
        if (hits.Count < 2)
        {
            try
            {
                var wiki = await Knowledge.Look(query, "en", c);
                if (wiki != null && IsSafeHttps(wiki.Url))
                {
                    var snip = wiki.Extract.Length > 150 ? wiki.Extract[..147] + "…" : wiki.Extract;
                    hits.Add(new(wiki.Title, "en.wikipedia.org", snip, wiki.Url));
                }
            }
            catch (Exception e) { Log.Info("lens wiki fallback: " + e.Message); }
        }
        return hits;
    }

    // ---- Win32 CF_DIB image clipboard writer (zero WinForms/WPF dependency) ----
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(nint hWnd);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetClipboardData(uint fmt, nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GlobalLock(nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalUnlock(nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GlobalFree(nint mem);
    const uint CF_DIB = 8, GMEM_MOVEABLE = 0x0002;

    /// <summary>Converts a JPEG camera frame into a Windows DIB and places it on the clipboard for Ctrl+V into Google Lens.</summary>
    public static async Task<bool> CopyJpegToClipboard(byte[] jpeg)
    {
        if (jpeg.Length == 0) return false;
        try
        {
            using var ms = new InMemoryRandomAccessStream();
            using (var dw = new DataWriter(ms.GetOutputStreamAt(0)))
            {
                dw.WriteBytes(jpeg);
                await dw.StoreAsync();
                await dw.FlushAsync();
                dw.DetachStream();
            }
            ms.Seek(0);
            var dec = await BitmapDecoder.CreateAsync(ms);
            int w = (int)dec.PixelWidth, h = (int)dec.PixelHeight;
            var px = (await dec.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();

            int stride = w * 4;
            int imgBytes = stride * h;
            const int header = 40;
            var dib = new byte[header + imgBytes];
            // BITMAPINFOHEADER (bottom-up BGRA32)
            BitConverter.TryWriteBytes(dib.AsSpan(0, 4), header);
            BitConverter.TryWriteBytes(dib.AsSpan(4, 4), w);
            BitConverter.TryWriteBytes(dib.AsSpan(8, 4), h);
            BitConverter.TryWriteBytes(dib.AsSpan(12, 2), (short)1);
            BitConverter.TryWriteBytes(dib.AsSpan(14, 2), (short)32);
            BitConverter.TryWriteBytes(dib.AsSpan(20, 4), imgBytes);
            for (int y = 0; y < h; y++)
                System.Buffer.BlockCopy(px, (h - 1 - y) * stride, dib, header + y * stride, stride);

            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var th = new Thread(() =>
            {
                nint mem = 0;
                try
                {
                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        if (OpenClipboard(0))
                        {
                            try
                            {
                                EmptyClipboard();
                                mem = GlobalAlloc(GMEM_MOVEABLE, (nuint)dib.Length);
                                if (mem == 0) { done.SetResult(false); return; }
                                var ptr = GlobalLock(mem);
                                if (ptr == 0) { GlobalFree(mem); mem = 0; done.SetResult(false); return; }
                                Marshal.Copy(dib, 0, ptr, dib.Length);
                                GlobalUnlock(mem);
                                if (SetClipboardData(CF_DIB, mem) == 0) { GlobalFree(mem); mem = 0; done.SetResult(false); return; }
                                mem = 0;
                                done.SetResult(true);
                                return;
                            }
                            finally { if (mem != 0) GlobalFree(mem); CloseClipboard(); }
                        }
                        Thread.Sleep(25);
                    }
                    done.SetResult(false);
                }
                catch { done.SetResult(false); }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            return await done.Task;
        }
        catch (Exception e) { Log.Error("lens clipboard", e); return false; }
    }
}
