using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Nova.Core.Guardian;

namespace Nova.Hands;

public sealed record HealthInfo(int BatteryPercent, bool HasBattery, bool Charging, int BatteryMinutesLeft, int RamPercent, double RamUsedGb, double RamTotalGb);

/// <summary>Zero-bloat Windows OS controls using built-in Win32 and WMI APIs (0 MB extra software).</summary>
public static class SystemKit
{
    const uint CF_UNICODETEXT = 13;
    const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(nint hWnd);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern nint GetClipboardData(uint fmt);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetClipboardData(uint fmt, nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint GlobalLock(nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalUnlock(nint mem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalFree(nint mem);

    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS { public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, MemoryLoad; public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual; }

    static T RunSta<T>(Func<T> f)
    {
        T result = default!; Exception? err = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { err = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(3000);
        if (err != null) throw err;
        return result;
    }

    public static string? ClipboardGet() => RunSta(() =>
    {
        for (int i = 0; i < 5; i++)
        {
            if (OpenClipboard(0))
            {
                try
                {
                    var h = GetClipboardData(CF_UNICODETEXT);
                    if (h == 0) return "";
                    var p = GlobalLock(h);
                    if (p == 0) return "";
                    try { return Marshal.PtrToStringUni(p) ?? ""; }
                    finally { GlobalUnlock(h); }
                }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(25);
        }
        return null;
    });

    public static bool ClipboardSet(string text) => RunSta(() =>
    {
        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        for (int i = 0; i < 5; i++)
        {
            if (OpenClipboard(0))
            {
                nint mem = 0;
                try
                {
                    EmptyClipboard();
                    mem = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
                    if (mem == 0) return false;
                    var p = GlobalLock(mem);
                    if (p == 0) { GlobalFree(mem); return false; }
                    Marshal.Copy(bytes, 0, p, bytes.Length);
                    GlobalUnlock(mem);
                    if (SetClipboardData(CF_UNICODETEXT, mem) == 0) { GlobalFree(mem); return false; }
                    mem = 0; // owned by Windows now
                    return true;
                }
                finally { if (mem != 0) GlobalFree(mem); CloseClipboard(); }
            }
            Thread.Sleep(25);
        }
        return false;
    });

    public static HealthInfo Health()
    {
        GetSystemPowerStatus(out var p);
        bool hasBat = p.BatteryFlag != 128 && p.BatteryLifePercent <= 100;
        bool charging = p.AcLineStatus == 1;
        int mins = hasBat && p.BatteryLifeTime > 0 ? p.BatteryLifeTime / 60 : -1;

        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        double totalGb = m.TotalPhys / 1073741824.0;
        double usedGb = (m.TotalPhys - m.AvailPhys) / 1073741824.0;
        return new(hasBat ? p.BatteryLifePercent : -1, hasBat, charging, mins, (int)m.MemoryLoad, Math.Round(usedGb, 1), Math.Round(totalGb, 1));
    }

    public static int? BrightnessGet()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"(Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightness -ErrorAction Stop | Select-Object -First 1).CurrentBrightness\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (p == null) return null;
            var text = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(5000);
            return int.TryParse(text, out var v) ? Math.Clamp(v, 0, 100) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }

    public static Outcome BrightnessSet(int percent)
    {
        if (!HandsService.InputArmed) return new(false, "Display control is off in this copy of NOVA.");
        int to = Math.Clamp(percent, 5, 100);
        try
        {
            var cmd = $"$m = Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightnessMethods -ErrorAction Stop | Select-Object -First 1; Invoke-CimMethod -InputObject $m -MethodName WmiSetBrightness -Arguments @{{Timeout=1; Brightness={to}}} | Out-Null";
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"{cmd}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            if (p == null) return new(false, "Couldn't start brightness control.");
            var err = p.StandardError.ReadToEnd().Trim();
            p.WaitForExit(6000);
            if (p.ExitCode != 0) return new(false, string.IsNullOrWhiteSpace(err) ? "This display doesn't expose software brightness control." : "Brightness control unavailable on this display.");
            return new(true, $"Brightness set to {to} percent.", true, new { to });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new(false, "Brightness control isn't available on this PC.");
        }
    }

    public static async Task<Outcome> RunShell(string command, int timeoutSec = 20, CancellationToken c = default)
    {
        if (!HandsService.InputArmed) return new(false, "Command execution is off in this copy of NOVA.");
        if (string.IsNullOrWhiteSpace(command)) return new(false, "Command is empty.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(c);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSec, 2, 60)));

        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(command);

        try
        {
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start PowerShell.");
            var outTask = p.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = p.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (!p.HasExited) p.Kill(true); } catch { }
                return new(false, c.IsCancellationRequested ? "Cancelled." : $"Command timed out after {timeoutSec}s.");
            }
            var stdout = (await outTask).Trim();
            var stderr = (await errTask).Trim();
            var combined = string.Join("\n", new[] { stdout, stderr.Length > 0 ? "[stderr]\n" + stderr : "" }.Where(s => s.Length > 0));
            if (combined.Length > 4000) combined = combined[..4000] + "\n…(truncated)";
            return new(p.ExitCode == 0, combined.Length > 0 ? combined : (p.ExitCode == 0 ? "Command finished with no output." : $"Exited with code {p.ExitCode}."), p.ExitCode == 0, new { exitCode = p.ExitCode });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new(false, e.Message);
        }
    }
}
