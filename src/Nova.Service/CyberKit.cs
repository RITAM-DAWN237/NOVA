using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Nova.Core;

namespace Nova.Service;

/// <summary>
/// Strictly read-only, passive, white-hat cybersecurity &amp; network diagnostics for NOVA's red Cyber Mode.
/// Zero exploitation, zero brute-forcing, zero unauthorized scanning, zero external NuGet packages.
/// </summary>
public static partial class CyberKit
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly int[] RiskyPorts = [21, 23, 135, 139, 445, 3389];
    static string _lastPublicIp = "—", _lastGeo = "Click IP & Geo", _lastOutput = "Select a diagnostic below, or ask NOVA in Cyber Mode.";
    static int _lastOpenPorts = -1, _lastRiskPorts, _lastLanCount = -1;

    static void RememberOutput(string text) => _lastOutput = text.Length > 420 ? text[..417] + "…" : text;

    public static object DashboardPayload()
    {
        var localIp = FirstLocalIp();
        return new
        {
            publicIp = _lastPublicIp,
            geo = _lastGeo,
            localIp,
            openPorts = _lastOpenPorts,
            riskPorts = _lastRiskPorts,
            lanCount = _lastLanCount,
            output = _lastOutput,
        };
    }

    static string FirstLocalIp()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "—";
        }
        catch { return "—"; }
    }

    public static string ListeningPorts()
    {
        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            var ports = props.GetActiveTcpListeners().Select(e => e.Port).Distinct().Order().ToList();
            var risky = ports.Where(RiskyPorts.Contains).ToList();
            _lastOpenPorts = ports.Count;
            _lastRiskPorts = risky.Count;
            var eps = props.GetActiveTcpListeners()
                .OrderBy(e => e.Port)
                .Select(e => $"{e.Address}:{e.Port}")
                .Distinct()
                .Take(24)
                .ToList();
            var warn = risky.Count > 0 ? $"\nRisk-watch ports open: {string.Join(", ", risky)}" : "\nNo Telnet/FTP/SMB/RDP risk ports detected.";
            var txt = eps.Count == 0 ? "No active TCP listening ports reported." : $"Listening TCP ports ({ports.Count} unique): {string.Join(", ", eps)}{warn}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "Couldn't read listening ports: " + e.Message; }
    }

    public static string NetworkSummary()
    {
        try
        {
            var lines = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var ip = ni.GetIPProperties();
                var v4 = ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address.ToString()).ToArray();
                var gw = ip.GatewayAddresses.Select(g => g.Address.ToString()).Where(s => s != "0.0.0.0").ToArray();
                var dns = ip.DnsAddresses.Select(d => d.ToString()).Take(3).ToArray();
                if (v4.Length == 0 && dns.Length == 0) continue;
                lines.Add($"{ni.Name}: IP {string.Join(", ", v4)}{(gw.Length > 0 ? $" | GW {string.Join(", ", gw)}" : "")}{(dns.Length > 0 ? $" | DNS {string.Join(", ", dns)}" : "")}");
            }
            var txt = lines.Count == 0 ? "No active network interfaces found." : string.Join("\n", lines);
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "Couldn't read network info: " + e.Message; }
    }

    public static string FileHash(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "File not found.";
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 250 * 1024 * 1024) return "File is too large (>250 MB) for quick hashing.";
            using var fs = File.OpenRead(path);
            var sha = Convert.ToHexStringLower(SHA256.HashData(fs));
            var txt = $"{info.Name} ({info.Length:N0} bytes)\nSHA-256: {sha}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "Couldn't hash file: " + e.Message; }
    }

    public static async Task<string> IpGeo(string? target = null, CancellationToken c = default)
    {
        var q = (target ?? "").Trim();
        if (q.Length > 0 && !IPAddress.TryParse(q, out _))
        {
            // Resolve domain name to its public IP first.
            if (Uri.TryCreate(q, UriKind.Absolute, out var u)) q = u.Host;
            try
            {
                var addrs = await Dns.GetHostAddressesAsync(q, c);
                var pick = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
                if (pick == null) return $"Could not resolve “{q}”.";
                q = pick.ToString();
            }
            catch (Exception e) { return $"Could not resolve “{q}”: {e.Message}"; }
        }
        try
        {
            var url = string.IsNullOrEmpty(q) ? "https://ipwho.is/" : "https://ipwho.is/" + Uri.EscapeDataString(q);
            var json = await Http.GetStringAsync(url, c);
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("success", out var succ) && succ.ValueKind == JsonValueKind.False)
                return r.TryGetProperty("message", out var msg) ? $"GeoIP error: {msg.GetString()}" : "GeoIP lookup failed.";
            var ip = r.Str("ip") ?? q;
            var city = r.Str("city") ?? "";
            var reg = r.Str("region") ?? "";
            var country = r.Str("country") ?? "";
            var isp = r.TryGetProperty("connection", out var conn) ? conn.Str("isp") ?? conn.Str("org") ?? "" : "";
            var tz = r.TryGetProperty("timezone", out var tzEl) ? tzEl.Str("id") ?? "" : "";
            var loc = string.Join(", ", new[] { city, reg, country }.Where(s => s.Length > 0));
            if (string.IsNullOrEmpty(q) || string.IsNullOrEmpty(target)) { _lastPublicIp = ip; _lastGeo = loc.Length > 0 ? loc : "Unknown"; }
            var txt = $"IP: {ip}\nApprox location: {(loc.Length > 0 ? loc : "Unknown")} (city/ISP level only)\nISP: {(isp.Length > 0 ? isp : "—")}  |  TZ: {(tz.Length > 0 ? tz : "—")}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "GeoIP lookup failed: " + e.Message; }
    }

    public static async Task<string> HttpHeadersAudit(string rawUrl, CancellationToken c = default)
    {
        var url = rawUrl.Trim();
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"))
            return "Invalid URL.";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, u);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, c);
            bool Has(string name) => resp.Headers.Contains(name) || resp.Content.Headers.Contains(name);
            string[] checks = ["Strict-Transport-Security", "Content-Security-Policy", "X-Frame-Options", "X-Content-Type-Options", "Referrer-Policy", "Permissions-Policy"];
            var present = checks.Where(Has).ToList();
            var missing = checks.Where(h => !Has(h)).ToList();
            int score = present.Count + (u.Scheme == "https" ? 1 : 0);
            var grade = score >= 6 ? "A" : score >= 5 ? "B" : score >= 3 ? "C" : score >= 2 ? "D" : "F";
            var txt = $"{u.Host} Security Headers Grade: {grade} ({present.Count}/{checks.Length})\nPresent: {(present.Count > 0 ? string.Join(", ", present) : "none")}\nMissing: {(missing.Count > 0 ? string.Join(", ", missing) : "none")}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return $"Header audit failed for {u.Host}: {e.Message}"; }
    }

    public static async Task<string> DnsRecon(string domain, CancellationToken c = default)
    {
        var d = domain.Trim();
        if (Uri.TryCreate(d, UriKind.Absolute, out var u)) d = u.Host;
        d = d.Split('/')[0].Trim();
        if (d.Length < 3 || !d.Contains('.') || d.Any(char.IsWhiteSpace)) return "Invalid domain.";
        async Task<string[]> Query(string name, string type)
        {
            try
            {
                var json = await Http.GetStringAsync($"https://dns.google/resolve?name={Uri.EscapeDataString(name)}&type={type}", c);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("Answer", out var ans) || ans.ValueKind != JsonValueKind.Array) return [];
                return [.. ans.EnumerateArray().Select(a => a.Str("data") ?? "").Where(s => s.Length > 0).Take(4)];
            }
            catch { return []; }
        }
        var aRecs = await Query(d, "A");
        var mxRecs = await Query(d, "MX");
        var txtRecs = await Query(d, "TXT");
        var dmarc = await Query("_dmarc." + d, "TXT");
        var spf = txtRecs.Any(t => t.Contains("v=spf1", StringComparison.OrdinalIgnoreCase));
        var dmOk = dmarc.Any(t => t.Contains("v=DMARC1", StringComparison.OrdinalIgnoreCase));
        var txt = $"DNS Recon: {d}\nA: {(aRecs.Length > 0 ? string.Join(", ", aRecs) : "none")}\nMX: {(mxRecs.Length > 0 ? string.Join(", ", mxRecs) : "none")}\nSPF: {(spf ? "Present" : "Missing")}  |  DMARC: {(dmOk ? "Present" : "Missing")}";
        RememberOutput(txt);
        return txt;
    }

    static readonly string[] RiskyTlds = [".zip", ".mov", ".tk", ".ml", ".ga", ".cf", ".gq", ".top", ".xyz", ".click", ".buzz"];

    public static string UrlRiskCheck(string rawUrl)
    {
        var s = rawUrl.Trim();
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return "HIGH RISK: Malformed URL.";
        var flags = new List<string>();
        int risk = 0;
        if (u.Scheme != "https") { flags.Add("Not HTTPS (unencrypted)"); risk += 2; }
        if (!string.IsNullOrEmpty(u.UserInfo)) { flags.Add("Contains user:pass@ trick"); risk += 4; }
        if (IPAddress.TryParse(u.Host, out _)) { flags.Add("Uses raw IP address instead of domain"); risk += 3; }
        if (u.Host.Contains("xn--", StringComparison.OrdinalIgnoreCase)) { flags.Add("Punycode homograph (xn--) lookalike risk"); risk += 4; }
        if (RiskyTlds.Any(t => u.Host.EndsWith(t, StringComparison.OrdinalIgnoreCase))) { flags.Add("Commonly abused TLD"); risk += 2; }
        if (u.Host.Count(c => c == '.') >= 4) { flags.Add("Excessive subdomains"); risk += 2; }
        if (u.Query.Length > 180) { flags.Add("Very long query string"); risk += 1; }
        var level = risk >= 4 ? "HIGH" : risk >= 2 ? "MEDIUM" : "LOW";
        var txt = $"URL Risk: {level} ({u.Host})\n{(flags.Count > 0 ? "Flags: " + string.Join("; ", flags) : "No obvious phishing patterns detected.")}";
        RememberOutput(txt);
        return txt;
    }

    [GeneratedRegex(@"(?<ip>\d{1,3}(?:\.\d{1,3}){3})\s+(?<mac>[0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})\s+(?<type>\w+)")]
    private static partial Regex ArpLine();

    public static List<(string Ip, string Mac, string Type)> ParseArp(string output)
    {
        var list = new List<(string, string, string)>();
        foreach (Match m in ArpLine().Matches(output))
        {
            var ip = m.Groups["ip"].Value;
            var mac = m.Groups["mac"].Value.ToLowerInvariant();
            if (mac is "ff-ff-ff-ff-ff-ff" || ip.EndsWith(".255") || ip.StartsWith("224.") || ip.StartsWith("239.")) continue;
            list.Add((ip, mac, m.Groups["type"].Value));
        }
        return list;
    }

    public static string LanDevices()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("arp", "-a") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            if (p == null) return "Couldn't run arp.";
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            var list = ParseArp(output);
            _lastLanCount = list.Count;
            var txt = list.Count == 0
                ? "No LAN devices cached yet."
                : $"LAN / Wi-Fi devices ({list.Count} cached):\n" + string.Join("\n", list.Take(12).Select(d => $"{d.Ip,-15}  {d.Mac}  ({d.Type})"));
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "LAN device check failed: " + e.Message; }
    }

    public static async Task<string> PasswordCheck(string password, bool checkBreach = false, CancellationToken c = default)
    {
        if (string.IsNullOrEmpty(password)) return "No password provided.";
        int charset = 0;
        if (password.Any(char.IsLower)) charset += 26;
        if (password.Any(char.IsUpper)) charset += 26;
        if (password.Any(char.IsDigit)) charset += 10;
        if (password.Any(ch => !char.IsLetterOrDigit(ch))) charset += 32;
        double entropy = password.Length * Math.Log2(Math.Max(1, charset));
        var rating = entropy >= 80 ? "VERY STRONG" : entropy >= 60 ? "STRONG" : entropy >= 40 ? "FAIR" : "WEAK";
        var breach = "";
        if (checkBreach)
        {
            try
            {
                var sha1 = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
                var prefix = sha1[..5];
                var suffix = sha1[5..];
                var body = await Http.GetStringAsync($"https://api.pwnedpasswords.com/range/{prefix}", c);
                var hit = body.Split('\n').FirstOrDefault(l => l.StartsWith(suffix, StringComparison.OrdinalIgnoreCase));
                breach = hit != null ? $" | BREACHED ({hit.Split(':')[1].Trim()} sightings — change it!)" : " | Not found in known breaches (k-anonymity checked).";
            }
            catch { breach = " | Breach check unavailable offline."; }
        }
        return $"Password strength: {rating} (~{entropy:0} bits entropy, length {password.Length}){breach}";
    }

    public static string CryptoTool(string op, string input)
    {
        try
        {
            var act = op.ToLowerInvariant().Trim();
            string res = act switch
            {
                "b64_encode" => Convert.ToBase64String(Encoding.UTF8.GetBytes(input)),
                "b64_decode" => Encoding.UTF8.GetString(Convert.FromBase64String(input.Trim())),
                "hex_encode" => Convert.ToHexStringLower(Encoding.UTF8.GetBytes(input)),
                "hex_decode" => Encoding.UTF8.GetString(Convert.FromHexString(input.Replace(" ", "").Replace(":", "").Trim())),
                "url_encode" => Uri.EscapeDataString(input),
                "url_decode" => Uri.UnescapeDataString(input),
                "rot13" => new string(input.Select(c => c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26) : c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c).ToArray()),
                "sha256" => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input))),
                "sha1" => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(input))),
                "md5" => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(input))),
                "jwt_decode" => DecodeJwt(input),
                "cidr" => CalcCidr(input),
                _ => $"Unknown crypto op “{op}”.",
            };
            RememberOutput(res);
            return res;
        }
        catch (Exception e) { return $"Crypto error ({op}): {e.Message}"; }
    }

    static string DecodeJwt(string token)
    {
        var parts = token.Trim().Split('.');
        if (parts.Length < 2) return "Not a valid JWT (expected header.payload.signature).";
        static string Part(string p) => Encoding.UTF8.GetString(Convert.FromBase64String(p.Replace('-', '+').Replace('_', '/').PadRight((p.Length + 3) / 4 * 4, '=')));
        return $"Header: {Part(parts[0])}\nPayload: {Part(parts[1])}";
    }

    static string CalcCidr(string cidr)
    {
        var parts = cidr.Trim().Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || !int.TryParse(parts[1], out var prefix) || prefix is < 0 or > 32)
            return "Use IPv4 CIDR like 192.168.1.0/24.";
        uint addr = BitConverter.ToUInt32(ip.GetAddressBytes().Reverse().ToArray(), 0);
        uint mask = prefix == 0 ? 0 : 0xFFFFFFFFu << (32 - prefix);
        uint net = addr & mask;
        uint bcast = net | ~mask;
        long total = 1L << (32 - prefix);
        long usable = prefix >= 31 ? total : Math.Max(0, total - 2);
        static string Fmt(uint v) => string.Join('.', BitConverter.GetBytes(v).Reverse());
        return $"CIDR {parts[0]}/{prefix}\nMask: {Fmt(mask)} | Network: {Fmt(net)}\nBroadcast: {Fmt(bcast)} | Usable hosts: {usable:N0}";
    }

    [GeneratedRegex(@"(AIza[0-9A-Za-z\-_]{20,}|sk-[0-9A-Za-z\-_]{20,}|ghp_[0-9A-Za-z]{20,}|AKIA[0-9A-Z]{16})")]
    private static partial Regex SecretRx();

    public static string ScanSecrets(string text)
    {
        var hits = new List<string>();
        if (SecretRx().IsMatch(text)) hits.Add("Potential hardcoded API key / cloud secret detected");
        if (Regex.IsMatch(text, @"\b(MD5|SHA1)\s*\(", RegexOptions.IgnoreCase)) hits.Add("Weak hash algorithm (MD5/SHA1)");
        if (Regex.IsMatch(text, @"\beval\s*\(|\bexec\s*\(", RegexOptions.IgnoreCase)) hits.Add("Dynamic code execution (eval/exec)");
        if (Regex.IsMatch(text, @"Access-Control-Allow-Origin\s*[:=]\s*['""]?\*", RegexOptions.IgnoreCase)) hits.Add("Wildcard CORS (*)");
        if (Regex.IsMatch(text, @"(SELECT|INSERT|UPDATE|DELETE)\s+.*['""]\s*\+", RegexOptions.IgnoreCase)) hits.Add("Possible SQL string concatenation (SQLi risk)");
        var txt = hits.Count == 0 ? "Static scan clean — no common secret/OWASP patterns matched." : "Findings:\n- " + string.Join("\n- ", hits);
        RememberOutput(txt);
        return txt;
    }

    public static string HardeningAudit()
    {
        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            var ports = props.GetActiveTcpListeners().Select(e => e.Port).Distinct().ToList();
            var risky = ports.Where(RiskyPorts.Contains).Order().ToList();
            _lastOpenPorts = ports.Count;
            _lastRiskPorts = risky.Count;

            string fw = "Unknown", def = "Unknown";
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"$fw=(Get-NetFirewallProfile -ErrorAction SilentlyContinue | Where-Object {$_.Enabled}).Count; $mp=(Get-MpComputerStatus -ErrorAction SilentlyContinue).RealTimeProtectionEnabled; Write-Output ('FW=' + $fw + ';DEF=' + $mp)\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                if (p != null)
                {
                    var line = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(6000);
                    foreach (var part in line.Split(';'))
                    {
                        if (part.StartsWith("FW=")) fw = part[3..] + "/3 profiles enabled";
                        if (part.StartsWith("DEF=")) def = part[4..].Equals("True", StringComparison.OrdinalIgnoreCase) ? "Active" : "OFF / Unknown";
                    }
                }
            }
            catch { }

            var txt = $"Hardening Audit\nFirewall: {fw}\nDefender RTP: {def}\nOpen TCP ports: {ports.Count} | Risk-watch: {(risky.Count > 0 ? string.Join(", ", risky) : "none")}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return "Hardening audit failed: " + e.Message; }
    }

    public static async Task<string> InspectTls(string hostOrUrl, CancellationToken c = default)
    {
        var host = hostOrUrl.Trim();
        if (Uri.TryCreate(host, UriKind.Absolute, out var u)) host = u.Host;
        host = host.Split('/', ':')[0].Trim();
        if (host.Length < 3 || !host.Contains('.') || host.Any(char.IsWhiteSpace))
            return "Invalid hostname.";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(c);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 443, cts.Token);
            using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token);
            if (ssl.RemoteCertificate is not { } rc) return $"No TLS certificate returned by {host}.";
            using var cert = new X509Certificate2(rc);
            var days = (cert.NotAfter.ToUniversalTime() - DateTime.UtcNow).TotalDays;
            var status = days < 0 ? "EXPIRED" : days < 14 ? "EXPIRING SOON" : "Valid";
            var txt = $"{host} TLS: {status} ({days:0} days left)\nProtocol: {ssl.SslProtocol}\nIssuer: {cert.Issuer}\nExpires: {cert.NotAfter:yyyy-MM-dd}";
            RememberOutput(txt);
            return txt;
        }
        catch (Exception e) { return $"Couldn't inspect TLS for {host}: {e.Message}"; }
    }

    public static string StartupAudit()
    {
        var items = new List<string>();
        void ReadRun(RegistryKey root, string sub, string label)
        {
            try
            {
                using var key = root.OpenSubKey(sub, false);
                if (key == null) return;
                foreach (var name in key.GetValueNames())
                {
                    var val = key.GetValue(name)?.ToString() ?? "";
                    if (val.Length > 70) val = val[..67] + "…";
                    items.Add($"[{label}] {name} -> {val}");
                }
            }
            catch { }
        }
        ReadRun(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU");
        ReadRun(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM");
        try
        {
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir))
                    items.Add($"[Startup] {Path.GetFileName(f)}");
        }
        catch { }
        var txt = items.Count == 0 ? "No startup Run entries found." : $"Startup Entries ({items.Count}):\n" + string.Join("\n", items.Take(12));
        RememberOutput(txt);
        return txt;
    }

    public static string Prompt(bool active) => active
        ? "SPECIALIST MODE: CYBER MODE (ACTIVE — RED THEME). You are a defensive white-hat cybersecurity & computer science specialist. Help with networking, IP geolocation, HTTP security headers, DNS/SPF/DMARC, phishing URL checks, LAN device checks, CTF/crypto decoding, password security, Windows hardening, OWASP code/secrets auditing, OS/DBMS/algorithms, and authorized CTF labs. Strictly defensive/legal: never write exploits, malware, credential stealers, or attack/track unauthorized targets. Use cyber_check for diagnostics."
        : "";
}
