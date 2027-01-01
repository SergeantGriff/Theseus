using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class DashboardPage(Shell shell) : Page(shell)
{
    protected override Task<object?> Ask() => Task.FromResult<object?>(new { Shell.Status.Installed, Shell.Status.LastFullScan, Shell.Status.Scan, Day = When.Now().Date, Shell.Status.PausedUntil });

    protected override UIElement Build()
    {
        var s = Shell.Status;
        var numbers = new Grid();
        void Number(string number, string what)
        {
            numbers.ColumnDefinitions.Add(new ColumnDefinition());
            var words = new StackPanel();
            int digits = number.TakeWhile(char.IsAsciiDigit).Count();
            var big = Ui.Mixed(Look.Title, 0, Ui.Count(number[..digits]), number[digits..]);
            big.FontSize = Look.Size(36);
            words.Children.Add(big);
            words.Children.Add(Ui.Text(what, Look.Quiet));
            var cell = new Border { Padding = Ui.Pad(22, 16), BorderBrush = Look.Line, BorderThickness = new Thickness(numbers.Children.Count > 0 ? 2 : 0, 0, 0, 0), Child = words };
            Grid.SetColumn(cell, numbers.Children.Count);
            numbers.Children.Add(cell);
        }

        Number(s.Installed.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Installed == 1 ? "mod scanned" : "mods scanned");
        Number(s.InQuarantine.ToString(System.Globalization.CultureInfo.InvariantCulture), "in Quarantine");
        Number(s.LastFullScan is { } last ? Capital(When.Ago(last)) : "Not yet", "last full scan");

        var (title, below, color) = State(s);
        var top = Ui.Row(26, Ui.Shield(132), Ui.Grow(Ui.Col(8, Ui.H1(title), Ui.Text(below, color, line: 27))),
            new Border { MinWidth = 226, Child = Ui.Col(16, Ui.Button(s.Scan.Length > 0 ? "See the scan" : "Scan with Theseus", () =>
            {
                if (s.Scan.Length == 0)
                {
                    Shell.Ask(Commands.FullScan);
                }

                Shell.Open("Scan", "");
            }, gold: true, height: 48, x: 10), Ui.Button("Report a problem", () => Shell.Show(new ReportWindow(Shell)), height: 44, x: 10)) });
        return Ui.Col(26, top, Ui.Box(Look.Panel, 8, default, numbers), Ui.Columns(30, false, (new GridLength(376), Ui.Col(24, Methods(s), Attention(s))), (new GridLength(1, GridUnitType.Star), Tools())));
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>The headline. It's only orange or red when the protection itself has a problem, not when a mod waits for a choice.</summary>
    public static (string Title, string Below, Brush Color) State(StatusAnswer s)
    {
        var broken = s.Methods.Where(m => m.Value == "Not working").Select(m => m.Key).Union(s.Broken).ToList();
        var off = s.Methods.Where(m => m.Value == "Off").Select(m => m.Key).ToList();
        return s.DangerousRan ? ("A dangerous mod ran", "It's in Quarantine now. Open the notification to see what to do.", Look.RedText)
            : s.Paused ? ("Protection is paused", s.PausedUntil is { } until ? $"It turns back on by itself at {When.Time(until)}." : "It turns back on when you restart your PC.", Look.OrangeText)
            : s.Methods.GetValueOrDefault("VirusTotal") == "Not working" && !s.HasVirusTotalKey ? ("You're not fully protected", "VirusTotal needs your key. Add it in Settings.", Look.OrangeText)
            : broken.Count > 0 ? ("You're not fully protected", $"Not working right now: {string.Join(", ", broken)}.", Look.OrangeText)
            : off.Count > 0 ? ("You're protected", $"{string.Join(" and ", off)} {(off.Count == 1 ? "is" : "are")} turned off.", Look.Quiet)
            : ("You're protected", "All Scan Methods are working.", Look.Quiet);
    }

    private static PixelBox Methods(StatusAnswer s)
    {
        var all = new StackPanel();
        var head = Ui.H2("Scan Methods");
        head.Margin = new Thickness(0, 0, 0, 6);
        all.Children.Add(head);
        foreach (var (name, state) in s.Methods)
        {
            var (dot, word) = state switch { "Working" => (Look.Green, Look.GreenText), "Off" => (Look.Off, Look.Quiet), _ => (Look.Orange, Look.OrangeText) };
            all.Children.Add(new Border { MinHeight = 50, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 2), Child = Ui.Row(12, Ui.Dot(dot), Ui.Grow(Ui.Text(name, Look.Title)), Ui.Text(state, word)) });
        }

        return Ui.Panel(all, 20, 16, 16);
    }

    private Flex? Attention(StatusAnswer s)
    {
        if (s.Attention.Count == 0)
        {
            return null;
        }

        return Ui.Col(12, [Ui.H2("Needs attention"), .. s.Attention.Take(4).Select(m => (UIElement)Ui.Box(Look.OrangePanel, 8, Ui.Pad(16, 14),
            Ui.Row(12, Ui.Grow(Ui.Two(m.Name, m.Rating == ModRating.Dangerous ? m.Threat : m.Reasons.Count > 0 ? m.Reasons[0] : m.Scanner.Text, Look.Text)), Ui.Button("Open", () => Shell.Open("Mods", m.Sha256), height: 44)))),
            s.Attention.Count > 4 ? Ui.Link($"{s.Attention.Count - 4} more", () => Shell.Open("Mods", "")) : null]);
    }

    // Each of these does the same as its setting.
    private PixelBox Tools()
    {
        var now = Shell.Settings;
        var all = new StackPanel();
        var head = Ui.H2("Tools");
        head.Margin = new Thickness(0, 0, 0, 6);
        all.Children.Add(head);
        void Tool(string name, string how, bool on, Func<AppSettings, bool, AppSettings> set)
        {
            var words = Ui.Mixed(Look.Title, 0, name + " ", Ui.In(Look.Quiet, on ? how : ""));
            all.Children.Add(new Border { MinHeight = 52, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 2), Child = Ui.Row(14, Ui.Grow(words), Ui.OnOff(name, on, next => Shell.Set(s => set(s, next)))) });
        }

        Tool("Hold new mods", now.Hold == HoldNewMods.UntilScanned ? "Until scanned" : "Until all scans finish", now.Hold != HoldNewMods.Off, (s, on) => s with { Hold = on ? HoldNewMods.UntilAllScansFinish : HoldNewMods.Off });
        Tool("Quarantine", now.WhenDangerous == WhenDangerous.AskMeFirst ? "Asks you first" : "Dangerous mods", now.WhenDangerous != WhenDangerous.JustTellMe, (s, on) => s with { WhenDangerous = on ? WhenDangerous.Automatic : WhenDangerous.JustTellMe });
        Tool("Block Minecraft during a scan", "", now.BlockDuringScan, (s, on) => s with { BlockDuringScan = on });
        Tool("Close Minecraft", $"If {now.CloseAt} antiviruses flag a mod", now.CloseAt is not null, (s, on) => s with { CloseAt = on ? 5 : null });
        Tool("Old mod versions", "Keeps one of each mod", now.KeepOldVersions, (s, on) => s with { KeepOldVersions = on });
        Tool("Backups", "Your game settings", now.BackUpAutomatically, (s, on) => s with { BackUpAutomatically = on });
        return Ui.Panel(all, 20, 16, 16);
    }
}
