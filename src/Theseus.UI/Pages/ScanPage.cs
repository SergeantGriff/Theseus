using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;

namespace Theseus.UI.Pages;

internal sealed class ScanPage(Shell shell) : Page(shell)
{
    private ScanView _scan = new();
    private ScanTimeAnswer _time = new(0, null);
    private AskedView[] _asked = [];
    private ModView[] _mods = [];
    private FoundPack[] _packs = [];
    private bool _all, _running, _finished;

    protected override async Task<object?> Ask()
    {
        _scan = await Brain.Ask<ScanView>(Commands.ScanProgress, new ResultsChoice(_all)) ?? new ScanView();
        _asked = await Brain.Ask<AskedView[]>(Commands.AskedFiles) ?? [];
        if (_scan.Kind.Length == 0)
        {
            _time = await Brain.Ask<ScanTimeAnswer>(Commands.ScanTime) ?? _time;
            _mods = await Brain.Ask<ModView[]>(Commands.Mods) ?? [];
            _packs = Shell.Settings.FindPacks == OtherPacks.AskMe ? await Brain.Ask<FoundPack[]>(Commands.Packs) ?? [] : [];
        }

        return new { _scan, _time, _asked, _packs, Next = Shell.Status.NextScan?.Date, Folders = _mods.GroupBy(m => m.Folder).Select(g => g.Key + g.Count()), _mods.Length };
    }

    public void ScanThese(IEnumerable<string> files) => Shell.Ask(Commands.ScanFiles, new PathsChoice([.. files]));

    protected override UIElement Build()
    {
        bool was = _running;
        _running = _scan.Kind.Length > 0;
        _finished = !_running && (was || _finished) && _scan.All > 0; // the results stay until the user presses Done
        if (_running || _finished)
        {
            return Ui.Col(24, Ui.Head("Scan", _running ? "You can keep playing while this runs." : "The scan is done."), Running(), Results(), _asked.Length > 0 ? AskedFor() : null);
        }

        return Ui.Col(24, Ui.Head("Scan", "New mods are scanned automatically."), Ui.Halves(24, true, Full(), OneFile()), _asked.Length > 0 ? AskedFor() : null, Folders(), _packs.Length > 0 ? OtherPacksFound() : null, FindPacks(), Recheck());
    }

    // ---- while it runs

    private PixelBox Running()
    {
        var buttons = _running ? Ui.Row(12, Ui.Button(_scan.Paused ? "Go on" : "Pause", () => Shell.Ask(Commands.PauseScan, new ScanPause(!_scan.Paused)), height: 44), _scan.Kind == "First scan" ? null : Ui.Button("Stop scan", () => Shell.Ask(Commands.StopScan), height: 44))
            : Ui.Row(12, Ui.Button("Done", () =>
            {
                _finished = false;
                Again();
            }, gold: true, height: 44));
        var numbers = new Grid { Margin = new Thickness(-20, 0, 0, 0) };
        void Number(object n, int? all, string what, Brush color)
        {
            numbers.ColumnDefinitions.Add(new ColumnDefinition());
            var big = all is null ? Ui.Mixed(color, 0, Ui.Count(n, color)) : Ui.Mixed(color, 0, Ui.Count(n, color), " of ", Ui.Count(all, color));
            big.FontSize = Look.Size(36);
            var cell = new Border { Padding = new Thickness(20, 0, 0, 0), BorderBrush = Look.Line, BorderThickness = new Thickness(2, 0, 0, 0), Child = Ui.Col(0, big, Ui.Text(what, Look.Quiet)) };
            Grid.SetColumn(cell, numbers.Children.Count);
            numbers.Children.Add(cell);
        }

        Number(_scan.Done, _scan.All, _scan.Done == 1 ? "mod scanned" : "mods scanned", Look.Title);
        Number(_scan.Clean, null, "clean", Look.GreenText);
        Number(_scan.Suspicious, null, "suspicious", Look.OrangeText);
        Number(_scan.Dangerous, null, "dangerous", Look.RedText);
        return Ui.Panel(Ui.Col(18, Ui.Row(12, Ui.Grow(Ui.H2(_running ? _scan.Kind : "Finished")), buttons), Ui.Progress(_scan.All == 0 ? 0 : _scan.Done / (double)_scan.All, 16, "Scan progress"),
            _running ? Ui.Row(12, Ui.Grow(Ui.Text(_scan.Paused ? "Paused" : _scan.Current.Length > 0 ? "Scanning " + _scan.Current : "Starting", Look.Quiet)), Ui.Text(_scan.Paused ? "" : _scan.SecondsLeft is { } left ? When.About(left) + " left" : "Waiting for VirusTotal", Look.Quiet)) : null, numbers), 22, 22, 22);
    }

