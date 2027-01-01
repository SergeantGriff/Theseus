using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Theseus.Setup.Engine;
using Theseus.UI.Kit;

namespace Theseus.Setup.Pages;

internal enum Step
{
    Welcome,
    License,
    Keys,
    Options,
    Antivirus,
    Install,
    Finish
}

/// <summary>The installer's pages.</summary>
internal sealed class SetupWindow : Window, IResult
{
    private static readonly Brush Soft = Look.Solid(Look.Parse("#B9BEC8")), Later = Look.Solid(Look.Parse("#7E838F"));

    private readonly Payload? _payload;
    private readonly string _version;
    private readonly string? _installed;
    private readonly SetupOptions _options = new();
    private readonly SetupLog _log = new();
    private readonly IReadOnlyList<string> _others;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private SetupEngine? _engine;
    private TextBlock? _virusTotalWord, _curseForgeWord;
    private PixelButton? _next;
    private bool _steps, _working, _noException, _byHand, _scan = true, _open = true, _closing;
    private string _failed = "";
    private int _question;

    public int Result { get; private set; } = Program.Cancelled;

    public Step At { get; private set; }

    public KeyState VirusTotal { get; private set; }

    public KeyState CurseForge { get; private set; }

    /// <summary>How far the install is, for the list with dots.</summary>
    public int Done { get; private set; }

    /// <param name="payload">Null only when the pages are drawn for a test.</param>
    public SetupWindow(Payload? payload, string version, string? installed = null, IReadOnlyList<string>? others = null)
    {
        (_payload, _version) = (payload, version);
        _installed = payload is null ? installed : WindowsIntegration.InstalledVersion;
        _others = others ?? Antivirus.Others();
        _options.KeepSettings = _installed is not null;
        Title = "Theseus Setup";
        Icon = new BitmapImage(new Uri(Look.Home + "Assets/Theseus.ico"));
        Background = Look.Back;
        ResizeMode = ResizeMode.CanMinimize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        _typing.Tick += (_, _) => CheckKeys();
        Closing += (_, e) =>
        {
            _typing.Stop();
            _question++; // an answer about a key comes too late now
            if (_working)
            {
                e.Cancel = true; // the same as Cancel: first the PC goes back to the way it was
                Cancel();
                _closing = true;
            }
        };
        Go(Step.Welcome);
    }

    private bool IsUpdate => _installed is not null;

    // ---- the frame

    public void Go(Step step)
    {
        At = step;
        Draw();
    }

    private void Draw()
    {
        (_virusTotalWord, _curseForgeWord, _next) = (null, null, null);
        var side = new StackPanel { Width = 230, Background = Look.Solid(Look.Parse("#15171C")) };
        var name = Ui.Text("Theseus", Look.Title, 27);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var hero = Ui.Picture("hero.png", 118, 179, sharp: false);
        hero.Margin = new Thickness(0, 28, 0, 12);
        name.Margin = new Thickness(0, 0, 0, 22);
        side.Children.Add(hero);
        side.Children.Add(name);
        foreach (Step step in Enum.GetValues(typeof(Step)))
        {
            if (IsUpdate && step is not (Step.Welcome or Step.Install or Step.Finish))
            {
                continue;
            }

            var color = step < At ? Look.GreenText : step == At ? Look.Title : Later;
            var row = Ui.Row(14, Ui.Dot(step < At ? Look.GreenText : step == At ? Look.Accent : Look.Button), Ui.Text(step.ToString(), color));
            row.Margin = new Thickness(28, 8, 28, 8);
            AutomationProperties.SetName(row, $"{step}, {(step < At ? "done" : step == At ? "this page" : "later")}");
            side.Children.Add(row);
        }

        var (title, below, inside, buttons) = Page();
        var body = new DockPanel { Margin = new Thickness(34, 36, 34, 28), LastChildFill = true };
        var right = Ui.Row(12, buttons);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.Margin = new Thickness(0, 22, 0, 0);
        DockPanel.SetDock(right, Dock.Bottom);
        body.Children.Add(right);
        var middle = Ui.Col(14, inside);
        middle.VerticalAlignment = VerticalAlignment.Top;
        var top = Ui.Col(22, Ui.Col(12, Ui.H1(title, 40), Ui.Text(below, Soft, line: 27)), middle);
        top.VerticalAlignment = VerticalAlignment.Top;
        body.Children.Add(top);
        var all = new DockPanel { Width = 960, Height = 680, Background = Look.Back };
        DockPanel.SetDock(side, Dock.Left);
        all.Children.Add(side);
        all.Children.Add(body);

        // On a small screen everything gets smaller, so the buttons are always there.
        double room = Math.Min(1, Math.Min((SystemParameters.WorkArea.Height - 50) / 680, (SystemParameters.WorkArea.Width - 20) / 960));
        all.LayoutTransform = new ScaleTransform(room, room);
        Content = all;
    }

