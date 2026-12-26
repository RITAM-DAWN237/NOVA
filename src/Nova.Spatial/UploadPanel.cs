using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

public sealed record UploadListItem(string Name, string Kind, long Size, string? Note);

/// <summary>Floating holographic drag-and-drop file &amp; folder upload window matching NOVA's glass cockpit theme.</summary>
public sealed class UploadPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "upload";
    public override string Name => "Upload";
    public string Mode = "file";
    public string Status = "Drag & drop files or folders here";
    public UploadListItem[] Items = [];
    public int FileCount, FolderCount, MoreCount;
    public long TotalBytes;

    protected override bool Live => Items.Length == 0;
    protected override float Thin => .72f;

    public override void Build()
    {
        W = 468;
        H = 382;
    }

    static string SizeText(long b) => b >= 1_048_576 ? $"{b / 1_048_576.0:0.0} MB" : b >= 1024 ? $"{b / 1024.0:0} KB" : $"{b} B";
    static string IconFor(string kind) => kind switch
    {
        "folder" => "\uE8B7",
        "image" => "\uEB9F",
        "pdf" => "\uEA90",
        "word" => "\uE8A5",
        "excel" => "\uE80A",
        "ppt" => "\uE8A1",
        _ => "\uE7C3",
    };

    protected override void Paint()
    {
        var t = (float)(E.Time % 1000);
        var heading = Mode == "folder" ? "FOLDER UPLOAD" : "FILE UPLOAD";
        var tag = Demo ? "DEMO" : Items.Length == 0 ? "READY" : $"{FileCount} FILE{(FileCount == 1 ? "" : "S")}";
        Head(heading, tag);

        const float vx = 20f, vy = 52f, vw = 428f, vh = 158f;
        var q = Show(.05f, .45f);
        var pulse = .5f + .5f * MathF.Sin(t * 2.4f);

        // Recessed holographic drop zone.
        E.Quad(Fx.Glass, vx, vy, vw, vh, Tone.Ice, new(q, 0, .78f, 12), new(vw, vh, 1, 0), new(Items.Length == 0 ? .10f + .06f * pulse : .08f, .48f, 0, 0), z: -1);
        Brackets(vx + 6, vy + 6, vw - 12, vh - 12, 16, Accent.Al(Items.Length == 0 ? .65f + .3f * pulse : .75f), Show(.12f, .3f), -6);

        if (Items.Length == 0)
        {
            float cx = vx + vw / 2f, cy = vy + vh / 2f;
            Arc(cx, cy - 16, 26, 1.8f, 0, 1, Accent.Al((.38f + .22f * pulse) * q), .25f, z: -4);
            Arc(cx, cy - 16, 32, 3.0f, t * .08f, .22f, Accent.Al(.72f * q), .45f, z: -5);
            Text("\uE898", Role.Icon, 22, cx - 22, cy - 28, 44, Tone.Ice, .08f, 1, -8, center: true, hot: 0);
            Text(Mode == "folder" ? "Drop a folder here" : "Drop file(s) or a folder here", Role.Title, 17, vx + 20, cy + 20, vw - 40, Tone.Ice, .1f, 1, -8, center: true);
            Text("Code, notes, PDF, Word, Excel, PowerPoint, or images", Role.Body, 12.8f, vx + 20, cy + 46, vw - 40, Tone.Faint, .14f, 1, -6, center: true);
        }
        else
        {
            float ry = vy + 12f;
            int shown = Math.Min(Items.Length, 4);
            for (int i = 0; i < shown; i++)
            {
                var it = Items[i];
                Text(IconFor(it.Kind), Role.Icon, 15, vx + 16, ry + 4, 24, Accent, .06f + i * .03f, 1, -8, hot: 0);
                Text(it.Name, Role.Label, 14, vx + 44, ry + 1, vw - 140, Tone.Ice, .06f + i * .03f, 1, -8);
                var right = !string.IsNullOrEmpty(it.Note) ? it.Note : SizeText(it.Size);
                Text(right, Role.Body, 12, vx + vw - 118, ry + 3, 102, Tone.Mist, .08f + i * .03f, 1, -8, right: true);
                ry += 30f;
            }
            if (Items.Length + MoreCount > shown)
                Text($"+{Items.Length + MoreCount - shown} more item(s) loaded", Role.Body, 12, vx + 44, ry + 2, vw - 64, Tone.Faint, .18f, 1, -6);
        }

        // Summary line under drop zone.
        var meta = Items.Length == 0
            ? "Or click Browse File / Browse Folder below."
            : $"{FileCount} file{(FileCount == 1 ? "" : "s")}{(FolderCount > 0 ? $" · {FolderCount} folder{(FolderCount == 1 ? "" : "s")}" : "")} · {SizeText(TotalBytes)} loaded";
        Text(meta, Role.Body, 12.8f, 22, 220, W - 44, Tone.Mist, .12f, 1, -6);

        // Browse & Clear row.
        const float r1 = 250f, h1 = 32f;
        Button("upload.pick_file", "Browse File", 20, r1, 144, h1, .14f, false, Accent);
        Button("upload.pick_folder", "Browse Folder", 172, r1, 152, h1, .16f, false);
        Button("upload.clear", "Clear", 332, r1, 116, h1, .18f, false, Tone.Crimson);

        // Quick AI action row.
        const float r2 = 294f, h2 = 34f;
        var has = Items.Length > 0 || Demo;
        Button("upload.ask.summarize", "Summarize", 20, r2, 114, h2, .20f, has, Accent);
        Button("upload.ask.solve", "Solve", 142, r2, 92, h2, .22f, false);
        Button("upload.ask.explain", "Explain", 242, r2, 98, h2, .24f, false);
        Button("upload.ask.bugs", "Find Bugs", 348, r2, 100, h2, .26f, false);

        // Bottom status line.
        Text(Status, Role.Body, 13, 22, 342, W - 44, Items.Length > 0 ? Ink : Tone.Faint, .22f, 1, -6);
    }
}
