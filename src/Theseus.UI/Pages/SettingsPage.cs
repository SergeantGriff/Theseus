using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Theseus.Core;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class SettingsPage(Shell shell) : Page(shell)
{
    private static readonly int[] Timers = [15, 30, 45, 60, 0];

    protected override Task<object?> Ask() => Task.FromResult<object?>(null);

    protected override UIElement Build()
    {
        var now = Shell.Settings;
        var s = Shell.Status;
        var color = Ui.Box(Look.Accent, 4, default, null);
        (color.Width, color.Height, color.VerticalAlignment) = (34, 34, VerticalAlignment.Center);
        var look = Part("Appearance",
            Row("Theme", "Light or dark", Ui.Choice("Theme", ["Dark", "Light"], now.LightTheme ? 1 : 0, i => Shell.Set(x => x with { LightTheme = i == 1 }))),
            Row("Color", "Buttons and switches", Ui.Row(12, color, Ui.Button("Change", () => Shell.Show(new ColorWindow(Shell)), x: 14))),
            Row("Text size", "Makes all text bigger or smaller", Ui.Choice("Text size", ["Small", "Normal", "Large"], (int)now.TextSize, i => Shell.Set(x => x with { TextSize = (TextSize)i }))),
            Row("Main text", now.MainFont.Length > 0 ? System.IO.Path.GetFileName(now.MainFont) : "Menus, buttons and notifications", Font(now.MainFont, (x, font) => x with { MainFont = font })),
            Row("Counts and warnings", now.CountFont.Length > 0 ? System.IO.Path.GetFileName(now.CountFont) : "Numbers and warning text", Font(now.CountFont, (x, font) => x with { CountFont = font })));
        var notices = Part("Notifications",
            Row("Mild notifications timer", "Serious ones stay until closed", Ui.Choice("Mild notifications timer", ["15 seconds", "30 seconds", "45 seconds", "60 seconds", "Until closed"], Array.IndexOf(Timers, now.MildTimer), i => Shell.Set(x => x with { MildTimer = Timers[i] }))),
            Toggle("Sound", now.Sound ? "Plays when a mod is quarantined" : "You won't hear when a mod is quarantined.", now.Sound, (x, on) => x with { Sound = on }),
            Toggle("Mod updates", now.TellModUpdates ? "Tells you when mods have updates" : "You only see mod updates on the Mods page.", now.TellModUpdates, (x, on) => x with { TellModUpdates = on }),
            Toggle("Theseus updates", now.TellTheseusUpdates ? "Tells you when parts are out of date" : "You won't hear when Theseus has an update.", now.TellTheseusUpdates, (x, on) => x with { TellTheseusUpdates = on }));
        var general = Part("General",
            Toggle("Start with Windows", "If off, new mods aren't scanned until started", now.StartWithWindows, (x, on) => x with { StartWithWindows = on }),
            Row("Update Theseus", now.UpdatesItself ? "Installs it while Minecraft is closed" : "You choose when to install it", Ui.Choice("Update Theseus", ["Ask me first", "Automatic"], now.UpdatesItself ? 1 : 0, i => Shell.Set(x => x with { UpdatesItself = i == 1 }))),
            Toggle("Ask before lowering protection", now.AskBeforeLowering ? "Windows asks you to approve it" : "Any program could lower your protection without you seeing it.", now.AskBeforeLowering, (x, on) => x with { AskBeforeLowering = on }),
            Row("VirusTotal key", s.HasVirusTotalKey ? s.VirusTotalKeyWorks ? "Working" : "VirusTotal didn't accept it" : "Not added", Ui.Button(s.HasVirusTotalKey ? "Change" : "Add", () => Shell.Show(new KeyWindow(Shell, "VirusTotal", s.HasVirusTotalKey)), x: 14)),
            Row("CurseForge key", s.HasCurseForgeKey ? "Added" : "Not added", Ui.Button(s.HasCurseForgeKey ? "Change" : "Add", () => Shell.Show(new KeyWindow(Shell, "CurseForge", s.HasCurseForgeKey)), x: 14)));
        var logs = Part("Logs",
            Toggle("Keep logs", now.KeepLogs ? "They stay on this PC" : "A report can't say what went wrong.", now.KeepLogs, (x, on) => x with { KeepLogs = on }),
            Row("Delete all logs now", "You can't undo this", Ui.Button("Delete", () => Shell.Show(new SureWindow("Delete all logs?", "You can't undo this. Your History page stays.", "Delete", "Keep them", () => Shell.Ask(Commands.DeleteLogs))), x: 14)));
        return Ui.Col(24, Ui.H1("Settings"), Ui.Halves(24, false, Ui.Col(24, look, notices), Ui.Col(24, general, logs)), Ui.Row(0, Ui.Grow(Ui.Link("Built from and licenses", () => Shell.Open("Built from", ""), Look.Faint)), Ui.Text("Theseus " + Product.Version, Look.Faint)));
    }

    private static PixelBox Part(string title, params UIElement[] rows) => Ui.Panel(Ui.Col(6, Ui.H2(title), Ui.Rows(0, 12, rows)), 20, 18, 10);

    private static Flex Row(string name, string below, UIElement right) => Ui.Row(16, Ui.Grow(Ui.Two(name, below)), right);

    private Flex Toggle(string name, string below, bool on, Func<AppSettings, bool, AppSettings> set) => Row(name, below, Ui.OnOff(name, on, next => Shell.Set(s => set(s, next))));

    private Flex Font(string now, Func<AppSettings, string, AppSettings> set) => Ui.Row(12, now.Length > 0 ? Ui.Button("Built-in", () => Shell.Set(s => set(s, "")), x: 14) : null, Ui.Button("Import a font", () =>
    {
        var ask = new OpenFileDialog { Filter = "Fonts|*.ttf;*.otf" };
        if (ask.ShowDialog() != true)
        {
            return;
        }

        if (Look.IsFont(ask.FileName))
        {
            Shell.Set(s => set(s, ask.FileName));
        }
        else
        {
            Shell.Say("That font can't be used", "Windows couldn't read it. Try another one, or download it again.");
        }
    }, x: 14));
}
