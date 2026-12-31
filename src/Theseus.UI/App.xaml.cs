using System.IO;
using System.Windows;
using Theseus.Core.Talk;

namespace Theseus.UI;

/// <summary>
/// The program on the user's desktop. It stays by the clock the whole time, and shows its window when it's asked to. Closing
/// the window never stops Theseus. The tray icon itself comes in stage 7.
/// </summary>
public partial class App : Application
{
    private readonly PipeClient _service = new(Path.Combine(AppContext.BaseDirectory, "Theseus.Service.exe")) { AskWindows = Program.AskWindows };
    private readonly EventWaitHandle _show;
    private readonly bool _hidden;
    private MainWindow? _window;

    public App(EventWaitHandle show, bool hidden)
    {
        _show = show;
        _hidden = hidden;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        InitializeComponent();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _service.Start();
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        if (!_hidden)
        {
            ShowWindow();
        }
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_service);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _service.Dispose();
        base.OnExit(e);
    }
}