    private (string Title, string Below, UIElement?[] Inside, UIElement[] Buttons) Page()
    {
        UIElement next = _next = Ui.Button("Next", () => Go(At + 1), gold: true);
        UIElement back = Ui.Button("Back", () => Go(At - 1));
        switch (At)
        {
            case Step.Welcome when IsUpdate:
            {
                bool same = _installed == _version, older = Version.TryParse(_installed, out var have) && Version.TryParse(_version, out var mine) && mine < have;
                return (older ? "You have a newer one" : same ? "Repair Theseus" : "Update Theseus",
                    older ? $"Theseus {_installed} is installed, and this is the older {_version}." : same ? $"Theseus {_version} is already installed. This puts every file back the way it should be." : $"You have Theseus {_installed}. This installs {_version}.",
                    [Ui.Panel(Line(older ? "An older version can have problems that the newer one fixed, so Setup stops here." : "Your settings, Quarantine and backups stay. If the new copy doesn't start, the one you have now comes back."))],
                    older ? [Ui.Button("Close", Close, gold: true)] : [Ui.Button("Cancel", Close), Ui.Button(same ? "Repair" : "Update", Install, gold: true)]);
            }

            case Step.Welcome:
                return ("Welcome to Theseus", "Scans your Minecraft mods for malware and stops the dangerous ones before the game can load them.",
                    [Ui.Panel(Line("Setup takes a few minutes. You will need a free VirusTotal account, and Setup shows you how to get one."))], [Ui.Button("Cancel", Close), next]);
            case Step.License:
                var read = Ui.Row(10, Ui.Button("Read the full license", () => Read("GNU General Public License", "LICENSE")), Ui.Button("Built from", () => Read("Built from", "CREDITS.md")));
                read.Margin = new Thickness(0, 0, 0, 8);
                return ("License", "Theseus is free and open source, under the GNU General Public License, version 3.",
                    [Ui.Panel(Ui.Col(14, Line("Anyone can use, change and share it, as long as shared versions stay open source too."), Line("It comes with no warranty. No scanner catches everything."), read))], [back, Ui.Button("I agree", () => Go(Step.Keys), gold: true)]);
            case Step.Keys:
                _next.IsEnabled = KeysReady;
                var inside = new UIElement[]
                {
                    Key("VirusTotal", "Needed. Compares your mods against about 70 antivirus programs.", "Get a free key", _options.VirusTotalKey, out _virusTotalWord, k => (_options.VirusTotalKey, VirusTotal) = (k, k.Length == 0 ? KeyState.Empty : KeyState.Checking), () => new KeyHelpWindow(true) { Owner = this }.ShowDialog()),
                    Key("CurseForge", "Shows updates for CurseForge mods. You can add it later in Settings.", "Get a key", _options.CurseForgeKey, out _curseForgeWord, k => (_options.CurseForgeKey, CurseForge) = (k, k.Length == 0 ? KeyState.Empty : KeyState.Checking), () => new KeyHelpWindow(false) { Owner = this }.ShowDialog())
                };
                ShowKeys();
                return ("Add your keys", "A key lets Theseus use a website for you. Keys stay on this PC, encrypted.", inside, [back, next]);
            case Step.Options:
                return ("Options", "You can change all of these later.",
                [
                    Ui.Panel(Ui.Rows(0, 12,
                    [
                        Choose("Start with Windows", "If off, new mods aren't scanned until you open Theseus", _options.StartWithWindows, on => _options.StartWithWindows = on),
                        Choose("Hold new mods", "Keeps new mods from loading until all scans finish", _options.HoldNewMods, on => _options.HoldNewMods = on),
                        Choose("Desktop shortcut", "Adds Theseus to your desktop", _options.Desktop, on => _options.Desktop = on)
                    ])),
                    Ui.Panel(Ui.Col(8, Ui.Text("Folders to scan", Look.Quiet), Line(@"AppData\Roaming\.minecraft\mods" + "\n" + Downloads())), bottom: 18)
                ], [back, next]);
            case Step.Antivirus:
                return Exception(back);
            case Step.Install when _failed.Length > 0:
                return (_engine?.Cancelled == true ? "Nothing was installed" : "That didn't work", "Your PC is back the way it was.",
                    [Ui.Panel(Ui.Col(10, Line(_engine?.Cancelled == true ? "You can run Setup again whenever you like." : "Try again after restarting your PC. If it keeps happening, report it on Theseus's GitHub page with this file:"), _engine?.Cancelled == true ? null : Line(_failed, Look.AccentText)), bottom: 18)],
                    [Ui.Button("Close", Close, gold: true)]);
            case Step.Install:
                string[] steps = ["Copied Theseus", "Verified every file", "Set up protection", "Starting Theseus", "Testing it with a harmless fake mod"];
                var rows = new StackPanel();
                var bar = Ui.Progress((Done + 0.1) / steps.Length, 20, "Installing");
                bar.Margin = new Thickness(0, 4, 0, 14);
                rows.Children.Add(bar);
                for (int i = 0; i < steps.Length; i++)
                {
                    var row = Ui.Row(14, Ui.Dot(i < Done ? Look.GreenText : i == Done ? Look.Accent : Look.Button), Ui.Text(steps[i], i < Done ? Look.Text : i == Done ? Look.Title : Later));
                    row.Margin = new Thickness(0, 9, 0, 9);
                    AutomationProperties.SetName(row, $"{steps[i]}: {(i < Done ? "done" : i == Done ? "now" : "later")}");
                    rows.Children.Add(row);
                }

                var cancel = Ui.Button(_engine?.Cancelled == true ? "Cancelling" : "Cancel", Cancel);
                cancel.IsEnabled = _engine?.Cancelled != true && Done < steps.Length;
                return ("Installing", "This takes about a minute.", [Ui.Panel(rows)], [cancel]);
            default:
                return ("You're protected", "Every file was verified, and Theseus passed its test.",
                [
                    _noException ? Ui.Panel(Line("Windows didn't accept the antivirus exception. If your antivirus ever blocks Theseus, add its folder there by hand.", Look.OrangeText)) : null,
                    Ui.Panel(Ui.Rows(0, 12,
                    [
                        Choose("Scan all my mods now", "Wait to play until this finishes", _scan, on => _scan = on),
                        Choose("Open Theseus", "Shows the scan as it runs", _open, on => _open = on)
                    ])),
                    Ui.Text("Look for the shield by your clock. If you see it, Theseus is running.", Look.Quiet, line: 27)
                ], [Ui.Button("Finish", Finish, gold: true)]);
        }
    }

