using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Guardian;
using Nova.Core.Mind;
using Nova.Core.Planning;

namespace Nova.Service;

/// <summary>Works on copies of recordings with FFmpeg. The source is opened for reading only and an existing file is never replaced.</summary>
public static class Media
{
    static readonly string[] Kinds = [".mp4", ".mkv", ".mov", ".webm", ".avi", ".flv"];

    public static IEnumerable<string> Folders(Kernel k) => (k.Settings.Get("recordings.folders") is { Length: > 0 } s ? s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)]).Where(Directory.Exists);

    internal static List<FileInfo> Latest(Kernel k, DateTime? day, EnumerationOptions opt) => [.. Folders(k).SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*", opt)).Where(x => Kinds.Contains(x.Extension.ToLowerInvariant()) && (day == null || x.LastWriteTime.Date == day)).OrderByDescending(x => x.LastWriteTime).Take(4)];
    /// <summary>The newest recording that isn't one of NOVA's own edited copies.</summary>
    public static FileInfo? Newest(Kernel k) => Latest(k, null, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault(f => !f.Name.Contains(".tight"));

    public static Reply FindRecording(Kernel k, string when, string lang)
    {
        var now = k.Clock.Now; DateTime? day = Regex.IsMatch(when, @"yesterday|kal|कल", RegexOptions.IgnoreCase) ? now.LocalDateTime.Date.AddDays(-1) : Regex.IsMatch(when, @"today|aaj|आज", RegexOptions.IgnoreCase) ? now.LocalDateTime.Date : null;
        var opt = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }; var dirs = Folders(k).ToList();
        var f = Latest(k, day, opt);
        if (f.Count == 0) return new(dirs.Count == 0 ? "I don't know where your recordings are. Add the folder in settings." : $"No recording{(day != null ? " from that day" : "")} in {Phrase.List(dirs.Select(Path.GetFileName)!)}.", null, lang);
        return new($"The latest is {f[0].Name}, from {Phrase.Ago(f[0].LastWriteTime, now)}.", new("notice", [new Agenda([.. f.Select(x => new AgendaItem(x.Name, Phrase.Ago(x.LastWriteTime, now), $"{x.Length / 1e9:0.0} GB in {x.Directory!.Name}"))], "Recordings")], null, 14), lang);
    }

    static async Task<(int Code, string Err, string Out)> Run(string exe, IEnumerable<string> args, CancellationToken c)
    {
        var i = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true }; foreach (var a in args) i.ArgumentList.Add(a);
        using var p = Process.Start(i)!; Leash.Hold(p); p.PriorityClass = ProcessPriorityClass.BelowNormal; var e = p.StandardError.ReadToEndAsync(CancellationToken.None); var o = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        try { await p.WaitForExitAsync(c); } catch (OperationCanceledException) { p.Kill(true); throw; }
        return (p.ExitCode, await e, await o);
    }

    public static async Task<double> Length(string file, CancellationToken c = default) => double.TryParse((await Run("ffprobe", ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file], c)).Out.Trim(), CultureInfo.InvariantCulture, out var d) ? d : throw new InvalidOperationException("That file isn't a video I can read.");

    /// <summary>Parts worth keeping, with a little room left around speech so words are never clipped.</summary>
    public static List<(double From, double To)> Keep(string log, double length, double pad = .18, double least = .25)
    {
        var quiet = new List<(double A, double B)>(); double? a = null;
        foreach (Match m in Regex.Matches(log, @"silence_(start|end): (-?[\d.]+)")) { var t = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture); if (m.Groups[1].Value == "start") a = Math.Max(0, t); else if (a is { } s) { quiet.Add((s, t)); a = null; } }
        if (a is { } open) quiet.Add((open, length)); var keep = new List<(double, double)>(); double at = 0;
        foreach (var (s, e) in quiet) { var to = Math.Min(length, s + (s <= 0 ? 0 : pad)); if (to - at > least) keep.Add((at, to)); at = Math.Max(at, e >= length - .01 ? length : e - pad); }
        if (length - at > least) keep.Add((at, length)); return keep;
    }

    public static async Task<Outcome> CutSilence(string file, string? output = null, double floor = -35, double pause = .7, CancellationToken c = default)
    {
        if (!File.Exists(file)) return new(false, "That file doesn't exist."); var dst = output ?? Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + ".tight.mp4"); for (int n = 2; File.Exists(dst); n++) dst = Path.Combine(Path.GetDirectoryName(file)!, $"{Path.GetFileNameWithoutExtension(file)}.tight-{n}.mp4");
        var before = new FileInfo(file); var stamp = (before.Length, before.LastWriteTimeUtc); var len = await Length(file, c); var d = string.Create(CultureInfo.InvariantCulture, $"silencedetect=noise={floor}dB:d={pause}");
        var (code, log, _) = await Run("ffmpeg", ["-hide_banner", "-nostdin", "-i", file, "-vn", "-af", d, "-f", "null", "-"], c); if (code != 0) return new(false, "I couldn't analyse its audio."); var keep = Keep(log, len); var kept = keep.Sum(x => x.To - x.From);
        if (keep.Count == 0) return new(false, "The whole recording is silent, so I left it alone."); if (len - kept < 1) return new(true, "There are no long pauses to remove.", true);
        // Every cut lands on a frame, so picture and sound lose exactly the same amount and cannot drift over hundreds of cuts.
        var rate = (await Run("ffprobe", ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=avg_frame_rate", "-of", "csv=p=0", file], c)).Out.Trim().Trim(',').Split('/'); if (rate.Length != 2 || !double.TryParse(rate[0], CultureInfo.InvariantCulture, out var num) || !double.TryParse(rate[1], CultureInfo.InvariantCulture, out var den) || num <= 0 || den <= 0) return new(false, "That file has no picture I can read.");
        var fps = num / den; var cut = keep.Select(x => (A: Math.Round(x.From * fps), B: Math.Round(x.To * fps))).Where(x => x.B > x.A).ToList(); kept = cut.Sum(x => x.B - x.A) / fps; string S(double frame) => (frame / fps).ToString("0.000000", CultureInfo.InvariantCulture);
        var picture = string.Join("+", cut.Select(x => $"between(n,{x.A},{x.B - 1})")); var n2 = cut.Count;
        // FFmpeg 8.0's aselect lets everything through, so the sound is trimmed piece by piece instead.
        var sound = $"[0:a]asplit={n2}{string.Concat(cut.Select((_, i) => $"[s{i}]"))};" + string.Concat(cut.Select((x, i) => $"[s{i}]atrim=start={S(x.A)}:end={S(x.B)},asetpts=PTS-STARTPTS[p{i}];")) + string.Concat(cut.Select((_, i) => $"[p{i}]")) + $"concat=n={n2}:v=0:a=1[a]";
        var script = Path.GetTempFileName(); await File.WriteAllTextAsync(script, $"[0:v]fps={rate[0]}/{rate[1]}:start_time=0,select='{picture}',setpts=N/({rate[0]}/{rate[1]})/TB[v];{sound}", c);
        try
        {
            var gpu = await Run("ffmpeg", ["-hide_banner", "-nostdin", "-n", "-i", file, "-/filter_complex", script, "-map", "[v]", "-map", "[a]", "-c:v", "h264_nvenc", "-preset", "p5", "-cq", "19", "-c:a", "aac", "-b:a", "256k", dst], c);
            if (gpu.Code != 0) { if (File.Exists(dst)) File.Delete(dst); var cpu = await Run("ffmpeg", ["-hide_banner", "-nostdin", "-n", "-i", file, "-/filter_complex", script, "-map", "[v]", "-map", "[a]", "-c:v", "libx264", "-preset", "fast", "-crf", "18", "-c:a", "aac", "-b:a", "256k", dst], c); if (cpu.Code != 0) { Log.Info("ffmpeg: " + cpu.Err[Math.Max(0, cpu.Err.Length - 600)..]); return new(false, "FFmpeg couldn't write the edited copy."); } }
        }
        finally { File.Delete(script); }
        before.Refresh(); var real = await Length(dst, c); var good = Math.Abs(real - kept) < Math.Max(1, kept * .02) && stamp == (before.Length, before.LastWriteTimeUtc);
        return new(true, $"Removed {(len - kept < 90 ? $"{len - kept:0} seconds" : Phrase.Length((len - kept) / 60))} of silence. The original is untouched; the copy is {Path.GetFileName(dst)}.", good, new { from = len, to = real, expected = kept, cuts = keep.Count, file = dst });
    }
}
