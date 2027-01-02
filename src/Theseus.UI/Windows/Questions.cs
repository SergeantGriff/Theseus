using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Pages;

namespace Theseus.UI.Windows;

/// <summary>Asks once more before something that can't be undone, or that changes a lot.</summary>
internal sealed class SureWindow(string title, string means, string yes, string no, Action work, bool gold = false) : SmallWindow(title, gold ? Look.Accent : Look.Orange, close =>
[
    Ui.Text(means, Look.Text, line: 27),
    Buttons(Ui.Button(yes, () =>
    {
        close();
        work();
    }), Ui.Button(no, close, gold: true))
]);

/// <summary>Turning off Self-protection or the firewall for Theseus.</summary>
internal sealed class TurnOffWindow(Shell shell, string what, string means, Func<AppSettings, AppSettings> set) : SmallWindow($"Turn off {what}?", Look.Orange, close =>
[
    Ui.Text("Theseus will be easier for malware to attack.", Look.OrangeText, line: 27),
    Ui.Text(means, Look.Text, line: 27),
    Buttons(Ui.Button("Turn off", () =>
    {
        close();
        shell.Set(set);
    }), Ui.Button("Keep it on", close, gold: true)),
    shell.Settings.AskBeforeLowering ? Ui.Text("Windows will ask you to approve this.", Look.Quiet, line: 25) : null
]);

internal sealed class PauseWindow : SmallWindow
{
    public PauseWindow(Shell shell) : this(shell, new int[1]) { }

    private PauseWindow(Shell shell, int[] chosen) : base("Pause protection?", Look.Orange, close => Inside(shell, chosen, close)) { }

    private static IEnumerable<UIElement?> Inside(Shell shell, int[] chosen, Action close)
    {
        int?[] minutes = [10, 60, null];
        string[] names = ["10 minutes", "1 hour", "Until I restart my PC"];
        var ticks = new List<Tick>();
        var rows = names.Select((name, i) =>
        {
            var tick = new Tick(name, i == chosen[0], true, Look.Accent, Look.PopPanel);
            tick.Click += (_, _) =>
            {
                chosen[0] = i;
                for (int t = 0; t < ticks.Count; t++)
                {
                    ticks[t].IsChecked = t == i;
                }
            };
            ticks.Add(tick);
            var row = Ui.Row(16, tick, Ui.Grow(Ui.Text(name, Look.Title, line: 25)), Ui.Text(minutes[i] is { } m ? $"Back on at {When.Now().AddMinutes(m):t}" : "", Look.Quiet));
            row.Background = System.Windows.Media.Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => tick.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            return (UIElement?)row;
        });
        yield return Ui.Text("New mods can load without being scanned.", Look.OrangeText, line: 27);
        yield return Inner(Ui.Rows(0, 12, rows), y: 4);
        yield return Ui.Text("Theseus turns back on by itself, then scans anything new. Mods in Quarantine stay secured.", Look.Text, line: 27);
        yield return Buttons(Ui.Button("Pause", () =>
        {
            close();
            shell.Ask(Commands.Pause, new PauseChoice(minutes[chosen[0]]));
        }), Ui.Button("Keep it on", close, gold: true));
        yield return shell.Settings.AskBeforeLowering ? Ui.Text("Windows will ask you to approve this.", Look.Quiet, line: 27) : null;
    }
}

