using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Theseus.Core.Guarding;
using Theseus.Core.Talk;
using Theseus.UI.Kit;

namespace Theseus.UI.Notices;

/// <summary>
/// The notifications at the bottom right. One mod has one, which changes instead of a second one coming, and there are never
/// more than three. The idea is Rempart's NotificationCenter.
/// </summary>
internal sealed class NoticeCenter : IDisposable
{
    private const int Most = 3;
    private const double Gap = 12, Edge = 18;

    private sealed class Shown(Window window, News news)
    {
        public Window Window => window;
        public News News { get; set; } = news;
        public bool Details { get; set; }
        public bool Mild { get; set; }
        public double Left { get; set; }
        public FrameworkElement? Body { get; set; }
    }

    private readonly Shell _shell;
    private readonly Dictionary<string, Shown> _shown = [];
    private readonly HashSet<string> _closed = [];
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _sounded;
    private bool _busy, _again;

    public NoticeCenter(Shell shell)
    {
        _shell = shell;
        _shell.Brain.Heard += Heard;
        _shell.Brain.ConnectionChanged += Connected;
        _shell.LookChanged += Redraw;
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        Update();
    }

    private void Heard(string what, JsonElement? data) => _clock.Dispatcher.BeginInvoke(Update);

    private void Connected(bool _) => _clock.Dispatcher.BeginInvoke(Update);

