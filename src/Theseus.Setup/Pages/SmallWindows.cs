using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Theseus.Setup.Engine;
using Theseus.UI;
using Theseus.UI.Kit;

namespace Theseus.Setup.Pages;

internal sealed class ReadWindow(string title, string text) : SmallWindow(title, null, close => Inside(text, close))
{
    private static IEnumerable<UIElement?> Inside(string text, Action close)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 400, FontSize = 14, FontFamily = new FontFamily("Consolas, Segoe UI"),
            Background = Brushes.Transparent, Foreground = Look.Text, BorderThickness = default
        };
        AutomationProperties.SetName(box, "The text");
        yield return Inner(box, 16, 12);
        yield return Ui.Button("Close", close, gold: true);
    }
}

/// <summary>The steps to a key.</summary>
internal sealed class KeyHelpWindow(bool virusTotal) : SmallWindow(virusTotal ? "Get a free VirusTotal key" : "Get a CurseForge key", Look.Accent, close => Inside(virusTotal, close))
{
    private static IEnumerable<UIElement?> Inside(bool virusTotal, Action close)
    {
        string[] steps = virusTotal
            ? ["Make a free account on VirusTotal, or sign in.", "Click your name at the top right, then \"API key\".", "Copy the key and paste it in Setup."]
            : ["Sign in on the CurseForge console.", "Open \"API Keys\".", "Copy the key and paste it in Setup."];
        yield return Inner(Ui.Rows(0, 12, steps.Select((s, i) => (UIElement?)Ui.Row(14, Ui.Text((i + 1).ToString(), Look.AccentText, bold: true), Ui.Grow(Ui.Text(s, Look.Title, line: 25))))));
        yield return Ui.Text("Never share a key. Theseus keeps it encrypted on this PC and only shows it to that website.", Look.Quiet, line: 27);
        yield return Buttons(Ui.Button("Close", close), Ui.Button("Open the page", () => Links.AsUser(virusTotal ? "https://www.virustotal.com/gui/my-apikey" : "https://console.curseforge.com/"), gold: true));
    }
}

/// <summary>"Uninstall Theseus?" It opens with the user's own rights, and Windows asks for approval when they press Uninstall.</summary>
internal sealed class UninstallWindow : SmallWindow, IResult
{
    private sealed class State
    {
        public int? Quarantine, Held;
        public int Step; // 0 the question, 1 removing, 2 removed, 3 it didn't work
        public readonly UninstallOptions Options = new();
        public string Note = "";
        public Action Redraw = () => { };
        public Action<int> End = _ => { };
    }

    private readonly State _state;

    public int Result { get; private set; } = Program.Cancelled;

    public UninstallWindow(int? quarantine = null, int? held = null, int step = 0, string note = "") : this(new State { Quarantine = quarantine, Held = held, Step = step, Note = note }, ask: quarantine is null && step == 0)
    {
    }

    private UninstallWindow(State state, bool ask) : base(Titles(state), Look.Orange, close => Inside(state, close))
    {
        _state = state;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        state.Redraw = () =>
        {
            Rename(Titles(state));
            Draw();
        };
        state.End = code => Result = code;
        Closing += (_, e) => e.Cancel = state.Step == 1;
        if (ask)
        {
            Loaded += async (_, _) => await Count();
        }
    }

    private static string Titles(State state) => state.Step switch { 1 => "Removing Theseus", 2 => "Theseus is removed", 3 => "That didn't work", _ => "Uninstall Theseus?" };