/// <summary>Shows what "Back to recommended" changes, before it does.</summary>
internal sealed class RecommendedWindow(Shell shell, AppSettings next) : SmallWindow("Back to recommended?", Look.Accent, close => Inside(shell, next, close))
{
    private static IEnumerable<UIElement?> Inside(Shell shell, AppSettings next, Action close)
    {
        var now = shell.Settings;
        static string OnOff(bool on) => on ? "On" : "Off";
        static string Hold(HoldNewMods h) => h switch { HoldNewMods.Off => "Off", HoldNewMods.UntilScanned => "Until scanned", _ => "Until all scans finish" };
        static string CloseAt(int? flags) => flags is { } n ? $"{n} flags" : "Ask me first";
        static string Found(WhenDangerous w) => w switch { WhenDangerous.Automatic => "Automatic", WhenDangerous.AskMeFirst => "Ask me first", _ => "Just tell me" };
        static string Sites(AppSettings s) => When.Many(2 - s.RemovedSites.Count + s.TrustedSites.Count, "site");
        var changes = new (string Name, string Now, string Next)[]
        {
            ("Theseus scanner", OnOff(now.UseTheseusScanner), OnOff(next.UseTheseusScanner)), ("VirusTotal", OnOff(now.UseVirusTotal), OnOff(next.UseVirusTotal)), ("Modrinth records", OnOff(now.UseModrinth), OnOff(next.UseModrinth)),
            ("Strictness", $"{now.Strictness}", $"{next.Strictness}"), ("Hold new mods", Hold(now.Hold), Hold(next.Hold)), ("Block Minecraft during a scan", OnOff(now.BlockDuringScan), OnOff(next.BlockDuringScan)),
            ("Close Minecraft", CloseAt(now.CloseAt), CloseAt(next.CloseAt)), ("When a dangerous mod is found", Found(now.WhenDangerous), Found(next.WhenDangerous)), ("Self-protection", OnOff(now.SelfProtection), OnOff(next.SelfProtection)),
            ("Firewall for Theseus", OnOff(now.Firewall), OnOff(next.Firewall)), ("Trusted sites", Sites(now), Sites(next))
        }.Where(c => c.Now != c.Next).ToList();
        if (changes.Count == 0)
        {
            yield return Ui.Text("Everything on this page is already the way Theseus recommends it.", Look.Text, line: 27);
            yield return Ui.Button("Close", close, gold: true);
            yield break;
        }

        yield return Ui.Text("This changes back:", Look.Text, line: 27);
        yield return Inner(Ui.Rows(0, 11, changes.Select(c => (UIElement?)Ui.Row(12, Ui.Grow(Ui.Text(c.Name, Look.Title, line: 25)), Ui.Text($"{c.Now} to {c.Next}", Look.Quiet, line: 25)))));
        yield return Buttons(Ui.Button("Keep mine", close), Ui.Button("Back to recommended", () =>
        {
            close();
            shell.Set(s => s.WithRecommendedProtection());
        }, gold: true));
    }
}

internal sealed class SitesWindow : SmallWindow
{
    private static (TextBox Box, string Problem) _typed;

    public SitesWindow(Shell shell) : base("Trusted sites", null, close => Inside(shell, close), 32)
    {
        shell.Changed += Draw;
        Closed += (_, _) =>
        {
            shell.Changed -= Draw;
            _typed = default;
        };
    }

    private static IEnumerable<UIElement?> Inside(Shell shell, Action close)
    {
        var now = shell.Settings;
        var rows = new List<UIElement?>();
        foreach (var (name, site) in new[] { ("Modrinth", "modrinth.com"), ("CurseForge", "curseforge.com") }.Where(b => !now.RemovedSites.Contains(b.Item2)))
        {
            rows.Add(Ui.Row(16, Ui.Grow(Ui.Two(name, site)), Ui.Button("Remove", () => shell.Set(s => s with { RemovedSites = [.. s.RemovedSites, site] }))));
        }

        foreach (string site in now.TrustedSites)
        {
            string added = shell.Status.SiteDates.TryGetValue(site, out var day) ? "Added by you, " + When.On(day) : "Added by you";
            rows.Add(Ui.Row(16, Ui.Grow(Ui.Two(site, added)), Ui.Button("Remove", () => shell.Set(s => s with { TrustedSites = [.. s.TrustedSites.Where(t => t != site)] }))));
        }

        var (box, text) = Ui.Input("A site to trust", "Type a site, like example.com", _typed.Box?.Text ?? "", Look.Field);
        _typed.Box = text;
        void Add()
        {
            string? site = Core.Scanning.Sites.FromUser(text.Text);
            if (site is null)
            {
                shell.Say("That isn't a site", "Type only its name, like example.com.");
            }
            else if (Core.Scanning.Sites.Look(site, [], out string real) == Core.Scanning.SiteStanding.Imitates)
            {
                shell.Say("That looks like a fake site", $"Its name is almost the same as {real}. Theseus doesn't add it.");
            }
            else
            {
                text.Text = "";
                shell.Set(s => site is "modrinth.com" or "curseforge.com" ? s with { RemovedSites = [.. s.RemovedSites.Where(r => r != site)] } : s.TrustedSites.Contains(site) ? s : s with { TrustedSites = [.. s.TrustedSites, site] });
            }
        }

        text.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Add();
            }
        };
        yield return Ui.Text("You get a warning when a mod comes from any other site. Mods from trusted sites are still scanned.", Look.Text, line: 27);
        yield return Ui.Box(Look.PopPanel, 8, Ui.Pad(20, 6), rows.Count > 0 ? Ui.Rows(0, 12, rows) : Ui.Text("No site is trusted. Every mod that comes from a site gets a warning.", Look.Quiet, line: 25));
        yield return Ui.Row(10, Ui.Grow(box), Ui.Button("Add site", Add));
        yield return Ui.Text("Check the spelling. Fake sites often change one letter of a real name." + (now.AskBeforeLowering ? " Windows will ask you to approve a new site." : ""), Look.Quiet, line: 25);
        yield return Ui.At(Ui.Row(12, Ui.Button("Back to recommended", () => shell.Set(s => s with { TrustedSites = [], RemovedSites = [] })), Ui.Button("Done", close, gold: true)), HorizontalAlignment.Right);
    }
}

