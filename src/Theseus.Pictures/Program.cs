using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI;
using Theseus.UI.Kit;
using Theseus.UI.Notices;
using Theseus.UI.Windows;

namespace Theseus.Pictures;

/// <summary>
///   Theseus.Pictures FOLDER    draws everything into that folder, clicks everything, and says what's wrong. Ends with 1 when something is.
/// </summary>
internal static class Program
{
    private static readonly List<string> Problems = [];
    private static int _checks;
    private static string _folder = "";

    [STAThread]
    public static int Main(string[] args)
    {
        _folder = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_folder);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        When.Now = () => Examples.Now;
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Pages();
        Notices();
        Windows();
        Looks();
        foreach (string problem in Problems)
        {
            Console.WriteLine("FAIL  " + problem);
        }

        Console.WriteLine($"{_checks - Problems.Count} passed, {Problems.Count} failed");
        return Problems.Count == 0 ? 0 : 1;
    }

    private static void That(string what, bool ok, string note = "")
    {
        _checks++;
        if (!ok)
        {
            Problems.Add(what + (note.Length > 0 ? " -> " + note : ""));
        }
    }

    private static void Wait(int milliseconds = 60)
    {
        var until = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        while (until.ElapsedMilliseconds < milliseconds);
    }

    // ---- drawing

    private static void Picture(string name, FrameworkElement what, double width, double height, Brush? back = null)
    {
        what.Measure(new Size(width, double.IsNaN(height) ? double.PositiveInfinity : height));
        double high = double.IsNaN(height) ? what.DesiredSize.Height : height;
        what.Arrange(new Rect(0, 0, width, high));
        what.UpdateLayout();
        Wait(0);
        var picture = new RenderTargetBitmap((int)width, (int)Math.Ceiling(high), 96, 96, PixelFormats.Pbgra32);
        var behind = new DrawingVisual();
        using (var to = behind.RenderOpen())
        {
            to.DrawRectangle(back ?? Look.Back, null, new Rect(0, 0, width, high));
        }

        picture.Render(behind);
        picture.Render(what);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(_folder, name + ".png"));
        png.Save(file);
        Check(name, what);
    }

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (var below in All(VisualTreeHelper.GetChild(root, i)))
            {
                yield return below;
            }
        }
    }

    // Everything that can be clicked has a name and can be reached with the keyboard, and no words are cut off.
    private static void Check(string where, FrameworkElement what)
    {
        foreach (var one in All(what))
        {
            if (one is ButtonBase { IsVisible: true } or ButtonBase { Visibility: Visibility.Visible })
            {
                var button = (ButtonBase)one;
                That($"{where}: something without a name", AutomationProperties.GetName(button).Length > 0 || button.TemplatedParent is not null);
                That($"{where}: “{AutomationProperties.GetName(button)}” can't be reached with the keyboard", button.Focusable || button.TemplatedParent is not null);
            }

            if (one is TextBlock { ActualWidth: > 0 } text)
            {
                var needs = new TextBlock { FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, TextWrapping = text.TextWrapping, Text = new TextRange(text.ContentStart, text.ContentEnd).Text };
                needs.Measure(new Size(text.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : text.ActualWidth + 0.5, double.PositiveInfinity));
                That($"{where}: “{needs.Text}” is cut off", needs.DesiredSize.Width <= text.ActualWidth + 1.5, $"{needs.DesiredSize.Width:0} in {text.ActualWidth:0}");
            }
        }
    }

    // ---- pages

    private static (Shell Shell, Examples Brain, List<SmallWindow> Small, List<string> Went) Start()
    {
        var brain = new Examples();
        var small = new List<SmallWindow>();
        var went = new List<string>();
        var shell = new Shell(brain) { Show = small.Add, Browse = went.Add, Open = (page, what) => went.Add(page + ":" + what) };
        _ = shell.Refresh();
        Look.Use(brain.Settings);
        return (shell, brain, small, went);
    }

    private static FrameworkElement PageOf(Shell shell, string page, string what = "")
    {
        var window = new MainWindow(shell);
        window.Go(page, what);
        Wait();
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        window.Close();
        return content;
    }

    private static void Pages()
    {
        var (shell, brain, _, _) = Start();
        void Page(string name, double height, string page, string what = "") => Picture(name, PageOf(shell, page, what), 1360, height);

        Page("Main", 1000, "Dashboard");
        Page("Scan", 1000, "Scan");
        brain.Scan = Examples.Running;
        Page("ScanRunning", 1000, "Scan");
        brain.Scan = new ScanView();
        Page("Protection", 1400, "Protection");
        Page("MyMods", 1480, "Mods", "exampleminimap");
        Page("MyModsHeld", 1480, "Mods", "examplestorage");
        Page("Quarantine", 940, "Mods", "quarantine");
        Page("ProtectSettings", 1060, "Backups");
        brain.Status = brain.Status with { Attention = [Examples.Storage] };
        Page("History", 1200, "History");
        Page("Performance", 800, "Performance");
        Page("Settings", 1200, "Settings");
        Page("BuiltFrom", 860, "Built from");

        // What isn't drawn: nothing there yet, and something wrong.
        brain.Status = new StatusAnswer { Methods = new Dictionary<string, string> { ["Theseus scanner"] = "Working", ["VirusTotal"] = "Not working", ["Modrinth records"] = "Off" }, InQuarantine = 0, Broken = ["VirusTotal"], HasVirusTotalKey = true };
        (brain.Installed, brain.Quarantine, brain.Answers[Commands.History], brain.Answers[Commands.Backups]) = ([], [], Array.Empty<HistoryLine>(), Array.Empty<CopyAnswer>());
        Page("extra-dashboard", 900, "Dashboard");
        Page("extra-mods", 900, "Mods");
        Page("extra-quarantine", 700, "Mods", "quarantine");
        Page("extra-history", 700, "History");
        Page("extra-backups", 1060, "Backups");
        foreach (string page in new[] { "Dashboard", "Scan", "Protection", "Mods", "Backups", "History", "Performance", "Settings", "Built from" })
        {
            Click(page, () =>
            {
                var (s, b, small, went) = Start();
                return (PageOf(s, page), b, small, went);
            });
        }
    }

    // ---- notifications

    private static FrameworkElement CardOf(Shell shell, Notice notice, ModView[] mods, bool details, WaitView? wait = null, Action? flip = null, Action? close = null)
    {
        var card = Cards.Make(shell, new News(notice, mods, wait), details, flip ?? (() => { }), close ?? (() => { }));
        return card is null ? throw new InvalidOperationException("no card for " + notice.Kind) : NoticeCenter.Frame(card);
    }

    private static void Notices()
    {
        var (shell, brain, _, _) = Start();
        var (bad, weak, two) = (Examples.Bad, Examples.Weak, Examples.Two);
        var minimap = brain.Installed[1] with { Held = false };
        var held = weak with { Held = true, Rating = ModRating.Scanning };
        string changes = "Render distance, Minecraft, 24 to 12\nShader pack, Shaders, Example to None\nRain sound volume, Example Weather, 80% to 100%";
        (string, Notice, ModView[])[] all =
        [
            ("BadMod", Examples.Notice(NoticeKind.DangerousBlocked, bad), [bad]), ("AlreadyRan", Examples.Notice(NoticeKind.DangerousRan, bad), [bad]), ("WorthALook1", Examples.Notice(NoticeKind.Suspicious, weak), [weak]), ("WorthALook2", Examples.Notice(NoticeKind.SuspiciousHeld, two), [two]),
            ("ModUpdates", Examples.Notice(NoticeKind.ModUpdates, null, ("Mods", "Example Minimap: 2.4.1 to 2.5.0\nExample Weather: 1.2.7 to 1.3.0\nExample Library: 0.9.4 to 0.9.6")), []),
            ("NewAbility", Examples.Notice(NoticeKind.NewAbility, minimap, ("Version", "2.5.0"), ("Before", "2.4.1"), ("New", "Internet"), ("Connects", "example.com"), ("Libraries", "")), [minimap]),
            ("TurnedOff", Examples.Notice(NoticeKind.TurnedOff, null, ("Mods", "no changes"), ("Off", "6"), ("At", Examples.Now.Date.AddHours(15.7).ToUniversalTime().ToString("o")), ("By", "example.exe"), ("AlsoChanged", "Start with Windows")), []),
            ("SettingsChanged", Examples.Notice(NoticeKind.SettingsChanged, null, ("Count", "14"), ("Changes", changes), ("Copy", "29"), ("CopyWhen", Examples.Now.AddMinutes(-5).ToUniversalTime().ToString("o"))), []),
            ("UnfamiliarSite", Examples.Notice(NoticeKind.UnfamiliarSite, held), [held with { CameFrom = "example.com" }]), ("FakeSite", Examples.Notice(NoticeKind.FakeSite, two), [two with { CameFrom = "modrlnth.example", ImitatedSite = "modrinth.com" }]),
            ("NoScan", Examples.Notice(NoticeKind.CannotScan, two), [two with { Rating = ModRating.CannotScan }]), ("VirusTotalDown", new Notice { Key = "virustotal", Kind = NoticeKind.VirusTotalDown, Mods = ["a", "b"] }, []),
            ("extra-DangerousFound", Examples.Notice(NoticeKind.DangerousFound, bad), [bad with { Held = true }]), ("extra-NewToVirusTotal", Examples.Notice(NoticeKind.NewToVirusTotal, weak), [weak]), ("extra-KeyStopped", Examples.Notice(NoticeKind.KeyStopped), []),
            ("extra-ReadyToPlay", Examples.Notice(NoticeKind.ReadyToPlay), []), ("extra-NoLongerFlagged", Examples.Notice(NoticeKind.NoLongerFlagged, bad), [bad]), ("extra-Restarted", Examples.Notice(NoticeKind.Restarted, null, ("Mods", "no changes")), []),
            ("extra-Changed", Examples.Notice(NoticeKind.Changed, null, ("What", "Start with Windows"), ("By", "example.exe")), []), ("extra-InternetCutOff", Examples.Notice(NoticeKind.InternetCutOff, null, ("By", "example.exe")), []),
            ("extra-SettingsReset", Examples.Notice(NoticeKind.SettingsReset), []), ("extra-TheseusUpdates", Examples.Notice(NoticeKind.TheseusUpdates, null, ("Count", "2"), ("Names", "Rempart, Node.js")), []), ("extra-TheseusUpdated", Examples.Notice(NoticeKind.TheseusUpdated, null, ("Version", "1.2.0")), [])
        ];
        foreach (var (name, notice, mods) in all)
        {
            foreach (bool details in new[] { false, true })
            {
                string file = name + (details ? "-details" : "");
                try
                {
                    Picture(file, Around(CardOf(shell, notice, mods, details)), 640, double.NaN);
                    Click(file, () =>
                    {
                        var (s, b, small, went) = Start();
                        return (CardOf(s, notice, mods, details, null, () => went.Add("flip"), () => went.Add("close")), b, small, went);
                    });
                }
                catch (InvalidOperationException ex)
                {
                    That(file, false, ex.Message);
                }
            }
        }

        foreach (var kind in Enum.GetValues<NoticeKind>())
        {
            That($"there's a notification for {kind}", kind == NoticeKind.MinecraftStopped || all.Any(a => a.Item2.Kind == kind));
        }

        Picture("MinecraftStopped", Around(CardOf(shell, Examples.Notice(NoticeKind.MinecraftStopped, weak), [weak], false, Examples.Wait)), 550, double.NaN);
        Picture("extra-MinecraftStopped-closed", Around(CardOf(shell, Examples.Notice(NoticeKind.MinecraftStopped), [], false, Examples.Wait with { Mods = [], Closed = ["example-lamps-2.1.jar"], SecondsLeft = null })), 550, double.NaN);
        var tray = new StatusAnswer { Methods = new Dictionary<string, string> { ["VirusTotal"] = "Working" } };
        string chosen = "";
        Picture("Tray", Around(TrayIcon.Menu(tray, c => chosen = c)), 520, double.NaN);
        var red = TrayIcon.Menu(tray with { Attention = [two], InQuarantine = 1 }, c => chosen = c);
        Picture("Tray-attention", Around(red), 520, double.NaN);
        foreach (var item in All(red).OfType<PixelButton>().ToList())
        {
            item.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            That("the tray menu: " + AutomationProperties.GetName(item), chosen == AutomationProperties.GetName(item));
        }
    }

    private static Border Around(UIElement what) => new() { Padding = new Thickness(40), Child = what };

    // ---- small windows

    private static FrameworkElement Inside(Window window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        return content;
    }

    private static void Windows()
    {
        var (shell, brain, _, _) = Start();
        brain.Settings = brain.Settings with { TrustedSites = ["example.com"] };
        _ = shell.Refresh();
        Wait();
        var all = new Dictionary<string, Func<Shell, SmallWindow>>
        {
            ["TrustedSites"] = s => new SitesWindow(s), ["FirewallOff"] = s => new TurnOffWindow(s, "Firewall for Theseus", "This only affects Theseus. Your regular firewall stays the way it is.", x => x with { Firewall = false }), ["PauseWindow"] = s => new PauseWindow(s),
            ["Restore"] = s => new RestoreWindow(s, new Examples().Quarantine[0]), ["ReportProblem"] = s => new ReportWindow(s), ["PlayAnyway"] = s => new PlayWindow(s, "x", Examples.Wait), ["extra-PlayAnyway-old"] = s => new PlayWindow(s, "x", Examples.Wait with { HasOld = true, SecondsLeft = null }), ["extra-PlayAnyway-closed"] = s => new PlayWindow(s, "x", Examples.Wait with { Mods = [], Closed = ["example-lamps-2.1.jar"], SecondsLeft = null }),
            ["extra-Recommended"] = s => new RecommendedWindow(s, (s.Settings with { Strictness = 2 }).WithRecommendedProtection()), ["extra-Color"] = s => new ColorWindow(s), ["extra-Key"] = s => new KeyWindow(s, "VirusTotal", true), ["extra-Key2"] = s => new KeyWindow(s, "CurseForge", true),
            ["extra-Legend"] = _ => new LegendWindow(), ["extra-Sure"] = s => new SureWindow("Delete Example Mod?", "This removes it from your PC for good. You can't undo this.", "Delete", "Keep in Quarantine", () => s.Browse("deleted")), ["extra-Text"] = _ => new TextWindow("MIT", "Permission is hereby granted\nfree of charge")
        };
        foreach (var (name, make) in all)
        {
            Picture(name, Inside(make(shell)), 720, double.NaN);
            Click(name, () =>
            {
                var (s, b, small, went) = Start();
                return (Inside(make(s)), b, small, went);
            });
        }
    }

    // ---- clicking

    /// <summary>
    /// Clicks everything once, each time on a fresh copy. Nothing may fail, and each click has to do something: ask the service,
    /// open something, or change what's shown.
    /// </summary>
    private static void Click(string where, Func<(FrameworkElement What, Examples Brain, List<SmallWindow> Small, List<string> Went)> make)
    {
        static List<ButtonBase> Buttons(FrameworkElement of) => [.. All(of).OfType<ButtonBase>().Where(b => b.TemplatedParent is null && AutomationProperties.GetName(b).Length > 0)];
        static void Lay(FrameworkElement what)
        {
            what.Measure(new Size(1360, 3000));
            what.Arrange(new Rect(0, 0, 1360, 3000));
            what.UpdateLayout();
        }

        var first = make();
        Lay(first.What);
        int count = Buttons(first.What).Count;
        for (int i = 0; i < count; i++)
        {
            var (what, brain, small, went) = make();
            Lay(what);
            var buttons = Buttons(what);
            if (i >= buttons.Count)
            {
                break;
            }

            string name = AutomationProperties.GetName(buttons[i]);
            if (name.StartsWith("Choose a f", StringComparison.Ordinal) || name is "Add a folder" or "Import a font" or "Save update details" or "Make crash pack" or "Save and open GitHub")
            {
                continue; // these open a window of Windows itself
            }

            int asked = brain.Asked.Count;
            try
            {
                if (buttons[i] is ToggleButton toggle)
                {
                    var peer = new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(toggle);
                    ((System.Windows.Automation.Provider.IToggleProvider)peer).Toggle();
                    toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                else
                {
                    buttons[i].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }

                Wait(0);
                bool closes = name is "Close" or "Cancel" or "Done" or "Keep it" or "Keep it on" or "Keep them" or "Keep in Quarantine" or "Keep mine" or "Wait for the scan" or "Keep the ones I have" or "Save"; // those only close their window
                That($"{where}: “{name}” does nothing", closes || buttons[i] is Tick || name.Contains(": ", StringComparison.Ordinal) || brain.Asked.Count > asked || small.Count > 0 || went.Count > 0 || !Buttons(what).SequenceEqual(buttons) || name.Contains(", chosen") || name.Contains("shown") || name.Contains("the one you use"));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                That($"{where}: “{name}” fails", false, ex.GetType().Name + " " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
            }

            foreach (var popup in All(what).OfType<Popup>())
            {
                popup.IsOpen = false;
            }
        }
    }

    // ---- the light theme, another color, and the text sizes

    private static void Looks()
    {
        foreach (var (name, settings) in new[] { ("light", new AppSettings { LightTheme = true }), ("blue", new AppSettings { Color = "#4FA8F0" }), ("large", new AppSettings { TextSize = TextSize.Large }), ("small", new AppSettings { TextSize = TextSize.Small }) })
        {
            var (shell, brain, _, _) = Start();
            brain.Settings = brain.Settings with { LightTheme = settings.LightTheme, Color = settings.Color, TextSize = settings.TextSize };
            _ = shell.Refresh();
            Wait();
            Picture(name + "-dashboard", PageOf(shell, "Dashboard"), 1360, 1000);
            Picture(name + "-mods", PageOf(shell, "Mods", "exampleminimap"), 1360, name == "large" ? 1700 : 1480);
            Picture(name + "-protection", PageOf(shell, "Protection"), 1360, name == "large" ? 1700 : 1400);
            Picture(name + "-notice", Around(CardOf(shell, Examples.Notice(NoticeKind.DangerousBlocked, Examples.Bad), [Examples.Bad], true)), 640, double.NaN);
        }

        // The smallest the window can get.
        var (s, _, _, _) = Start();
        Picture("narrow-mods", PageOf(s, "Mods", "examplestorage"), 964, 1500);
        Picture("narrow-dashboard", PageOf(s, "Dashboard"), 964, 1100);
    }
}
