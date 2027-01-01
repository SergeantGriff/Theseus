using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Pages;
using Page = Theseus.UI.Pages.Page;

namespace Theseus.UI;

/// <summary>The menu on the left and one page next to it.</summary>
internal sealed class MainWindow : Window
{
    private static readonly (string Name, string Group)[] Menu =
        [("Dashboard", ""), ("Scan", "Security"), ("Protection", ""), ("Mods", "Your game"), ("Backups", ""), ("History", ""), ("Performance", "Theseus"), ("Settings", "")];

    private readonly Shell _shell;
    private readonly Dictionary<string, Page> _pages;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly ContentControl _place = new() { Focusable = false };
    private readonly ContentControl _menu = new() { Focusable = false };
    private string _name = "Dashboard";
    private bool _busy, _again;

    public MainWindow(Shell shell)
    {
        _shell = shell;
        Title = "Theseus";
        Icon = new BitmapImage(new Uri("pack://application:,,,/Theseus;component/Assets/Theseus.ico"));
        var room = SystemParameters.WorkArea;
        (Width, Height) = (Math.Min(1376, room.Width), Math.Min(1039, room.Height));
        (MinWidth, MinHeight) = (Math.Min(980, room.Width), Math.Min(600, room.Height));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        _pages = new Dictionary<string, Page>
        {
            ["Dashboard"] = new DashboardPage(shell), ["Scan"] = new ScanPage(shell), ["Protection"] = new ProtectionPage(shell), ["Mods"] = new ModsPage(shell), ["Backups"] = new BackupsPage(shell),
            ["History"] = new HistoryPage(shell), ["Performance"] = new PerformancePage(shell), ["Settings"] = new SettingsPage(shell), ["Built from"] = new BuiltFromPage(shell)
        };
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = _name == "Scan" && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (_name == "Scan" && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                ((ScanPage)_pages["Scan"]).ScanThese(files);
            }
        };
        _shell.Changed += Update;
        _shell.LookChanged += Redraw;
        _shell.Brain.ConnectionChanged += Connected;
        _shell.Brain.Heard += Heard;
        _clock.Tick += (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                Update();
            }
        };
        Closed += (_, _) =>
        {
            _clock.Stop();
            _shell.Changed -= Update;
            _shell.LookChanged -= Redraw;
            _shell.Brain.ConnectionChanged -= Connected;
            _shell.Brain.Heard -= Heard;
        };
        SourceInitialized += (_, _) => DarkTitle();
        Redraw();
        _clock.Start();
        Update();
    }

    public void Go(string page, string what)
    {
        _name = _pages.ContainsKey(page) ? page : "Dashboard";
        _pages[_name].Choose(what);
        _place.Content = null;
        DrawMenu();
        Update();
    }

    private void Connected(bool _) => Dispatcher.BeginInvoke(Update);

    private void Heard(string what, JsonElement? data) => Dispatcher.BeginInvoke(Update);

    // Everything that can change is asked for again, and the page is only drawn again when the answer is different.
    private async void Update()
    {
        if (_busy)
        {
            _again = true;
            return;
        }

        _busy = true;
        do
        {
            _again = false;
            var page = _pages[_name];
            try
            {
                if (_shell.Brain.Connected)
                {
                    int inQuarantine = _shell.Status.InQuarantine;
                    await _shell.Refresh();
                    if (inQuarantine != _shell.Status.InQuarantine)
                    {
                        DrawMenu();
                    }

                    if (await page.Load() || _place.Content != page.View)
                    {
                        page.Draw();
                    }
                }
                else
                {
                    page.DrawLost();
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException or JsonException)
            {
                page.DrawLost();
            }

            if (page == _pages[_name] && _place.Content != page.View)
            {
                _place.Content = page.View;
            }
        }
        while (_again);
        _busy = false;
    }

    private void Redraw()
    {
        Background = Look.Back;
        foreach (var page in _pages.Values)
        {
            page.Forget();
        }

        _place.Content = null;
        Content = new Fit { Least = 1240, Child = Ui.Columns(0, true, (new GridLength(284), _menu), (new GridLength(1, GridUnitType.Star), _place)) };
        DrawMenu();
        DarkTitle();
        _again = true;
    }

    private void DrawMenu()
    {
        var all = new StackPanel { Margin = new Thickness(14, 22, 14, 22) };
        var name = Ui.Text("Theseus", Look.Title);
        name.FontSize = 27; // it belongs to the picture
        var top = Ui.Row(22, Ui.Picture("hero.png", 90, 137, sharp: false), name);
        top.Margin = new Thickness(2, 0, 2, 22);
        all.Children.Add(top);
        foreach (var (page, group) in Menu)
        {
            if (group.Length > 0)
            {
                var head = Ui.Text(group, Look.Faint, 16);
                head.Margin = new Thickness(14, 14, 14, 8);
                all.Children.Add(head);
            }

            bool here = page == _name || (page == "Settings" && _name == "Built from");
            var badge = page == "Mods" && _shell.Status.InQuarantine > 0
                ? new Border { Background = Look.Red, MinWidth = 26, Height = 26, Child = new TextBlock(Ui.Count(_shell.Status.InQuarantine, System.Windows.Media.Brushes.White)) { FontSize = Look.Size(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) } } : null;
            var button = Ui.RowButton(badge is null ? page : $"{page}, {_shell.Status.InQuarantine} in Quarantine", Ui.Row(8, Ui.Grow(Ui.Text(page, here ? Look.OnAccent : Look.Text)), badge), Ui.Pad(14, 0), here, () => Go(page, ""));
            button.Fill = here ? Look.Accent : System.Windows.Media.Brushes.Transparent;
            button.Height = 44;
            button.Margin = new Thickness(0, 0, 0, 4);
            all.Children.Add(button);
        }

        AutomationProperties.SetName(all, "Pages");
        KeyboardNavigation.SetDirectionalNavigation(all, KeyboardNavigationMode.Contained);
        _menu.Content = new Border { Background = Look.Side, Child = Ui.Scroll(all) };
    }

    private void DarkTitle()
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            int dark = Look.IsLight ? 0 : 1;
            _ = DwmSetWindowAttribute(source.Handle, 20, ref dark, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
}
