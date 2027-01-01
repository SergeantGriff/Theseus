using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Theseus.Setup.Engine;
using Theseus.Setup.Pages;
using Theseus.UI;
using Theseus.UI.Kit;

namespace Theseus.SetupPictures;

/// <summary>Theseus.SetupPictures FOLDER: draws everything into that folder, and ends with 1 when something's wrong.</summary>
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
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (Step step in Enum.GetValues(typeof(Step)))
        {
            var window = Setup();
            window.Go(step);
            window.Pretend(step == Step.Keys ? KeyState.Works : KeyState.Empty, step == Step.Keys ? "0123456789abcdef" : "", 3);
            Page("Inst" + ((int)step + 1), window, step == Step.Welcome ? "Cancel, Next" : step == Step.Finish ? "Finish" : step == Step.Install ? "Cancel" : null);
        }

        foreach (var (name, state) in new[] { ("extra-key-wrong", KeyState.Wrong), ("extra-key-empty", KeyState.Empty), ("extra-key-offline", KeyState.NoAnswer) })
        {
            var window = Setup();
            window.Go(Step.Keys);
            window.Pretend(state, state == KeyState.Empty ? "" : "0123", 0);
            That(name + ": Next is off", All(window).OfType<PixelButton>().Any(b => AutomationProperties.GetName(b) == "Next" && !b.IsEnabled));
            Page(name, window, null);
        }

        var other = Setup(["Example Antivirus"]);
        other.Go(Step.Antivirus);
        Page("extra-other-antivirus", other, null);
        Page("extra-update", new SetupWindow(null, "1.1.0", "1.0.0", []), "Cancel, Update");
        Page("extra-repair", new SetupWindow(null, "1.0.0", "1.0.0", []), "Cancel, Repair");
        Page("extra-older", new SetupWindow(null, "1.0.0", "1.1.0", []), "Close");
        Small("Uninstall", new UninstallWindow(3, 1), 760);
        Small("extra-uninstall-nothing", new UninstallWindow(0, 0), 760);
        Small("extra-uninstall-working", new UninstallWindow(0, 0, 1), 760);
        Small("extra-uninstall-done", new UninstallWindow(0, 0, 2, "You added an exception to your antivirus by hand. Remove it there: C:\\Program Files\\Theseus"), 760);
        Small("extra-key-help", new KeyHelpWindow(true), 760);
        Small("extra-license", new ReadWindow("GNU General Public License", "Everyone is permitted to copy"), 760);

        // Through every page with the buttons, the way a person goes. Without a package, nothing is ever installed.
        var walk = Setup();
        Press(walk, "Next");
        Press(walk, "I agree");
        That("the third page is Keys, and it waits for a key", walk.At == Step.Keys);
        Press(walk, "Next");
        That("Next does nothing without a key", walk.At == Step.Keys);
        walk.Pretend(KeyState.Works, "0123", 0);
        Press(walk, "Next");
        That("then come the options", walk.At == Step.Options);
        Press(walk, "Next");
        That("and the antivirus exception", walk.At == Step.Antivirus);
        Press(walk, "Back");
        Press(walk, "Back");
        Press(walk, "Back");
        Press(walk, "Back");
        That("Back goes all the way back", walk.At == Step.Welcome);
        foreach (string problem in Problems)
        {
            Console.WriteLine("FAIL  " + problem);
        }

        Console.WriteLine($"{_checks - Problems.Count} passed, {Problems.Count} failed");
        return Problems.Count == 0 ? 0 : 1;
    }

    private static SetupWindow Setup(IReadOnlyList<string>? others = null) => new(null, "1.0.0", null, others ?? []);

    private static void That(string what, bool ok)
    {
        _checks++;
        if (!ok)
        {
            Problems.Add(what);
        }
    }

    private static void Press(Window window, string name)
    {
        var button = All(window).OfType<PixelButton>().FirstOrDefault(b => AutomationProperties.GetName(b) == name);
        That($"there's a button {name}", button is not null);
        if (button is { IsEnabled: true })
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
    }

    // Everything in it, without showing it.
    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            foreach (var below in All(child))
            {
                yield return below;
            }
        }
    }

    private static void Page(string name, Window window, string? buttons)
    {
        var what = (FrameworkElement)window.Content;
        what.LayoutTransform = Transform.Identity;
        if (buttons is not null)
        {
            string want = string.Join(", ", buttons.Split([", "], StringSplitOptions.None).OrderBy(n => n));
            That($"{name} has the buttons {want}", All(what).OfType<PixelButton>().Select(b => AutomationProperties.GetName(b)).Intersect(buttons.Split([", "], StringSplitOptions.None)).Count() == buttons.Split(',').Length);
        }

        window.Content = null;
        Save(name, what, 960, 680);
    }

    private static void Small(string name, SmallWindow window, double width)
    {
        var what = (FrameworkElement)((ScrollViewer)window.Content).Content;
        ((ScrollViewer)window.Content).Content = null;
        what.Margin = new Thickness(0);
        var around = new Border { Padding = new Thickness(60, 50, 60, 50), Child = what };
        around.Measure(new Size(width, double.PositiveInfinity));
        Save(name, around, width, around.DesiredSize.Height);
    }

    private static void Save(string name, FrameworkElement what, double width, double height)
    {
        what.Measure(new Size(width, height));
        That($"{name} fits", what.DesiredSize.Height <= height + 0.5);
        what.Arrange(new Rect(0, 0, width, height));
        what.UpdateLayout();
        foreach (var text in Visuals(what).OfType<TextBlock>().Where(t => t.ActualWidth > 0))
        {
            var parent = VisualTreeHelper.GetParent(text) as FrameworkElement;
            That($"{name}: “{text.Text}” is cut off", parent is null || text.DesiredSize.Height <= text.ActualHeight + text.Margin.Top + text.Margin.Bottom + 1.5);
        }

        foreach (var button in Visuals(what).OfType<ButtonBase>())
        {
            That($"{name}: something without a name", AutomationProperties.GetName(button).Length > 0 || button.TemplatedParent is not null);
        }

        var picture = new RenderTargetBitmap((int)width, (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        var behind = new DrawingVisual();
        using (var to = behind.RenderOpen())
        {
            to.DrawRectangle(Look.Back, null, new Rect(0, 0, width, height));
        }

        picture.Render(behind);
        picture.Render(what);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(_folder, name + ".png"));
        png.Save(file);
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (var below in Visuals(VisualTreeHelper.GetChild(root, i)))
            {
                yield return below;
            }
        }
    }
}
