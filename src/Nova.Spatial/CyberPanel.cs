using System.Numerics;
using Nova.Core.Mind;

namespace Nova.Spatial;

/// <summary>Red-themed holographic Cyber Mode security dashboard (auto-opens in Cyber Mode).</summary>
public sealed class CyberPanel(Engine e, Words w) : Panel(e, w)
{
    public override string Id => "cyber";
    public override string Name => "Cyber Mode";

    public string PublicIp = "—", Geo = "Click IP & Geo", LocalIp = "—";
    public string Output = "Select a diagnostic below, or ask NOVA in Cyber Mode.";
    public int OpenPorts = -1, RiskPorts, LanCount = -1;

    protected override float Thin => .72f;

    public override void Build()
    {
        W = 492;
        H = 408;
    }

    protected override void Paint()
    {
        var accent = E.Cyber ? Tone.Crimson : Accent;
        Head("CYBER MODE · SEC OPS", Demo ? "DEMO" : "DEFENSIVE");

        float x = 20f, cw = W - 40f;

        // Top network posture card.
        E.Quad(Fx.Glass, x, 50, cw, 68, Tone.Ice, new(1, 0, .74f, 10), new(cw, 68, 1, 0), new(.12f, .52f, 0, 0), z: -1);
        Line(x + 2, 58, x + 2, 110, 3, accent.Al(.95f), .45f, z: -6);
        Text($"Public: {PublicIp}   ·   LAN: {LocalIp}", Role.Label, 13, x + 14, 60, cw - 28, Tone.Ice, .06f, 1, -8, hot: 0);
        Text(Geo, Role.Body, 12.2f, x + 14, 80, cw - 190, Tone.Mist, .08f, 1, -8);
        var portTag = OpenPorts >= 0 ? $"Ports: {OpenPorts}{(RiskPorts > 0 ? $" ({RiskPorts}!)" : "")}" : "Ports: —";
        var lanTag = LanCount >= 0 ? $"Devices: {LanCount}" : "Devices: —";
        Text($"{portTag}  ·  {lanTag}", Role.Label, 12, x + cw - 186, 82, 172, RiskPorts > 0 ? Tone.Amber : accent, .08f, 1, -8, right: true, hot: 0);

        // White-hat diagnostic buttons (2 clean rows).
        const float r1 = 130f, h = 32f;
        Button("cyber.run.geo", "IP & Geo", x, r1, 144, h, .10f, false, accent);
        Button("cyber.run.ports", "Ports", x + 152, r1, 144, h, .12f, false, accent);
        Button("cyber.run.lan", "LAN Wi-Fi", x + 304, r1, cw - 304, h, .14f, false, accent);

        const float r2 = 170f;
        Button("cyber.run.hardening", "Hardening", x, r2, 144, h, .16f, false);
        Button("cyber.run.network", "Network", x + 152, r2, 144, h, .18f, false);
        Button("cyber.run.startup", "Startup", x + 304, r2, cw - 304, h, .20f, false);

        // Output console box.
        const float oy = 214f, oh = 132f;
        E.Quad(Fx.Glass, x, oy, cw, oh, Tone.Ice, new(1, 0, .82f, 10), new(cw, oh, 1, 0), new(.08f, .50f, 0, 0), z: -1);
        Brackets(x + 4, oy + 4, cw - 8, oh - 8, 12, accent.Al(.72f), 1, -6);
        Text(Output, Role.Body, 12.6f, x + 14, oy + 12, cw - 28, Tone.Ice, .12f, 7, -8);

        // Bottom actions.
        const float by = 360f;
        Button("cyber.copy", "Copy Output", x, by, 146, 32, .22f, false);
        Button("cyber.upload", "Audit File", x + 156, by, 146, 32, .24f, false, accent);
        Button("cyber.exit", "Exit Cyber", x + 312, by, cw - 312, 32, .26f, false, Tone.Crimson);
    }
}