    private static TextBlock Line(string text, Brush? color = null) => Ui.Text(text, color, line: 27);

    private UIElement Choose(string name, string below, bool on, Action<bool> set) => Ui.Row(16, Ui.Grow(Ui.Two(name, below)), new Theseus.UI.Kit.Switch(name, on, next =>
    {
        set(next);
        Draw();
    }));

    private static string Downloads() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    // ---- keys

    private PixelBox Key(string site, string about, string get, string now, out TextBlock word, Action<string> changed, Action help)
    {
        word = Ui.Text("", Look.Quiet);
        var box = new PasswordBox { Password = now, PasswordChar = '*', Background = Brushes.Transparent, BorderThickness = default, Foreground = Look.Title, CaretBrush = Look.Title, FontFamily = Look.Main, FontSize = 18, VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null };
        AutomationProperties.SetName(box, $"Your {site} key");
        var hint = Ui.Text("Paste your key here", Later);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(2, 0, 0, 0);
        hint.Visibility = now.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        box.PasswordChanged += (_, _) =>
        {
            hint.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            changed(box.Password.Trim());
            ShowKeys();
            _typing.Stop();
            _typing.Start();
        };
        var both = new Grid();
        both.Children.Add(hint);
        both.Children.Add(box);
        var field = Ui.Box(Look.Field, 4, Ui.Pad(14, 0), both);
        field.Height = 40;
        field.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Panel(Ui.Col(0, Ui.Row(12, Ui.Grow(Ui.H2(site)), word), new Border { Padding = new Thickness(0, 8, 0, 12), Child = Ui.Text(about, Look.Quiet, line: 25) }, Ui.Row(10, Ui.Grow(field), Ui.Button(get, help))), bottom: 18);
    }

    private bool KeysReady => VirusTotal == KeyState.Works && CurseForge is KeyState.Empty or KeyState.Works;

    private void ShowKeys()
    {
        void Word(TextBlock? where, KeyState state, bool needed) =>
            (where!.Text, where.Foreground) = state switch
            {
                KeyState.Works => ("Working", Look.GreenText),
                KeyState.Checking => ("Checking", Look.Quiet),
                KeyState.Wrong => ("This key doesn't work", Look.RedText),
                KeyState.NoAnswer => ("No answer. Are you online?", Look.OrangeText),
                _ => (needed ? "Needed" : "Optional", Look.Quiet)
            };

        if (_virusTotalWord is not null && _curseForgeWord is not null)
        {
            Word(_virusTotalWord, VirusTotal, true);
            Word(_curseForgeWord, CurseForge, false);
            _next!.IsEnabled = KeysReady;
        }
    }