    private PixelBox Results()
    {
        var rows = _scan.Results.Take(200).Select(m => (UIElement?)ResultRow(m));
        var head = Ui.Row(12, Ui.Grow(Ui.H2(_running ? "Results so far" : "Results")), Ui.Choice("Show", ["Flagged only", "Show all"], _all ? 1 : 0, i =>
        {
            _all = i == 1;
            Shell.Ask(Commands.Status); // asks again with that
        }));
        head.Margin = new Thickness(0, 0, 0, 12);
        return Ui.Panel(Ui.Col(0, head, _scan.Results.Count == 0 ? Padded(Ui.Text(_all ? "No results yet." : "Nothing was flagged.", Look.Quiet, line: 25)) : WithLineOnTop(Ui.Rows(0, 14, rows))), bottom: 8);
    }

    private static Border Padded(UIElement what) => new() { Padding = Ui.Pad(0, 12), Child = what };

    private static Border WithLineOnTop(UIElement what) => new() { BorderBrush = Look.Line, BorderThickness = new Thickness(0, 2, 0, 0), Child = what };

    private Flex ResultRow(ModView m)
    {
        var (word, color) = Words.Rating(m);
        bool dangerous = m.Rating == ModRating.Dangerous;
        string below = dangerous ? m.Threat + (m.Path.Length == 0 ? ". Moved to Quarantine" : "") : m.Reasons.Count > 0 ? m.Reasons[0] : m.Version;
        return Ui.Row(16, Ui.Dot(color), Ui.Grow(Ui.Two(m.Name, below)), Ui.Text(word, color), Ui.Button(dangerous && m.Path.Length == 0 ? "Open Quarantine" : "Details", () => Shell.Open("Mods", dangerous && m.Path.Length == 0 ? "quarantine" : m.Sha256), height: 44));
    }

    // ---- before that

    private PixelBox Full()
    {
        string time = _time.Mods == 0 ? "There are no mods yet" : $"{When.About(_time.Seconds ?? 0)} for {When.Many(_time.Mods, "mod")}";
        var button = Ui.At(Ui.Button("Start full scan", () => Shell.Ask(Commands.FullScan), gold: true, height: 44), HorizontalAlignment.Left);
        return Ui.Panel(Ui.Col(14, Ui.H2("Full scan"), Ui.Text("Scans all your mods again.", Look.Quiet, line: 27), Ui.Text(time, Look.Quiet), Ui.Space(), button), 22, 22, 22);
    }

    private PixelBox OneFile()
    {
        var words = Ui.Mixed(Look.Quiet, 27, Ui.In(Look.Title, "Drop a mod, folder or modpack here"), Ui.Break(), "Or anywhere else on this page");
        words.TextAlignment = TextAlignment.Center;
        var drop = new Grid();
        drop.Children.Add(new System.Windows.Shapes.Rectangle { Stroke = Look.Off, StrokeThickness = 3, StrokeDashArray = [3, 2] });
        drop.Children.Add(new Border { Padding = Ui.Pad(16, 26), Child = words });
        return Ui.Panel(Ui.Col(14, Ui.H2("Scan a file"), drop, Ui.Row(12, Ui.Button("Choose a file", () =>
        {
            var ask = new OpenFileDialog { Filter = "Mods and modpacks|*.jar;*.mrpack;*.zip|All files|*.*", Multiselect = true };
            if (ask.ShowDialog() == true)
            {
                ScanThese(ask.FileNames);
            }
        }, height: 44), Ui.Button("Choose a folder", () =>
        {
            if (Folder() is { } folder)
            {
                ScanThese([folder]);
            }
        }, height: 44))), 22, 22, 22);
    }

    private static string? Folder()
    {
        var ask = new OpenFolderDialog();
        return ask.ShowDialog() == true ? ask.FolderName : null;
    }