internal sealed class RestoreWindow(Shell shell, QuarantineView q) : SmallWindow($"Restore {q.Name}?", Look.Red, close => Inside(shell, q, close))
{
    private static IEnumerable<UIElement?> Inside(Shell shell, QuarantineView q, Action close)
    {
        var head = Ui.Text("Before you restore", Look.Title);
        head.Margin = new Thickness(0, 10, 0, 4);
        yield return q.NoLongerFlagged ? Ui.Text("Nothing flags this mod any more. It can run the next time you play.", Look.GreenText, line: 27)
            : Ui.Text("This mod is dangerous. If you restore it, it can run the next time you play.", Look.RedText, line: 27);
        yield return Inner(Ui.Col(0, head, Ui.Rows(0, 10, [Ui.Fact("Threat", Ui.Text(q.Mod.Threat, line: 25), 150), Ui.Fact("VirusTotal", Words.Engines(q.Mod), 150), Ui.Fact("Modrinth", Ui.Text(q.Mod.Modrinth.Text, line: 25), 150), Ui.Fact("Came from", Ui.Text(q.Mod.CameFrom, line: 25), 150)])), 18, 8);
        yield return Buttons(Ui.Button("Scan on RatScanner", () => shell.Browse(Shell.RatScanner), height: 44, x: 14), Ui.Button("View VirusTotal results", () => shell.Browse(Shell.VirusTotal(q.Mod.Sha256)), height: 44, x: 14));
        yield return Ui.Text("Theseus will trust this exact file. New versions will still be scanned.", Look.Text, line: 27);
        yield return Buttons(Ui.Button("Restore and trust", () =>
        {
            close();
            shell.Ask(Commands.Restore, new QuarantineChoice(q.Id));
        }, height: 44, x: 14), Ui.Button("Keep in Quarantine", close, gold: true, height: 44, x: 14));
        yield return shell.Settings.AskBeforeLowering ? Ui.Text("Windows will ask you to approve this.", Look.Quiet) : null;
    }
}

/// <summary>The second warning after "Play anyway".</summary>
internal sealed class PlayWindow : SmallWindow
{
    public PlayWindow(Shell shell, string folder, WaitView wait) : base("Play without the scan?", Look.Orange, close => Inside(shell, folder, wait, close)) { }

    private static IEnumerable<UIElement?> Inside(Shell shell, string folder, WaitView wait, Action close)
    {
        bool closed = wait.Mods.Count == 0 && wait.Closed is { Count: > 0 }; // another program is using them, so there's nothing to hold or to replace
        int n = closed ? wait.Closed!.Count : wait.Mods.Count;
        string first = closed ? wait.Closed![0] : n == 0 ? "" : wait.Mods[0].Name;
        string them = n == 1 ? "this mod" : "these mods";
        void Do(string what)
        {
            close();
            shell.Ask(what, new GameChoice(folder));
        }

        yield return Ui.Text($"{When.Many(n, wait.FirstScan ? "mod" : "new mod")} {(n == 1 ? "has" : "have")} not been fully scanned.", Look.OrangeText, line: 27);
        yield return Ui.Mixed(Look.Text, 27, Ui.In(Look.Title, first + (n > 1 ? $" and {n - 1} more" : "")), Ui.Break(), $"If {(n == 1 ? "it has" : "one of them has")} malware, it can steal your passwords as soon as Minecraft starts.");
        if (closed)
        {
            yield return Ui.Text($"Another program is using {(n == 1 ? "it" : "them")}, so Theseus can't scan {(n == 1 ? "it" : "them")} yet.", Look.Quiet, line: 27);
            yield return Buttons(Ui.Button("Play with " + them, () => Do(Commands.PlayWith)), Ui.Button("Wait for the scan", close, gold: true));
            yield break;
        }

        yield return Ui.Progress(wait.Progress, 14, "Scan progress");
        yield return Ui.Text(wait.SecondsLeft is { } left ? When.About(left) + " left." : "VirusTotal isn't responding, so nobody knows how long it takes.", Look.Quiet, line: 27);
        yield return Buttons(Ui.Button("Play with " + them, () => Do(Commands.PlayWith)), wait.HasOld ? Ui.Button("Use my old version", () => Do(Commands.PlayWithOld)) : wait.FirstScan ? Ui.Button("Close", close) : Ui.Button("Play without " + them, () => Do(Commands.PlayWithout)));
        yield return Ui.Button("Wait for the scan", close, gold: true);
    }
}
