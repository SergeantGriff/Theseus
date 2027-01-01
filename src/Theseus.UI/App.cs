using System.Windows;
using System.Windows.Threading;
using Theseus.UI.Kit;
using Theseus.UI.Notices;

namespace Theseus.UI;

/// <summary>
/// The program on the user's desktop: the shield by the clock, the notifications, and the window when it's asked for. Closing
/// the window never stops Theseus.
/// </summary>
internal sealed class App : Application
{
    private readonly Brain _brain = new();
    private readonly EventWaitHandle _show;
    private readonly bool _hidden;
    private readonly Shell _shell;
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromSeconds(5) };
    private NoticeCenter? _notices;
    private TrayIcon? _tray;
    private MainWindow? _window;

    public App(EventWaitHandle show, bool hidden)
    {
        _show = show;
        _hidden = hidden;
        _shell = new Shell(_brain) { Open = Open, Show = ShowSmall };
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(() => Open("", "")), null, Timeout.Infinite, executeOnlyOnce: false);

        // The colors and the font come from the service, so the first picture is already right when it answers quickly.
        for (int i = 0; i < 30 && !_brain.Connected; i++)
        {
            await Task.Delay(50);
        }

        await Refresh();
        _tray = new TrayIcon(_shell, () => _window?.Close());
        _notices = new NoticeCenter(_shell);
        if (!_hidden)
        {
            Open("", "");
        }

        _look.Tick += async (_, _) => await Refresh();
        _look.Start();
    }

    private async Task Refresh()
    {
        try
        {
            await _shell.Refresh();
            _tray?.Update();
        }
        catch (Exception ex) when (ex is System.IO.IOException or TimeoutException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException)
        {
            // The service is starting again.
        }
    }

    private void Open(string page, string what)
    {
        if (_window is null)
        {
            _window = new MainWindow(_shell);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }

        if (page.Length > 0)
        {
            _window.Go(page, what);
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    private void ShowSmall(SmallWindow small)
    {
        var owner = Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is SmallWindow or Theseus.UI.MainWindow) ?? _window;
        if (owner is { IsVisible: true })
        {
            small.Owner = owner;
        }
        else
        {
            small.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            small.Topmost = true;
        }

        small.ShowDialog();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _notices?.Dispose();
        _brain.Dispose();
        base.OnExit(e);
    }
}