    private static string Id(Notice n) => $"{n.Key} {n.Kind} {n.When.Ticks}";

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
            try
            {
                if (_shell.Brain.Connected)
                {
                    await _shell.Refresh();
                    await Sync(await _shell.Brain.Ask<Notice[]>(Commands.Notices) ?? []);
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException or JsonException)
            {
                // The service is starting again. The next message from it brings everything back.
            }
        }
        while (_again);
        _busy = false;
    }

    private async Task Sync(Notice[] open)
    {
        foreach (string gone in _shown.Keys.Where(k => !open.Any(n => n.Key == k)).ToList())
        {
            Remove(gone);
        }

        // Serious ones first, then the ones that are already there, then the newest.
        var all = open.Where(n => !_closed.Contains(Id(n)) && Wanted(n)).OrderByDescending(n => Weight(n.Kind)).ThenByDescending(n => _shown.ContainsKey(n.Key)).ThenByDescending(n => n.When).ToList();
        foreach (var notice in all)
        {
            if (_shown.TryGetValue(notice.Key, out var there))
            {
                if (Id(there.News.Notice) != Id(notice))
                {
                    there.News = await Read(notice);
                    there.Left = _shell.Settings.MildTimer;
                    Draw(there);
                }

                continue;
            }

            if (_shown.Count >= Most)
            {
                // A more serious one takes the place of a less serious one, which comes back later. Never one that's being used.
                var least = all.LastOrDefault(n => _shown.TryGetValue(n.Key, out var s) && !s.Window.IsMouseOver && !s.Window.IsKeyboardFocusWithin);
                if (least is null || Weight(least.Kind) >= Weight(notice.Kind))
                {
                    break;
                }

                Remove(least.Key);
            }

            var news = await Read(notice);
            var card = Cards.Make(_shell, news, false, () => { }, () => { });
            if (card is null || (card.Mild && IsFullScreen()))
            {
                continue; // a mild one waits until the game doesn't fill the screen any more
            }

            Add(news);
        }

        Stack();
    }

    private bool Wanted(Notice n) => n.Kind switch { NoticeKind.ModUpdates => _shell.Settings.TellModUpdates, NoticeKind.TheseusUpdates or NoticeKind.TheseusUpdated => _shell.Settings.TellTheseusUpdates, _ => true };

    private static int Weight(NoticeKind kind) => kind switch { NoticeKind.DangerousRan => 6, NoticeKind.DangerousBlocked or NoticeKind.DangerousFound => 5, NoticeKind.MinecraftStopped => 4, NoticeKind.FakeSite or NoticeKind.TurnedOff or NoticeKind.Changed => 3, NoticeKind.SuspiciousHeld or NoticeKind.CannotScan or NoticeKind.NewAbility => 2, _ => 1 };

    private async Task<News> Read(Notice notice)
    {
        var mods = new List<ModView>();
        foreach (string sha256 in notice.Mods.Take(5))
        {
            if (await _shell.Brain.Ask<ModView>(Commands.Mod, new ModChoice(sha256)) is { } mod)
            {
                mods.Add(mod);
            }
        }

        return new News(notice, mods, notice.Kind == NoticeKind.MinecraftStopped ? await _shell.Brain.Ask<WaitView>(Commands.Waiting, new GameChoice(notice.Folder)) : null);
    }

    private void Add(News news)
    {
        var window = new Window
        {
            Title = "Theseus notification", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false,
            SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0
        };
        window.SourceInitialized += (_, _) =>
        {
            // It never takes the keyboard away from the game, and it isn't in the list of open windows.
            var handle = new WindowInteropHelper(window).Handle;
            _ = SetWindowLongW(handle, -20, GetWindowLongW(handle, -20) | 0x80);
        };
        window.SizeChanged += (_, _) => Stack();
        var shown = new Shown(window, news) { Left = _shell.Settings.MildTimer };
        _shown[news.Notice.Key] = shown;
        Draw(shown);
        window.Show();
        if (news.Notice.Kind is NoticeKind.DangerousBlocked or NoticeKind.DangerousRan && _shell.Settings.Sound && DateTime.UtcNow - _sounded > TimeSpan.FromSeconds(3))
        {
            _sounded = DateTime.UtcNow;
            SystemSounds.Exclamation.Play();
        }
    }

    private void Draw(Shown shown)
    {
        string key = shown.News.Notice.Key;
        var card = Cards.Make(_shell, shown.News, shown.Details, () =>
        {
            shown.Details = !shown.Details;
            Draw(shown);
        }, () => Close(key));
        if (card is null)
        {
            return;
        }

        shown.Mild = card.Mild;
        shown.Body = Frame(card);
        shown.Body.Margin = new Thickness(Edge, Edge, Edge, Edge + 4);
        shown.Body.Effect = SmallWindow.Shadow();
        var view = Ui.Scroll(shown.Body);
        view.MaxHeight = SystemParameters.WorkArea.Height;
        shown.Window.Content = view;
        AutomationProperties.SetName(shown.Window, card.Title);
    }

    public static FrameworkElement Frame(Card card)
    {
        var body = card.Small
            ? new PixelBox { Background = Look.Pop, Step = 8, Bar = card.Bar, Padding = new Thickness(26, 26, 26, 24), Width = 470, Child = Ui.Col(14, [Ui.Row(12, Ui.Shield(28), Ui.Grow(Ui.Text(card.Title, Look.Title))), .. card.Inside]) }
            : new PixelBox { Background = Look.Pop, Step = 8, Bar = card.Bar, Padding = new Thickness(26, 28, 26, 26), Width = 560, Child = Ui.Col(18, [Ui.Row(16, Ui.Shield(48), Ui.Grow(Ui.H2(card.Title))), .. card.Inside]) };
        AutomationProperties.SetLiveSetting(body, AutomationLiveSetting.Polite);
        return body;
    }

    private void Close(string key)
    {
        if (_shown.TryGetValue(key, out var shown))
        {
            _closed.Add(Id(shown.News.Notice));
            Remove(key);
            Forget(key);
            Update(); // there may be another one waiting for its place
        }
    }

    private async void Forget(string key)
    {
        try
        {
            _ = await _shell.Brain.Ask<object>(Commands.CloseNotice, new NoticeChoice(key));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException or JsonException)
        {
            // The service is starting again. This one stays closed here anyway.
        }
    }

    private void Remove(string key)
    {
        if (_shown.Remove(key, out var shown))
        {
            shown.Window.Close();
            Stack();
        }
    }

    // The newest is at the bottom, close to the clock. On a small screen, the less serious ones wait until there's room.
    private void Stack()
    {
        var room = SystemParameters.WorkArea;
        double left = room.Height;
        var fits = new HashSet<Shown>();
        foreach (var shown in _shown.Values.OrderByDescending(s => Weight(s.News.Notice.Kind)))
        {
            double needs = shown.Window.ActualHeight - (Edge * 2) + Gap;
            if (fits.Count == 0 || needs <= left - Edge)
            {
                fits.Add(shown);
                left -= needs;
            }
        }

        double bottom = room.Bottom;
        foreach (var shown in _shown.Values.Reverse())
        {
            shown.Window.Visibility = fits.Contains(shown) ? Visibility.Visible : Visibility.Hidden;
            if (fits.Contains(shown))
            {
                shown.Window.Left = room.Right - shown.Window.ActualWidth;
                shown.Window.Top = Math.Max(room.Top, bottom - shown.Window.ActualHeight);
                bottom -= shown.Window.ActualHeight - (Edge * 2) + Gap;
            }
        }
    }

    private async void Tick()
    {
        if (_ticking)
        {
            return; // the service is still answering the last one, and no second counts twice
        }

        _ticking = true;
        await TickOnce();
        _ticking = false;
    }

    private async Task TickOnce()
    {
        // While the mouse is on one of them, its time stands still and nothing on it changes.
        bool away = _shown.Values.Any(s => s.Mild) && IsFullScreen();
        foreach (var (key, shown) in _shown.ToList())
        {
            if (shown.Mild && away)
            {
                Remove(key); // the user started a game. It comes back when they can see it.
                continue;
            }

            if (shown.Window.IsMouseOver || shown.Window.IsKeyboardFocusWithin || !shown.Window.IsVisible)
            {
                continue;
            }

            if (shown.Mild && _shell.Settings.MildTimer > 0 && !shown.Details && --shown.Left <= 0)
            {
                Close(key);
            }
            else if (shown.News.Notice.Kind == NoticeKind.MinecraftStopped && _shell.Brain.Connected && !_busy)
            {
                try
                {
                    shown.News = shown.News with { Wait = await _shell.Brain.Ask<WaitView>(Commands.Waiting, new GameChoice(shown.News.Notice.Folder)) };
                    Draw(shown);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException or JsonException)
                {
                    // Tried again in a second.
                }
            }
        }

        if (++_ticks % 15 == 0)
        {
            Update(); // for the ones that waited for a game to leave the full screen
        }
    }

    private int _ticks;
    private bool _ticking;

    private void Redraw()
    {
        foreach (var shown in _shown.Values)
        {
            Draw(shown);
        }
    }

    // A game or a film fills the screen, or Windows is set to be quiet for a presentation.
    private static bool IsFullScreen() => SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;

    public void Dispose()
    {
        _clock.Stop();
        _shell.Brain.Heard -= Heard;
        _shell.Brain.ConnectionChanged -= Connected;
        _shell.LookChanged -= Redraw;
        foreach (string key in _shown.Keys.ToList())
        {
            Remove(key);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr window, int what);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(IntPtr window, int what, int value);
}