    private PixelBox AskedFor()
    {
        var head = Ui.Row(12, Ui.Grow(Ui.H2(_asked.Length == 1 ? "Your file" : "Your files")), Ui.Button("Done", () => ScanThese([]), height: 44));
        var rows = _asked.Take(100).Select(a =>
        {
            string file = Path.GetFileName(a.Path);
            if (a.Mod is not { } m)
            {
                return (UIElement?)Ui.Row(16, Ui.Dot(a.Problem.Length > 0 ? Look.Orange : Look.Off), Ui.Grow(Ui.Two(file, a.Problem.Length > 0 ? a.Problem + "." : "Waiting")));
            }

            var (word, color) = m.Rating is ModRating.Clean or ModRating.NewToVirusTotal ? ("No threats found", Look.GreenText) : Words.Rating(m);
            string below = m.Rating switch
            {
                ModRating.Scanning => "Scanning",
                ModRating.NewToVirusTotal => "No antivirus program has seen this file yet. The other scans found nothing.",
                ModRating.Dangerous => m.ThreatDoes + " Don't use it.",
                _ when m.Reasons.Count > 0 => string.Join(". ", m.Reasons.Take(3)) + ".",
                _ => file
            };
            return Ui.Row(16, Ui.Dot(color), Ui.Grow(Ui.Two(m.Name, below)), Ui.Text(m.Rating == ModRating.Scanning ? "" : word, color), m.Engines > 0 ? Ui.Button("View VirusTotal results", () => Shell.Browse(Shell.VirusTotal(m.Sha256)), height: 44) : null);
        });
        return Ui.Panel(Ui.Col(6, head, Ui.Rows(0, 12, rows)));
    }

    private PixelBox Folders()
    {
        var now = Shell.Settings;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string Short(string path) => path.StartsWith(home + "\\AppData\\", StringComparison.OrdinalIgnoreCase) ? path[(home.Length + 1)..] : path;
        UIElement Row(string folder, string below, bool downloads) => Ui.Row(16, Ui.Grow(Ui.Two(Short(folder), below)),
            Ui.Button("Remove", () => Shell.Set(s => downloads ? s with { DownloadFolders = [.. s.DownloadFolders.Where(f => f != folder)] } : s with { ModsFolders = [.. s.ModsFolders.Where(f => f != folder)] }), height: 44),
            Ui.Button("Scan", () => Shell.Ask(Commands.ScanFolder, new GameChoice(folder)), height: 44));
        var rows = now.ModsFolders.Select((f, i) => Row(f, When.Many(_mods.Count(m => m.Folder == f), "mod") + (i > 0 ? ", added by you" : ""), false)).Concat(now.DownloadFolders.Select(f => Row(f, "New mods and modpacks only", true)));
        var head = Ui.Row(12, Ui.Grow(Ui.H2("Scanned folders")), Ui.Button("Add a folder", () =>
        {
            if (Folder() is { } folder && !now.ModsFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                Shell.Set(s => s with { ModsFolders = [.. s.ModsFolders, folder] });
            }
        }, height: 44));
        return Ui.Panel(Ui.Col(6, head, now.ModsFolders.Count + now.DownloadFolders.Count == 0 ? Padded(Ui.Text("No folder is scanned. Add your mods folder.", Look.OrangeText, line: 25)) : Ui.Rows(0, 12, rows)));
    }

    private PixelBox OtherPacksFound() => Ui.Panel(Ui.Col(6, Ui.H2("Modpacks from other apps"), Ui.Rows(0, 12, _packs.Select(p => (UIElement?)Ui.Row(16, Ui.Grow(Ui.Two(p.Name, p.App)),
        Ui.Button("Don't scan it", () => Shell.Set(s => s with { IgnoredPacks = [.. s.IgnoredPacks, p.Mods] }), height: 44), Ui.Button("Scan it", () => Shell.Set(s => s with { ModsFolders = [.. s.ModsFolders, p.Mods] }), gold: true, height: 44))))));

    private PixelBox FindPacks() => Ui.Panel(Ui.Row(16, Ui.Grow(Ui.Two("Find modpacks from other apps", "Apps like CurseForge keep mods in separate folders. This finds them for you.")),
        Ui.Choice("Find modpacks from other apps", ["Off", "Ask me about each", "Scan all"], (int)Shell.Settings.FindPacks, i => Shell.Set(s => s with { FindPacks = (OtherPacks)i }))), 22, 16, 16);

    private PixelBox Recheck()
    {
        string below = Shell.Settings.Recheck == Core.Settings.Recheck.Off ? "Newly discovered threats in mods you already have won't be found." : "Finds newly discovered threats." + (Shell.Status.NextScan is { } next ? " Next: " + When.Next(next) : "");
        return Ui.Panel(Ui.Row(16, Ui.Grow(Ui.Two("Re-check all mods", below)), Ui.Choice("Re-check all mods", ["Off", "Every day", "Every week", "Every month"], (int)Shell.Settings.Recheck, i => Shell.Set(s => s with { Recheck = (Core.Settings.Recheck)i }))), 22, 16, 16);
    }
}
