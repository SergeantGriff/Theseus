using System.IO;
using System.Windows;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class BuiltFromPage(Shell shell) : Page(shell)
{
    private PartsAnswer _parts = new([], null, "");
    private bool _looking;

    protected override async Task<object?> Ask()
    {
        _parts = await Brain.Ask<PartsAnswer>(Commands.Parts) ?? _parts;
        return new { _parts, Day = When.Now().Date };
    }

    protected override UIElement Build()
    {
        GridLength Wide(double width) => new(width);
        var rows = _parts.Parts.Select(p =>
        {
            var (word, color) = p.Newest.Length == 0 ? ("Not checked", Look.Quiet) : p.HasUpdate ? ("Update ready", Look.OrangeText) : ("Up to date", Look.GreenText);
            return (UIElement?)Ui.Columns(16, false, (new GridLength(1, GridUnitType.Star), Ui.Text(p.Part.Name, Look.Title)), (Wide(290), Ui.Text(p.Part.Use, Look.Quiet)), (Wide(150), Ui.Text(word, color)), (Wide(90), Ui.Link("License", () => License(p.Part.Name, p.Part.License))));
        });
        string when = _looking ? "Checking now." : _parts.Checked is { } day ? $"Last checked {When.On(day)}." : "Not checked yet.";
        return Ui.Col(22, Ui.Link("Back to Settings", () => Shell.Open("Settings", "")),
            Ui.Row(20, Ui.Grow(Ui.H1("Built from and licenses", 36)), Ui.Button("Save update details", Save, x: 14), Ui.Button("Check for updates", Check, x: 14)),
            Ui.Text("Open-source projects Theseus is built from. " + when, Look.Quiet, line: 27),
            _parts.Trouble.Length > 0 ? Ui.Box(Look.OrangePanel, 4, Ui.Pad(20, 14), Ui.Text(_parts.Trouble, Look.OrangeText, line: 25)) : null,
            _parts.NewTheseus.Length > 0 ? Ui.Box(Look.AccentPanel, 4, Ui.Pad(20, 14), _parts.Updating
                ? Ui.Text($"Updating to Theseus {_parts.NewTheseus}. Theseus closes for about a minute and comes back by itself.", Look.AccentText, line: 25)
                : Ui.Row(12, Ui.Grow(Ui.Text($"Theseus {_parts.NewTheseus} is out.", Look.AccentText, line: 25)), Ui.Button("What's new", () => Shell.Browse(Shell.GitHub + "/releases/latest")), Ui.Button("Update Theseus", Update, gold: true))) : null,
            Ui.Panel(Ui.Rows(0, 13, rows), 20, 8, 8),
            Ui.Row(24, Ui.Link("Theseus's own license", () => License("Theseus", "theseus")), Ui.Link("Theseus on GitHub", () => Shell.Browse(Shell.GitHub))));
    }

    private async void Check()
    {
        _looking = true;
        Again();
        await Shell.Do<bool>(Commands.CheckParts, null, 120000);
        _looking = false;
        Again();
    }

    private async void Update()
    {
        await Shell.Do<bool>(Commands.UpdateTheseus);
        Again();
    }

    private async void Save()
    {
        if (await Shell.Do<string>(Commands.PartsDetails) is { } details)
        {
            Shell.SaveAs("Theseus update details.txt", details);
        }
    }

    private void License(string name, string file)
    {
        string path = file == "theseus" ? Path.Combine(AppContext.BaseDirectory, "LICENSE") : Path.Combine(AppContext.BaseDirectory, "licenses", file + ".txt");
        try
        {
            Shell.Show(new TextWindow(name, File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Shell.Say("That license isn't there", "Theseus's own files are damaged. Install it again.");
        }
    }
}
