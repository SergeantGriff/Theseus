using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Theseus.Core.Guarding;
using Theseus.Core.Talk;
using Theseus.Core.Updating;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class ModsPage : Page
{
    private static readonly string[] Filters = ["Show all", "Needs attention", "Has an update", "Suspicious", "Trusted by you"];

    private readonly HashSet<string> _ticked = [];
    private readonly (PixelBox Box, TextBox Text) _search;
    private ModView[] _mods = [];
    private QuarantineView[] _quarantine = [];
    private ModUpdate[] _updates = [];
    private bool _inQuarantine;
    private string _chosen = "", _locked = "", _folder = "";
    private int _filter;

    public ModsPage(Shell shell) : base(shell)
    {
        _search = Ui.Input("Search your mods", "Search your mods", "", Look.Panel);
        _search.Text.TextChanged += (_, _) => Again();
    }

    public override void Choose(string what)
    {
        if (what == "quarantine")
        {
            _inQuarantine = true;
        }
        else if (what == "updates")
        {
            (_inQuarantine, _filter) = (false, 2);
        }
        else if (what.Length > 0)
        {
            (_inQuarantine, _chosen, _filter, _folder) = (false, what, 0, "");
            _search.Text.Text = "";
        }
    }

    protected override async Task<object?> Ask()
    {
        _mods = await Brain.Ask<ModView[]>(Commands.Mods) ?? [];
        _quarantine = await Brain.Ask<QuarantineView[]>(Commands.Quarantine) ?? [];
        _updates = [.. _mods.Select(m => m.Update).OfType<ModUpdate>()];
        if (_chosen.Length > 0 && !_mods.Any(m => m.Sha256 == _chosen) && _quarantine.FirstOrDefault(q => q.Mod.Sha256 == _chosen) is { } gone)
        {
            (_inQuarantine, _locked, _chosen) = (true, gone.Id, "");
        }

        return new { _mods, _quarantine, Day = When.Now().Date };
    }

    protected override UIElement Build()
    {
        var tabs = Ui.Row(8, Tab("Installed", _mods.Length, !_inQuarantine, () => _inQuarantine = false), Tab("Quarantine", _quarantine.Length, _inQuarantine, () => _inQuarantine = true));
        return _inQuarantine
            ? Ui.Col(22, Ui.Head("Mods", "Mods in Quarantine are secured and can't run."), tabs, Quarantine())
            : Ui.Col(24, [Ui.Head("Mods", "Your mods and their scan results.", Ui.Button("Check for updates", () => Shell.Ask(Commands.CheckUpdates))), tabs, .. Installed()]);
    }

    private PixelButton Tab(string name, int count, bool here, Action go)
    {
        var color = here ? Look.OnAccent : Look.Text;
        var words = Ui.Row(12, Ui.Text(name, color), new TextBlock(Ui.Count(count, color)) { FontSize = Look.Size(18) });
        var tab = new PixelButton { Content = words, Fill = here ? Look.Accent : Look.Panel, Padding = Ui.Pad(22, 10) };
        System.Windows.Automation.AutomationProperties.SetName(tab, $"{name}, {count}{(here ? ", shown" : "")}");
        tab.Click += (_, _) =>
        {
            go();
            Again();
        };
        return tab;
    }

    // ---- installed

    private IEnumerable<UIElement?> Installed()
    {
        string search = _search.Text.Text.Trim();
        var folders = _mods.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().ToList();
        _folder = folders.Contains(_folder) ? _folder : "";
        var shown = _mods.Where(m => (_folder.Length == 0 || m.Folder == _folder) && (search.Length == 0 || m.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) || m.File.Contains(search, StringComparison.OrdinalIgnoreCase)) && _filter switch
        {
            1 => (m.Held && !m.KeptOut) || m.Rating == ModRating.Dangerous,
            2 => m.Update is not null,
            3 => m.Rating is ModRating.Suspicious or ModRating.CannotScan,
            4 => m.Rating == ModRating.Trusted,
            _ => true
        }).ToList();
        var chosen = shown.Find(m => m.Sha256 == _chosen) ?? shown.FirstOrDefault();
        Keep(_search.Box).Background = Look.Panel;
        yield return Ui.Row(12, Ui.Grow(_search.Box),
            Ui.Choice("Which mods folder", ["Minecraft mods", .. folders.Count > 1 ? folders.Select(NameOf) : []], folders.IndexOf(_folder) + 1, i =>
            {
                _folder = i == 0 ? "" : folders[i - 1];
                Again();
            }),
            Ui.Choice("Which mods", Filters, _filter, i =>
            {
                _filter = i;
                Again();
            }));
        int updates = _updates.Count(u => u.Step != UpdateStep.Stopped);
        if (updates > 0 && _filter != 2)
        {
            yield return Ui.Box(Look.AccentPanel, 4, Ui.Pad(20, 14), Ui.Row(16, Ui.Grow(Ui.Mixed(Look.AccentText, 25, Ui.Count(updates), updates == 1 ? " mod has an update" : " mods have updates")), Ui.Button("Show them", () =>
            {
                _filter = 2;
                Again();
            })));
        }
        else if (updates > 1)
        {
            yield return Ui.Box(Look.AccentPanel, 4, Ui.Pad(20, 14), Ui.Row(16, Ui.Grow(Ui.Mixed(Look.AccentText, 25, Ui.Count(updates), " mods have updates")), Ui.Button("Update all", () =>
                Shell.Ask(Commands.UpdateMods, new UpdateChoice([.. _updates.Where(u => u.Page.Length == 0 && u.Step != UpdateStep.Stopped).Select(u => u.Path)])), gold: true)));
        }

        if (shown.Count == 0)
        {
            yield return Ui.Panel(Ui.Text(_mods.Length == 0 ? "There are no mods in your mods folder yet." : "No mod matches that.", Look.Quiet, line: 25), 20, 16, 16);
        }
        else
        {
            var list = new StackPanel();
            foreach (var mod in shown)
            {
                list.Children.Add(Row(mod, mod == chosen, mod == shown[^1]));
            }

            yield return Ui.Columns(24, false, (new GridLength(1, GridUnitType.Star), Ui.Box(Look.Panel, 8, Ui.Pad(0, 8), list)), (new GridLength(420), chosen is null ? new Border() : Details(chosen)));
        }

        yield return AutoUpdates();
    }

    private static string NameOf(string folder) => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(folder) ?? folder) is { Length: > 0 } name ? name : folder;

    private FrameworkElement Row(ModView mod, bool here, bool last)
    {
        var (word, color) = Words.Rating(mod);
        PixelButton? update = null;
        if (mod.Update is { } u && u.Step != UpdateStep.Stopped)
        {
            update = Ui.Button(u.Wanted ? "Updating" : "Update", () =>
            {
                if (u.Page.Length > 0)
                {
                    Shell.Browse(u.Page);
                }
                else if (!u.Wanted)
                {
                    Shell.Ask(Commands.UpdateMods, new UpdateChoice([u.Path]));
                }
            }, gold: true, height: 36, x: 10);
            update.Click += (_, e) => e.Handled = true; // it's inside the row, which would open the details as well
            AutomationProperties.SetName(update, (u.Wanted ? "Updating " : "Update ") + mod.Name);
        }

        var inside = Ui.Row(16, Ui.Dot(color), Ui.Grow(Ui.Two(mod.Name, Words.Below(mod))), update, Ui.Text(word, color));
        return new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, last ? 0 : 2), Background = here ? Look.Chosen : Brushes.Transparent, Child = Ui.RowButton($"{mod.Name}, {word}", inside, Ui.Pad(20, 12), false, () =>
        {
            _chosen = mod.Sha256;
            Again();
        }) };
    }

    private PixelBox Details(ModView m)
    {
        var (sentence, color) = Words.Sentence(m);
        var u = m.Update;
        var facts = Ui.Rows(0, 10,
        [
            m.Version.Length > 0 ? Ui.Fact("Version", Ui.Text(m.Version, line: 25)) : null,
            u is not null ? Ui.Fact("Newest", Ui.Text(u.To + (u.Version is { } v ? ", out " + When.Ago(v.Published) : ""), Look.AccentText, line: 25)) : null,
            u is { Problem.Length: > 0 } ? Ui.Fact("The update", Ui.Text("Stopped: " + u.Problem, Look.OrangeText, line: 25)) : null,
            Ui.Fact("Scanner", Words.Method(m.Scanner)),
            Ui.Fact("VirusTotal", Words.Engines(m)),
            Ui.Fact("Modrinth", Words.Method(m.Modrinth)),
            Ui.Fact("Came from", Ui.Text(m.CameFrom, line: 25)),
            m.LastScan is { } scan ? Ui.Fact("Last scan", Ui.Text(When.Day(scan), line: 25)) : null
        ]);
        return Ui.Panel(Ui.Col(14, Ui.H2(m.Name), Ui.Text(sentence, color, line: 25), facts, Ui.Col(10, [.. Buttons(m)])), 22, 18, 20);
    }

    private IEnumerable<UIElement> Buttons(ModView m)
    {
        var choice = new ModChoice(m.Sha256);
        bool waits = (m.Held && !m.KeptOut && m.Rating != ModRating.Scanning) || m.Rating == ModRating.Dangerous;
        if (waits)
        {
            if (m.Rating == ModRating.Dangerous)
            {
                yield return Ui.Button("Move to Quarantine", () => Shell.Ask(Commands.QuarantineMod, choice), gold: true);
            }

            if (!m.KeptOut)
            {
                yield return Ui.Button("Keep it out", () => Shell.Ask(Commands.KeepOut, choice), gold: m.Rating != ModRating.Dangerous);
            }

            yield return Ui.Button("Use it anyway", () => Shell.Ask(Commands.UseAnyway, choice));
            yield return Ui.Button("Scan on RatScanner", () => Shell.Browse(Shell.RatScanner));
            if (m.EnginesFlagged > 0)
            {
                yield return Ui.Button("View VirusTotal results", () => Shell.Browse(Shell.VirusTotal(m.Sha256)));
            }

            yield break;
        }

        if (m.Update is { } u)
        {
            yield return u.Page.Length > 0 ? Ui.Button("Update on CurseForge", () => Shell.Browse(u.Page), gold: true)
                : u.Wanted ? Ui.Text(u.Step == UpdateStep.Ready ? "The new version passed its scans. It goes in when Minecraft is closed." : "Theseus is getting and scanning the new version.", Look.AccentText, line: 25)
                : Ui.Button(u.Step == UpdateStep.Stopped ? "Try the update again" : $"Update to {u.To}", () => Shell.Ask(Commands.UpdateMods, new UpdateChoice([u.Path])), gold: true);
        }

        var again = Ui.Button("Scan again", () => Shell.Ask(Commands.ScanMod, choice));
        yield return m.Held ? Ui.Button("Use it anyway", () => Shell.Ask(Commands.UseAnyway, choice)) : m.Rating == ModRating.Trusted ? again : SmallWindow.Buttons(again, Ui.Button("Trust", () => Shell.Ask(Commands.UseAnyway, choice)));
        if (m.EnginesFlagged > 0)
        {
            yield return Ui.Button("View VirusTotal results", () => Shell.Browse(Shell.VirusTotal(m.Sha256)));
        }

        if (m.OldId.Length > 0)
        {
            yield return Ui.Button("Go back to the last version", () => Shell.Ask(Commands.GoBack, new OldChoice(m.OldId)));
            yield return Ui.Text($"Restores version {m.OldVersion} and its settings.", Look.Quiet, line: 25);
        }

        if (m.Held)
        {
            yield return Ui.Button("Delete", () => Shell.Show(new SureWindow($"Delete {m.Name}?", "It's deleted from your PC. You can't undo this.", "Delete", "Keep it", () => Shell.Ask(Commands.DeleteMod, choice))));
        }
    }

    private PixelBox AutoUpdates()
    {
        var now = Shell.Settings;
        int[] days = [0, 1, 3, 7, 14];
        string how = now.AutoUpdate switch { AutoUpdate.Off => "Only shows which mods have updates", AutoUpdate.Automatic => "Installs an update by itself when every scan is clean and Minecraft is closed", _ => "Shows you each update, then installs it while Minecraft is closed" };
        return Ui.Panel(Ui.Col(6, Ui.H2("Auto update"), Ui.Rows(0, 12,
        [
            Ui.Row(16, Ui.Grow(Ui.Two("Update mods", how)), Ui.Choice("Update mods", ["Off", "Ask me first", "Automatic"], (int)now.AutoUpdate, i => Shell.Set(s => s with { AutoUpdate = (AutoUpdate)i }))),
            Ui.Row(16, Ui.Grow(Ui.Two("Wait before updating", "Gives people time to report a bad update before you get it")), Ui.Choice("Wait before updating", ["No wait", "1 day", "3 days", "7 days", "14 days"], Array.IndexOf(days, now.WaitBeforeUpdating), i => Shell.Set(s => s with { WaitBeforeUpdating = days[i] }))),
            Ui.Row(16, Ui.Grow(Ui.Two("Keep old mod versions", now.KeepOldVersions ? "Keeps one of each mod, with its settings" : "You can't go back to the last version after an update.")), new Switch("Keep old mod versions", now.KeepOldVersions, on => Shell.Set(s => s with { KeepOldVersions = on })))
        ])), 20, 18, 10);
    }

    // ---- Quarantine

    private FrameworkElement Quarantine()
    {
        _ticked.IntersectWith(_quarantine.Select(q => q.Id));
        var chosen = _quarantine.FirstOrDefault(q => q.Id == _locked) ?? _quarantine.FirstOrDefault();
        var when = Ui.Panel(Ui.Row(16, Ui.Grow(Ui.Two("When a dangerous mod is found", Shell.Settings.WhenDangerous switch { WhenDangerous.Automatic => "Secures it here, then tells you", WhenDangerous.AskMeFirst => "Keeps it from loading, then asks you", _ => "Leaves it where it is and warns you" })),
            Ui.Choice("When a dangerous mod is found", ["Automatic", "Ask me first", "Just tell me"], (int)Shell.Settings.WhenDangerous, i => Shell.Set(s => s with { WhenDangerous = (WhenDangerous)i }))), 20, 16, 16);
        if (chosen is null)
        {
            return Ui.Col(16, Ui.Panel(Ui.Text("Nothing is in Quarantine.", Look.Quiet, line: 25), 20, 16, 16), when);
        }

        var list = new StackPanel();
        foreach (var q in _quarantine)
        {
            var tick = new Tick("Select " + q.Name, _ticked.Count > 0 ? _ticked.Contains(q.Id) : q == chosen, false, Look.Accent, Look.Panel, on =>
            {
                if (on && _ticked.Count == 0)
                {
                    _ticked.Add(chosen.Id);
                }

                _ = on ? _ticked.Add(q.Id) : _ticked.Remove(q.Id);
                Again();
            });
            var inside = Ui.Row(16, Ui.Grow(Ui.Two(q.Name, q.NoLongerFlagged ? "Nothing flags it any more" : q.Mod.Threat, q.NoLongerFlagged ? Look.GreenText : Look.RedText)), Ui.Text(When.Day(q.When) == "Today" ? When.DayAndTime(q.When) : When.Day(q.When), Look.Quiet));
            var row = Ui.RowButton(q.Name, inside, new Thickness(0, 14, 20, 14), false, () =>
            {
                _locked = q.Id;
                Again();
            });
            row.FillOver = Brushes.Transparent;
            list.Children.Add(new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, q == _quarantine[^1] ? 0 : 2), Background = q == chosen ? Look.Chosen : Brushes.Transparent, Padding = new Thickness(20, 0, 0, 0), Child = Ui.Row(16, tick, Ui.Grow(row)) });
        }

        var picked = _ticked.Count > 0 ? _quarantine.Where(q => _ticked.Contains(q.Id)).ToList() : [chosen];
        var below = Ui.Row(12, Ui.Grow(Ui.Text($"{picked.Count} selected", Look.Quiet)),
            Ui.Button("Restore", () => picked.ForEach(q => Shell.Show(new RestoreWindow(Shell, q))), height: 44, x: 14),
            Ui.Button("Delete", () => Shell.Show(new SureWindow(picked.Count == 1 ? $"Delete {picked[0].Name}?" : $"Delete {picked.Count} mods?", picked.Count == 1 ? "This removes it from your PC for good. You can't undo this." : "This removes them from your PC for good. You can't undo this.", "Delete", "Keep in Quarantine", () => picked.ForEach(q => Shell.Ask(Commands.DeleteForGood, new QuarantineChoice(q.Id))))), height: 44, x: 14));
        return Ui.Columns(24, false, (new GridLength(1, GridUnitType.Star), Ui.Col(16, Ui.Box(Look.Panel, 8, Ui.Pad(0, 8), list), below, when)), (new GridLength(420), About(chosen)));
    }

    private PixelBox About(QuarantineView q)
    {
        var facts = Ui.Rows(0, 10, [Ui.Fact("Threat", Ui.Text(q.Mod.Threat, line: 25)), Ui.Fact("VirusTotal", Words.Engines(q.Mod)), Ui.Fact("Scanner", Ui.Text(q.Mod.Scanner.Text, line: 25)), Ui.Fact("Modrinth", Ui.Text(q.Mod.Modrinth.Text, line: 25)), Ui.Fact("Came from", Ui.Text(q.Mod.CameFrom, line: 25))]);
        string needs = q.NeededBy.Count == 0 ? "" : $"{string.Join(" and ", q.NeededBy.Take(2))}{(q.NeededBy.Count > 2 ? $" and {q.NeededBy.Count - 2} more" : "")} {(q.NeededBy.Count == 1 ? "needs" : "need")} this mod to work. Get a safe copy from Modrinth, or Minecraft may not start.";
        return Ui.Panel(Ui.Col(14, Ui.H2(q.Name), q.Ran ? Ui.Text("This mod already ran.", Look.RedText, line: 25) : Ui.Text("This mod never ran.", Look.GreenText, line: 25), facts, needs.Length > 0 ? Ui.Text(needs, Look.Quiet, line: 25) : null,
            needs.Length > 0 ? Ui.Button("Find it on Modrinth", () => Shell.Browse(Shell.OnModrinth(q.Name)), height: 44) : null, q.Mod.Engines > 0 ? Ui.Button("View VirusTotal results", () => Shell.Browse(Shell.VirusTotal(q.Mod.Sha256)), height: 44) : null), 20, 18, 18);
    }
}
