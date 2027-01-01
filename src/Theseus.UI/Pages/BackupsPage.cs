using System.Windows;
using System.Windows.Controls;
using Theseus.Core.Backups;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class BackupsPage(Shell shell) : Page(shell)
{
    private CopyAnswer[] _copies = [];

    protected override async Task<object?> Ask()
    {
        _copies = await Brain.Ask<CopyAnswer[]>(Commands.Backups) ?? [];
        return new { _copies, Day = When.Now().Date };
    }

    protected override UIElement Build()
    {
        var now = Shell.Settings;
        var automatic = Ui.Panel(Padded(Ui.Row(16, Ui.Grow(Ui.Two("Back up automatically", now.BackUpAutomatically ? "Saves a copy each time Minecraft closes normally" : "After a crash, there may be no recent copy to go back to.")), new Switch("Back up automatically", now.BackUpAutomatically, on => Shell.Set(s => s with { BackUpAutomatically = on })))), bottom: 18);
        return Ui.Col(24, Ui.Head("Backups", "Saved copies of your game settings, in case they corrupt or reset.", Ui.Button("Back up now", BackUpNow, gold: true)), automatic,
            Ui.Halves(24, false, Ui.Col(24, Copies(), WhatGetsSaved()), Ui.Col(24, AfterACrash(now.IfSettingsChanged), StillCrashing())));
    }

    private static Border Padded(UIElement what) => new() { Padding = Ui.Pad(0, 12), Child = what };

    private async void BackUpNow()
    {
        if (await Shell.Do<int?>(Commands.BackUpNow) is 0)
        {
            Shell.Say("There's nothing to back up yet", "Start Minecraft once, so it makes its settings files.");
        }
    }

    private PixelBox Copies()
    {
        var games = _copies.Select(c => c.Copy.Game).Distinct().ToList();
        var rows = _copies.Select((c, i) =>
        {
            bool newest = _copies.First(o => o.Copy.Game == c.Copy.Game) == c;
            string different = c.Different switch { null => "This copy is damaged", 0 => "The same as now", { } n => When.Many(n, "setting") + " different" };
            string where = games.Count > 1 ? System.IO.Path.GetFileName(c.Copy.Game) + ". " : "";
            string before = c.Copy.BeforeRestore ? "Saved before a restore. " : "";
            var words = newest && !c.Copy.BeforeRestore ? Ui.Mixed(Look.Title, 25, When.DayAndTime(c.Copy.When), Ui.Break(), Ui.In(Look.Quiet, where), Ui.In(Look.GreenText, "Newest"), Ui.In(Look.Quiet, c.Different is > 0 ? ", " + different : "")) : Ui.Two(When.DayAndTime(c.Copy.When), where + before + different);
            return (UIElement?)Ui.Row(16, Ui.Grow(words), c.Different is null ? null : Ui.Button("Restore", () => Shell.Show(new SureWindow("Restore these settings?",
                $"Your settings go back to how they were {When.On(c.Copy.When)} at {When.Time(c.Copy.When)}. Your mods and worlds stay the same. Theseus saves the settings you have now first, in case you want them later.", "Restore", "Keep the ones I have", () => Shell.Ask(Commands.RestoreSettings, new CopyChoice(c.Copy.Id)), gold: true))));
        });
        var note = Ui.Text("Keeps the last 5. Close Minecraft before you restore.", Look.Quiet, line: 25);
        note.Margin = new Thickness(0, 6, 0, 10);
        return Ui.Panel(Ui.Col(6, Ui.H2("Saved copies"), _copies.Length == 0 ? Padded(Ui.Text("There are none yet. Theseus saves one the next time Minecraft closes.", Look.Quiet, line: 25)) : Ui.Rows(0, 12, rows), note));
    }

    private static PixelBox WhatGetsSaved()
    {
        UIElement Row(string what, string means) => Ui.Row(16, Ui.Grow(Ui.Two(what, means)), Ui.Text("Saved", Look.GreenText));
        return Ui.Panel(Ui.Col(6, Ui.H2("What gets saved"), Ui.Rows(0, 12, [Row("Game options", "Controls, video and sound"), Row("Mod settings", "The config folder"), Row("Shader settings", "Your shader choices"), Row("Server list", "Your saved servers")])));
    }

    private PixelBox AfterACrash(IfSettingsChanged now) => Ui.Panel(Ui.Col(6, Ui.H2("After a crash"), Padded(Ui.Row(16,
        Ui.Grow(Ui.Two("If your settings changed", now switch { IfSettingsChanged.Off => "Nothing happens, and you aren't told.", IfSettingsChanged.Automatic => "Your last saved settings come back by themselves.", _ => "You see what changed first." })),
        Ui.Choice("If your settings changed", ["Off", "Ask me first", "Automatic"], (int)now, i => Shell.Set(s => s with { IfSettingsChanged = (IfSettingsChanged)i }))))));

    private PixelBox StillCrashing() => Ui.Panel(Ui.Col(12, Ui.H2("Still crashing?"), Ui.Text("Puts your crash report, logs and changed settings in one file. Give it to an AI chatbot to find out why Minecraft keeps crashing. Your name, logins and server addresses are left out.", Look.Quiet, line: 25), Ui.Button("Make crash pack", MakePack)), bottom: 20);

    private async void MakePack()
    {
        if (await Shell.Do<string>(Commands.CrashPack, null, 60000) is { } pack)
        {
            Shell.SaveAs($"Minecraft crash pack {When.Now():yyyy-MM-dd HH.mm}.txt", pack);
        }
    }
}