    private async void CheckKeys()
    {
        _typing.Stop();
        int question = ++_question;
        string one = _options.VirusTotalKey, two = _options.CurseForgeKey;
        Task<KeyState> first = VirusTotal == KeyState.Checking ? Engine.Keys.Check(true, one) : Task.FromResult(VirusTotal), second = CurseForge == KeyState.Checking ? Engine.Keys.Check(false, two) : Task.FromResult(CurseForge);
        await Task.WhenAll(first, second);
        if (question == _question && one == _options.VirusTotalKey && two == _options.CurseForgeKey)
        {
            (VirusTotal, CurseForge) = (first.Result, second.Result);
            ShowKeys();
        }
    }

    /// <summary>Only for the pictures.</summary>
    public void Pretend(KeyState virusTotal, string key, int done)
    {
        (VirusTotal, _options.VirusTotalKey, Done) = (virusTotal, key, done);
        Draw();
    }

    // ---- the antivirus exception

    private (string, string, UIElement?[], UIElement[]) Exception(UIElement back)
    {
        string dir = WindowsIntegration.InstallDir;
        var about = Ui.Panel(Ui.Col(14, Line("Theseus stores malware patterns so it can recognize them. Another antivirus can mistake those for real malware."),
            Ui.Mixed(null, 27, "This only covers the Theseus folder:", Ui.Break(), Ui.In(Look.AccentText, dir))), bottom: 18);
        var skip = Ui.Button("Skip", Install);
        const string why = "Recommended. Without this exception, your antivirus may block Theseus and stop it from working.";
        if (_others.Count == 0)
        {
            return ("Antivirus exception", why, [about], [back, skip, Ui.Button("Add exception", () =>
            {
                _options.AntivirusException = true;
                Install();
            }, gold: true)]);
        }

        var hand = Ui.Panel(Ui.Row(16, Ui.Grow(Ui.Two($"You use {string.Join(" and ", _others)}", "Open it, look for exceptions or exclusions, and add that folder by hand.")), Ui.Button("Copy the folder", () =>
        {
            try
            {
                Clipboard.SetText(dir);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Another program is using the clipboard right now.
            }
        })), bottom: 18);
        return ("Antivirus exception", why, [about, hand], [back, skip, Ui.Button("I added it", () =>
        {
            _byHand = true;
            Install();
        }, gold: true)]);
    }

    // ---- installing

    private async void Install()
    {
        if (_steps || _payload is null)
        {
            return;
        }

        _steps = _working = true;
        _options.ExceptionByHand = _byHand;
        _engine = new SetupEngine(_log)
        {
            Progress = done => Dispatcher.BeginInvoke(new Action(() =>
            {
                Done = done;
                if (_working)
                {
                    Draw();
                }
            }))
        };
        Go(Step.Install);
        bool worked;
        try
        {
            worked = await Task.Run(() => _engine.Install(_payload, _version, _options));
        }
        catch (Exception ex)
        {
            _log.Error("The install stopped", ex);
            worked = false;
        }

        _working = false;
        if (worked)
        {
            // Cancel can come too late. Then Theseus is installed, and that's what the page says.
            Result = Program.Ok;
            if (_closing)
            {
                Close();
                return;
            }

            _noException = _options.AntivirusException && !Antivirus.AddedByTheseus && !Antivirus.Has(WindowsIntegration.InstallDir);
            Go(Step.Finish);
            return;
        }

        Result = _engine.Cancelled ? Program.Cancelled : Program.Failed;
        _failed = _engine.Cancelled ? "cancelled" : _log.Save(null) ?? "The file couldn't be saved.";
        Draw();
        if (_closing)
        {
            Close();
        }
    }

    private void Cancel()
    {
        if (_engine is { Cancelled: false })
        {
            _engine.Cancelled = true;
            Draw();
        }
    }

    private async void Finish()
    {
        IsEnabled = false;
        if (_scan)
        {
            await Task.Run(() => ServiceOps.Ask(WindowsIntegration.InstallDir, Questions.FullScan, null, _log, 10));
        }

        if (!IsLoaded)
        {
            return; // the user closed it meanwhile
        }

        if (_open)
        {
            Links.AsUser(WindowsIntegration.UiExe);
        }

        Close();
    }

    private void Read(string title, string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file);
        using var reader = new StreamReader(stream ?? Stream.Null);
        new ReadWindow(title, reader.ReadToEnd()) { Owner = this }.ShowDialog();
    }
}

internal static class Links
{
    /// <summary>Opens something with the user's own rights. Setup has administrator rights, which a browser or Theseus's window must never get.</summary>
    public static void AsUser(string what)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{what}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Windows has no explorer right now. The user can still open it from the Start menu.
        }
    }
}
