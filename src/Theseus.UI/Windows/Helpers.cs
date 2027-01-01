using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;

namespace Theseus.UI.Windows;

internal sealed class ReportWindow : SmallWindow
{
    public ReportWindow(Shell shell) : this(shell, Ui.Input("What happened?", "What happened? What were you doing at the time?", "", Look.Field, 110, many: true)) { }

    private ReportWindow(Shell shell, (PixelBox Box, TextBox Text) words) : base("Report a problem", Look.Accent, close => Inside(shell, words, close)) { }

    private static IEnumerable<UIElement?> Inside(Shell shell, (PixelBox Box, TextBox Text) words, Action close)
    {
        async Task<string?> Make() => await shell.Do<string>(Commands.Report, null, 60000) is { } report ? $"===== What happened =====\n{(words.Text.Text.Trim().Length > 0 ? words.Text.Text.Trim() : "Nothing was written here.")}\n\n{report}" : null;
        static Flex Row(string name, string what, Brush color)
        {
            var left = Ui.Text(name, Look.Quiet, line: 25);
            left.Width = 150;
            return Ui.Row(16, Ui.Top(left), Ui.Grow(Ui.Text(what, color, line: 25)));
        }

        yield return Ui.Text("Tell the people who work on Theseus what went wrong.", Look.Text, line: 27);
        yield return words.Box;
        yield return Inner(Ui.Rows(0, 11, [Row("Included", "Theseus version, Windows version, Theseus error log, names of your mods", Look.Text), Row("Left out", "Your name, logins, keys, server addresses and VirusTotal results", Look.GreenText)]));
        yield return Ui.Text("This saves a report file and opens the Theseus page on GitHub, where you can post it. Anyone can read what you post there.", Look.Text, line: 27);
        yield return Buttons(Ui.Button("Read the report", async () =>
        {
            if (await Make() is { } report)
            {
                shell.Show(new TextWindow("The report", report));
            }
        }), Ui.Button("Cancel", close));
        yield return Ui.Button("Save and open GitHub", async () =>
        {
            if (await Make() is { } report && shell.SaveAs($"Theseus report {When.Now():yyyy-MM-dd HH.mm}.txt", report) is not null)
            {
                close();
                shell.Browse(Shell.GitHub + "/issues/new");
            }
        }, gold: true);
    }
}

/// <summary>A long text to read, such as a license or a report.</summary>
internal sealed class TextWindow(string title, string text) : SmallWindow(title, null, close => Inside(text, close))
{
    private static IEnumerable<UIElement?> Inside(string text, Action close)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 420, FontSize = Look.Size(14), FontFamily = new FontFamily("Consolas, Segoe UI"),
            Background = Brushes.Transparent, Foreground = Look.Text, BorderThickness = default
        };
        yield return Inner(box, 16, 12);
        yield return Ui.Button("Close", close, gold: true);
    }
}

/// <summary>"How to read this page", for History.</summary>
internal sealed class LegendWindow() : SmallWindow("How to read this page", null, close =>
[
    Ui.Text("History is a record of what Theseus did. Nothing on this page changes anything. To do something about a mod, open it in Mods.", Look.Text, line: 27),
    Inner(Ui.Rows(0, 12, new[]
    {
        (Look.GreenText, "Green", "Scanned and fine, or updated."), (Look.AccentText, "Your button color", "Something you chose, like trusting a mod."), (Look.OrangeText, "Orange", "Suspicious, held or kept out."), (Look.RedText, "Red", "Dangerous. Theseus secured it, or it needs your choice.")
    }.Select(r => (UIElement?)Ui.Row(16, Ui.Dot(r.Item1), Ui.Grow(Ui.Two(r.Item2, r.Item3)))))),
    Ui.Button("Close", close, gold: true)
]);

internal sealed class KeyWindow(Shell shell, string site, bool has) : SmallWindow($"{site} key", Look.Accent, close => Inside(shell, site, has, close))
{
    private static IEnumerable<UIElement?> Inside(Shell shell, string site, bool has, Action close)
    {
        bool virusTotal = site == "VirusTotal";
        var (box, text) = Ui.Input($"Your {site} key", "Paste your key here", "", Look.Field);
        yield return Ui.Text(virusTotal ? "Theseus needs your own free key to ask VirusTotal about your mods. It only sends a mod's fingerprint, never the mod." : "With this key, Theseus also recognizes files from CurseForge and sees when those mods have updates. It's optional.", Look.Text, line: 27);
        yield return box;
        yield return Ui.Text("The key is saved locked on this PC. It's never shown again, and it's never in a report.", Look.Quiet, line: 25);
        yield return Buttons(Ui.Button("Get a free key", () => shell.Browse(virusTotal ? "https://www.virustotal.com/gui/my-apikey" : "https://console.curseforge.com/")), !virusTotal && has ? Ui.Button("Remove it", () =>
        {
            close();
            shell.Ask(Commands.SetKey, new KeyChoice(site, ""));
        }) : Ui.Button("Cancel", close));
        yield return Ui.Button("Save", async () =>
        {
            string key = text.Text.Trim();
            if (key.Length > 0 && await shell.Do<bool>(Commands.SetKey, new KeyChoice(site, key)))
            {
                close();
            }
        }, gold: true);
    }
}

internal sealed class ColorWindow(Shell shell) : SmallWindow("Color", null, close => Inside(shell, close))
{
    private static readonly string[] Colors = [AppSettings.Gold, "#F2C14E", "#E8833A", "#E26D8F", "#B084EB", "#7A8CF5", "#4FA8F0", "#3DBFB8", "#64C46B", "#A7C957", "#C9CDD6", "#B98B5E"];

    private static IEnumerable<UIElement?> Inside(Shell shell, Action close)
    {
        var all = new WrapPanel();
        void Use(string color)
        {
            close();
            shell.Set(s => s with { Color = color });
        }

        foreach (string color in Colors)
        {
            bool here = color.Equals(shell.Settings.Color, StringComparison.OrdinalIgnoreCase);
            var button = new PixelButton { Fill = Look.Solid(Look.Parse(color)), Width = 82, Height = 52, Margin = new Thickness(0, 0, 14, 14), Content = here ? Ui.Text("Now", Look.Solid(Look.Parse("#1C1508"))) : null };
            System.Windows.Automation.AutomationProperties.SetName(button, here ? $"{color}, the one you use" : color);
            button.Click += (_, _) => Use(color);
            all.Children.Add(button);
        }

        var (box, text) = Ui.Input("Another color", "Another color, like #4FA8F0", "", Look.Field);
        yield return Ui.Text("For buttons and switches. Red, orange and green keep their meaning.", Look.Text, line: 27);
        yield return all;
        yield return Ui.Row(10, Ui.Grow(box), Ui.Button("Use it", () =>
        {
            string typed = text.Text.Trim();
            typed = typed.StartsWith('#') ? typed : "#" + typed;
            if (typed.Length == 7 && typed[1..].All(char.IsAsciiHexDigit))
            {
                Use(typed.ToUpperInvariant());
            }
            else
            {
                shell.Say("That isn't a color", "Type a # and six letters or numbers, like #4FA8F0.");
            }
        }));
        yield return Buttons(Ui.Button("Cancel", close), Ui.Button("Back to gold", () => Use(AppSettings.Gold), gold: true));
    }
}
