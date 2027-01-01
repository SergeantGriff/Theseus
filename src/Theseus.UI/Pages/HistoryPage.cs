using System.Windows;
using System.Windows.Controls;
using Theseus.Core.Guarding;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class HistoryPage : Page
{
    private static readonly string[] Filters = ["Show all", "Dangerous and suspicious", "Scans", "Your choices"];

    private readonly (PixelBox Box, TextBox Text) _search;
    private HistoryLine[] _lines = [];
    private HistoryLine? _chosen;
    private ModView? _about;
    private int _filter, _days = 7;

    public HistoryPage(Shell shell) : base(shell)
    {
        _search = Ui.Input("Search history", "Search history", "", Look.Panel);
        _search.Text.TextChanged += (_, _) => Again();
    }

    protected override async Task<object?> Ask()
    {
        _lines = await Brain.Ask<HistoryLine[]>(Commands.History) ?? [];
        _chosen = _lines.FirstOrDefault(l => l == _chosen) ?? Attention().FirstOrDefault().Line ?? _lines.FirstOrDefault(l => l.Mod.Length > 0);
        _about = _chosen is { Mod.Length: > 0 } ? await Brain.Ask<ModView>(Commands.Mod, new ModChoice(_chosen.Mod)) : null;
        return new { _lines, _about, _chosen, Day = When.Now().Date };
    }

    private IEnumerable<(ModView Mod, HistoryLine Line)> Attention() => Shell.Status.Attention.Select(m => (m, Array.Find(_lines, l => l.Mod == m.Sha256) ?? new HistoryLine(m.Added ?? DateTime.UtcNow, m.Sha256, m.Name, HistoryColor.Orange, "Held until you choose.")));

    protected override UIElement Build()
    {
        string search = _search.Text.Text.Trim();
        var shown = _lines.Where(l => (search.Length == 0 || l.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) || l.Text.Contains(search, StringComparison.CurrentCultureIgnoreCase)) && _filter switch
        {
            1 => l.Color is HistoryColor.Red or HistoryColor.Orange && !l.Text.StartsWith("You ", StringComparison.Ordinal),
            2 => l.Mod.Length == 0 || l.Text.StartsWith("Scanned", StringComparison.Ordinal),
            3 => l.Text.StartsWith("You ", StringComparison.Ordinal),
            _ => true
        }).ToList();
        var groups = new List<UIElement>();
        var attention = Attention().Select(a => a.Line).Where(shown.Contains).ToList();
        if (attention.Count > 0)
        {
            groups.Add(Group("Needs attention", attention));
        }

        var days = shown.Except(attention).GroupBy(l => When.Day(l.When)).ToList();
        groups.AddRange(days.Take(_days).Select(d => Group(d.Key, [.. d])));
        if (days.Count > _days)
        {
            groups.Add(Ui.At(Ui.Button("Show older days", () =>
            {
                _days += 30;
                Again();
            }), HorizontalAlignment.Left));
        }

        int waiting = Shell.Status.Attention.Count, week = _lines.Count(l => l.Color == HistoryColor.Red && l.Mod.Length > 0 && l.Text.Contains("Quarantine", StringComparison.Ordinal) && (DateTime.UtcNow - l.When).TotalDays < 7);
        PixelBox? sum = waiting + week == 0 ? null : Ui.Box(Look.AccentPanel, 4, Ui.Pad(20, 14), Ui.Mixed(Look.AccentText, 25,
            [.. waiting > 0 ? new object[] { Ui.Count(waiting), waiting == 1 ? " mod needs your choice. " : " mods need your choice. " } : [], .. week > 0 ? new object[] { Ui.Count(week), week == 1 ? " mod quarantined this week." : " mods quarantined this week." } : []]));
        Keep(_search.Box).Background = Look.Panel;
        var body = groups.Count == 0 ? (UIElement)Ui.Panel(Ui.Text(_lines.Length == 0 ? "Nothing has happened yet." : "Nothing matches that.", Look.Quiet, line: 25), 20, 16, 16)
            : Ui.Columns(24, false, (new GridLength(1, GridUnitType.Star), Ui.Col(22, [.. groups])), (new GridLength(420), _chosen is null ? new Border() : Details(_chosen)));
        return Ui.Col(24, Ui.Head("History", "Scans and actions from the last 90 days.", Ui.Button("How to read this page", () => Shell.Show(new LegendWindow()))),
            Ui.Row(12, Ui.Grow(_search.Box), Ui.Choice("What to show", Filters, _filter, i =>
            {
                _filter = i;
                Again();
            })), sum, body);
    }

    private Flex Group(string title, IReadOnlyList<HistoryLine> lines)
    {
        var list = new StackPanel();
        foreach (var line in lines)
        {
            var inside = Ui.Row(16, Ui.Dot(Words.Color(line.Color)), Ui.Grow(Ui.Two(line.Name, line.Text)), Ui.Text(When.Time(line.When), Look.Quiet));
            list.Children.Add(new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, line == lines[^1] ? 0 : 2), Background = line == _chosen ? Look.Chosen : System.Windows.Media.Brushes.Transparent, Child = Ui.RowButton($"{line.Name}. {line.Text}", inside, Ui.Pad(20, 12), false, async () =>
            {
                _chosen = line;
                _about = line.Mod.Length > 0 && Brain.Connected ? await Shell.Do<ModView>(Commands.Mod, new ModChoice(line.Mod)) : null;
                Again();
            }) });
        }

        return Ui.Col(10, Ui.H2(title), Ui.Box(Look.Panel, 8, Ui.Pad(0, 8), list));
    }

    private PixelBox Details(HistoryLine line)
    {
        if (_about is not { } m)
        {
            return Ui.Panel(Ui.Col(14, Ui.H2(line.Name), Ui.Text(line.Text, Words.Color(line.Color), line: 25), Ui.Text(When.DayAndTime(line.When), Look.Quiet, line: 25), line.Mod.Length > 0 ? Ui.Text("This mod isn't on your PC any more.", Look.Quiet, line: 25) : null), 22, 18, 20);
        }

        bool gone = m.Path.Length == 0;
        string happened = line.Text.StartsWith("Suspicious. Held", StringComparison.Ordinal) ? "New in your mods folder. Held before it could run." : line.Text;
        string now = gone ? Shell.Status.InQuarantine > 0 && m.Rating == ModRating.Dangerous ? "In Quarantine. It can't run." : "Not in your mods folder." : m.Held ? "Held. It can't load." : "In your mods folder.";
        string sentence = m.Rating == ModRating.Suspicious ? $"Suspicious. {(m.Methods switch { 1 => "One", 2 => "Two", _ => "All" })} of three Scan Methods flagged it." : Words.Sentence(m).Text;
        var scanner = m.Scanner.Flagged ? Ui.Text("Flagged: " + char.ToLowerInvariant(m.Scanner.Text[0]) + m.Scanner.Text[1..], Look.OrangeText, line: 25) : Ui.Text(m.Scanner.Text, line: 25);
        var facts = Ui.Rows(0, 10, [Ui.Fact("What happened", Ui.Text(happened, line: 25)), Ui.Fact("Scanner", scanner), Ui.Fact("VirusTotal", Words.Engines(m, m.EnginesFlagged > 0 ? " flagged it" : "")), Ui.Fact("Modrinth", Words.Method(m.Modrinth)), Ui.Fact("Came from", Ui.Text(m.CameFrom, line: 25)), Ui.Fact("Right now", Ui.Text(now, line: 25))]);
        return Ui.Panel(Ui.Col(14, Ui.H2(m.Name), Ui.Text(sentence, Words.Sentence(m).Color, line: 25), facts, gone && m.Rating != ModRating.Dangerous ? null : Ui.Button("Open in Mods", () => Shell.Open("Mods", m.Sha256), gold: true)), 22, 18, 20);
    }
}