    // How many there are. When Theseus doesn't answer, the questions are asked without numbers.
    private async Task Count()
    {
        string? answer = await Task.Run(() => ServiceOps.Ask(WindowsIntegration.InstallDir, Questions.Status, null, new SetupLog(), 5));
        int? Number(string name) => answer is not null && Regex.Match(answer, $"\"{name}\":(\\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
        (_state.Quarantine, _state.Held) = (Number("inQuarantine"), Number("held"));
        if (_state.Step == 0)
        {
            Draw();
        }
    }

    private static IEnumerable<UIElement?> Inside(State state, Action close)
    {
        switch (state.Step)
        {
            case 1:
                yield return Ui.Text("This takes about half a minute.", Look.Text, line: 27);
                yield break;
            case 2:
                yield return Ui.Text("Your other mods, worlds and current game settings stayed the same.", Look.Text, line: 27);
                foreach (string note in state.Note.Split(['\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return Ui.Text(note, Look.OrangeText, line: 27);
                }

                yield return Ui.Button("Close", close, gold: true);
                yield break;
            case 3:
                yield return Ui.Text(state.Note, Look.OrangeText, line: 27);
                yield return Ui.Button("Close", close, gold: true);
                yield break;
        }

        static string Many(int? n, string one, string many, string some) => n is null ? some : n == 1 ? "1 " + one : $"{n} {many}";
        var chosen = state.Options;
        yield return Ui.Text("Your mods will no longer be scanned.", Look.OrangeText, line: 27);
        yield return Inner(Ui.Rows(0, 12,
        [
            state.Quarantine == 0 ? null : Two(state, Many(state.Quarantine, "mod in Quarantine", "mods in Quarantine", "Mods in Quarantine"), "Delete", "Keep secured", chosen.KeepQuarantine, on => chosen.KeepQuarantine = on),
            state.Held == 0 ? null : Two(state, Many(state.Held, "held mod", "held mods", "Held mods"), "Leave it off", "Delete", chosen.DeleteHeld, on => chosen.DeleteHeld = on, state.Held == 1 ? null : "Leave them off"),
            Two(state, "Game settings backups", "Keep", "Delete", !chosen.KeepBackups, on => chosen.KeepBackups = !on)
        ]));
        yield return Ui.Text("Your other mods, worlds and current game settings stay the same.", Look.Text, line: 27);
        yield return Ui.Text("Theseus also removes its startup entry, its firewall rules, your saved keys and its antivirus exception.", Look.Text, line: 27);
        yield return Buttons(Ui.Button("Uninstall", () => Go(state)), Ui.Button("Keep Theseus", close, gold: true));
        if (!Program.IsAdministrator())
        {
            yield return Ui.Text("Windows will ask you to approve this.", Look.Quiet, line: 27);
        }
    }

    private static UIElement Two(State state, string what, string first, string second, bool isSecond, Action<bool> set, string? many = null)
    {
        PixelButton Answer(string text, bool here, bool value)
        {
            var button = new PixelButton { Content = Ui.Text(text, here ? Look.OnAccent : Look.Title), Fill = here ? Look.Accent : Look.Button, Padding = Ui.Pad(14, 7), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, $"{what}: {text}{(here ? ", chosen" : "")}");
            button.Click += (_, _) =>
            {
                set(value);
                state.Redraw();
            };
            return button;
        }

        return Ui.Row(6, Ui.Grow(Ui.Text(what, Look.Title, line: 25)), Answer(many ?? first, !isSecond, false), Answer(second, isSecond, true));
    }

    private static async void Go(State state)
    {
        bool byHand = Antivirus.AddedByHand;
        state.Step = 1;
        state.Redraw();
        int code = await Task.Run(() =>
        {
            if (!Program.IsAdministrator())
            {
                return Program.RunAsAdministrator(state.Options.Arguments.Split(' '));
            }

            var engine = new SetupEngine(new SetupLog());
            bool done = engine.Uninstall(state.Options);
            Program.RemoveFolder = done && engine.RunsFromInside;
            return !done ? Program.Failed : engine.Left.Length > 0 ? Program.HeldStay : Program.Ok;
        });
        if (code == Program.Cancelled)
        {
            state.Step = 0; // Windows asked, and the answer was no
            state.Redraw();
            return;
        }

        state.End(code);
        bool removed = code is Program.Ok or Program.HeldStay;
        state.Step = removed ? 2 : 3;
        var notes = new List<string>();
        if (!removed)
        {
            notes.Add(code == Program.AlreadyRunning ? "Theseus Setup is already open. Close it first." : "Theseus couldn't be removed completely. Restart your PC and try again. Uninstall is still in Windows Settings.");
        }
        else
        {
            if (code == Program.HeldStay)
            {
                notes.Add("The held mods couldn't be deleted. They're still in your mods folder, switched off.");
            }

            if (byHand)
            {
                notes.Add($"You added an exception to your antivirus by hand. Remove it there: {WindowsIntegration.InstallDir}");
            }

            if (System.IO.Directory.Exists(WindowsIntegration.DataDir))
            {
                notes.Add($"What you kept is in {WindowsIntegration.DataDir}, still locked. Theseus finds it there when you install it again.");
            }

            // This window runs from Theseus's folder, which can only disappear after it closes.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            timer.Tick += (_, _) => Application.Current.Shutdown(Program.Ok);
            timer.Start();
        }

        state.Note = string.Join("\n", notes);
        state.Redraw();
    }
}
