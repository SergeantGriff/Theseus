using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class ProtectionPage(Shell shell) : Page(shell)
{
    private static readonly string[] Levels =
    [
        "1: Strictest.|One flag is enough. Expect many false alarms.", "2: Very strict.|False alarms happen often.", "3: Strict.|Some false alarms.", "4: Balanced, recommended.|Rare false alarms or missed threats.",
        "5: Relaxed.|Few false alarms, but new threats can be missed.", "6: Very relaxed.|New threats are often missed.", "7: Most relaxed.|Only well-known malware is caught this way."
    ];

    private TestStep[]? _test;
    private bool _testing;

    protected override Task<object?> Ask() => Task.FromResult<object?>(null);

    protected override UIElement Build()
    {
        var now = Shell.Settings;
        var pause = Shell.Status.Paused ? Ui.Button("Turn protection back on", () => Shell.Ask(Commands.Resume), gold: true) : Ui.Button("Pause protection", () => Shell.Show(new PauseWindow(Shell)));
        var methods = Setting("Scan Methods",
            Toggle("Theseus scanner", now.UseTheseusScanner ? "Reads each mod's code" : "Mods with new malware in their code won't be found.", now.UseTheseusScanner, (s, on) => s with { UseTheseusScanner = on }),
            Toggle("VirusTotal", now.UseVirusTotal ? "Uses about 70 antivirus programs" : "Malware that antivirus programs already know won't be found.", now.UseVirusTotal, (s, on) => s with { UseVirusTotal = on }),
            Toggle("Modrinth records", now.UseModrinth ? "Is it the official file?" : "Fake copies of real mods won't be noticed.", now.UseModrinth, (s, on) => s with { UseModrinth = on }));
        var does = Setting("What Theseus does",
            Ui.Row(16, Ui.Grow(Ui.Two("Hold new mods", now.Hold == HoldNewMods.Off ? "New mods can load before they're scanned." : "Keeps new mods from loading")), Ui.Choice("Hold new mods", ["Off", "Until scanned", "Until all scans finish"], (int)now.Hold, i => Shell.Set(s => s with { Hold = (HoldNewMods)i }))),
            Toggle("Block Minecraft during a scan", now.BlockDuringScan ? "Keeps Minecraft closed until new mods are scanned" : "Minecraft can start without the mods that are still being scanned.", now.BlockDuringScan, (s, on) => s with { BlockDuringScan = on }),
            Ui.Row(16, Ui.Grow(Ui.Two("Close Minecraft", now.CloseAt is null ? "You get asked first if a mod you are using turns out to be malware" : "Closes the game if a mod you are using turns out to be malware")),
                Ui.Choice("Close Minecraft", ["Ask me first", "Strict: 3 flags", "Balanced: 5 flags", "Relaxed: 7 flags"], now.CloseAt switch { 3 => 1, 5 => 2, 7 => 3, _ => 0 }, i => Shell.Set(s => s with { CloseAt = i switch { 1 => 3, 2 => 5, 3 => 7, _ => null } }))));
        var self = Setting("Protect Theseus",
            Ui.Row(16, Ui.Grow(Ui.Two("Self-protection", "Stops other programs from changing Theseus or turning it off")), new Switch("Self-protection", now.SelfProtection, on => TurnOff(on, "Self-protection", "Other programs will be able to change Theseus or turn it off.", s => s with { SelfProtection = on }))),
            Ui.Row(16, Ui.Grow(Ui.Two("Firewall for Theseus", "Protects Theseus and nothing else. It does not protect your PC or affect your other programs. Keep your regular firewall on.")), new Switch("Firewall for Theseus", now.Firewall, on => TurnOff(on, "Firewall for Theseus", "This only affects Theseus. Your regular firewall stays the way it is.", s => s with { Firewall = on }))));
        var builtIn = new[] { ("Modrinth", "modrinth.com"), ("CurseForge", "curseforge.com") }.Where(b => !now.RemovedSites.Contains(b.Item2)).Select(b => b.Item1).Concat(now.TrustedSites).ToList();
        string sites = builtIn.Count switch { 0 => "None", <= 2 => string.Join(" and ", builtIn), _ => $"{builtIn[0]}, {builtIn[1]} and {builtIn.Count - 2} more" };
        var last = Ui.Halves(24, true,
            Setting("Trusted sites", Ui.Row(16, Ui.Grow(Ui.Two(sites, "Other sites get a warning")), Ui.Button("Edit", () => Shell.Show(new SitesWindow(Shell))))),
            Setting("Test Theseus", Ui.Row(16, Ui.Grow(Ui.Two("See whether it catches a bad mod", _testing ? "Testing" : "Uses a harmless fake mod")), Ui.Button("Run test", RunTest)), _test is null ? null : Steps(_test)));
        var recommended = now.WithRecommendedProtection();
        return Ui.Col(24, Ui.Head("Protection", "Choose how strict Theseus is.", pause), Ui.Halves(24, false, methods, Strictness(now.Strictness)), does, self, last,
            Ui.At(Ui.Button("Back to recommended", () => Shell.Show(new RecommendedWindow(Shell, recommended))), HorizontalAlignment.Right));
    }

    private static PixelBox Setting(string title, params UIElement?[] rows) => Ui.Panel(Ui.Col(6, Ui.H2(title), Ui.Rows(0, 12, rows)), bottom: 10);

    private Flex Toggle(string name, string below, bool on, Func<AppSettings, bool, AppSettings> set) => Ui.Row(16, Ui.Grow(Ui.Two(name, below)), new Switch(name, on, next => Shell.Set(s => set(s, next))));

    private void TurnOff(bool on, string what, string means, Func<AppSettings, AppSettings> set)
    {
        if (on)
        {
            Shell.Set(set);
        }
        else
        {
            Shell.Show(new TurnOffWindow(Shell, what, means, set));
        }
    }

    private PixelBox Strictness(int now)
    {
        var levels = new Grid { Margin = new Thickness(-4, 0, -4, 0) };
        for (int i = 1; i <= 7; i++)
        {
            int level = i;
            bool here = i == now;
            levels.ColumnDefinitions.Add(new ColumnDefinition());
            var button = new PixelButton { Content = new TextBlock(Ui.Count(i, here ? Look.OnAccent : Look.ButtonText)) { FontSize = Look.Size(18) }, Fill = here ? Look.Accent : Look.Button, Height = 44, Margin = new Thickness(4, 0, 4, 0) };
            AutomationProperties.SetName(button, $"Level {i}{(here ? ", chosen" : "")}");
            button.Click += (_, _) => Shell.Set(s => s with { Strictness = level });
            Grid.SetColumn(button, i - 1);
            levels.Children.Add(button);
        }

        string[] words = Levels[Math.Clamp(now, 1, 7) - 1].Split('|');
        return Ui.Panel(Ui.Col(14, Ui.H2("Strictness"), Ui.Text("Antivirus flags needed to quarantine", Look.Quiet, line: 25), levels, Ui.Row(0, Ui.Grow(Ui.Text("Stricter", Look.Quiet)), Ui.Text("More relaxed", Look.Quiet)),
            Ui.Mixed(null, 25, Ui.In(Look.AccentText, words[0]), " " + words[1])), bottom: 22);
    }

    private static Flex Steps(TestStep[] steps) => Ui.Col(8, [.. steps.Select(s => (UIElement)Ui.Row(12, Ui.Dot(s.Worked ? Look.Green : Look.Red), Ui.Grow(Ui.Text(s.Text, line: 25)))),
        steps.All(s => s.Worked) ? Ui.Text("Theseus caught it.", Look.GreenText, line: 25) : Ui.Text("That didn't work. Please report this problem.", Look.RedText, line: 25)]);

    private async void RunTest()
    {
        if (_testing)
        {
            return;
        }

        (_testing, _test) = (true, null);
        Again();
        _test = await Shell.Do<TestStep[]>(Commands.SelfTest, null, 120000);
        _testing = false;
        Again();
    }
}
