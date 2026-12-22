using Nova.Shell;

namespace Nova.Shell;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--render-sounds")
        {
            Directory.CreateDirectory(args[1]); foreach (var n in Nova.Core.Sound.Synth.Names) Nova.Core.Sound.Synth.WriteWav(Path.Combine(args[1], n + ".wav"), Nova.Core.Sound.Synth.Render(n));
            return 0;
        }
        try { return args.Contains("--preview") || args.Contains("--core") ? Preview.Run(args) : App.Run(args); }
        catch (Exception e) { Log.Error("fatal", e); return 1; }
    }
}
