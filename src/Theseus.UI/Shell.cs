using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Theseus.Core.Guarding;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.UI.Kit;

namespace Theseus.UI;

/// <summary>What pages, notifications and small windows share: the service, the settings, and a way to get around.</summary>
internal sealed class Shell(IBrain brain)
{
    public IBrain Brain => brain;
    public AppSettings Settings { get; private set; } = new();
    public StatusAnswer Status { get; private set; } = new();

    /// <summary>Opens a page in the main window. The second text says what to show there, such as a mod's fingerprint.</summary>
    public Action<string, string> Open { get; set; } = (_, _) => { };

    /// <summary>Opens a small window on top of whatever is there.</summary>
    public Action<SmallWindow> Show { get; set; } = w => w.ShowDialog();

    /// <summary>Opens a page in the user's browser. Only real web pages: an address that came from a website can never start a program.</summary>
    public Action<string> Browse { get; set; } = address =>
    {
        try
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps)
            {
                Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // There's no browser on this PC.
        }
    };

    /// <summary>The colors, the font or the text size changed, so everything has to be drawn again.</summary>
    public event Action? LookChanged;

    /// <summary>Something may look different now.</summary>
    public event Action? Changed;

    public const string RatScanner = "https://ratscanner.org/", GitHub = "https://github.com/SergeantGriff/Theseus";

    public static string VirusTotal(string sha256) => "https://www.virustotal.com/gui/file/" + sha256;

    public static string OnModrinth(string name) => "https://modrinth.com/mods?q=" + Uri.EscapeDataString(Path.GetFileNameWithoutExtension(name));

    public async Task Refresh()
    {
        if (!brain.Connected)
        {
            return;
        }

        var settings = await brain.Ask<AppSettings>(Commands.Settings) ?? new AppSettings();
        Status = await brain.Ask<StatusAnswer>(Commands.Status) ?? new StatusAnswer();
        Use(settings);
    }

    private void Use(AppSettings settings)
    {
        bool looks = Looks(settings) != Looks(Settings);
        Settings = settings;
        if (looks)
        {
            Look.Use(settings);
            LookChanged?.Invoke();
        }
    }

    private static string Looks(AppSettings s) => $"{s.LightTheme} {s.Color} {s.TextSize} {s.MainFont} {s.CountFont}";

    /// <summary>
    /// Asks the service to do something. When that doesn't work, the user hears why. Saying no to Windows is an answer too, and
    /// nothing is said about it.
    /// </summary>
    public async Task<T?> Do<T>(string what, object? data = null, int timeout = 20000)
    {
        try
        {
            var answer = await brain.Ask<T>(what, data, timeout);
            Changed?.Invoke();
            return answer;
        }
        catch (OperationCanceledException)
        {
            Changed?.Invoke();
            return default;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or JsonException)
        {
            Say("That didn't work", ex is TimeoutException ? "Theseus is busy right now. Try again in a moment." : ex.Message);
            return default;
        }
    }

    public async void Ask(string what, object? data = null) => await Do<object>(what, data);

    private readonly SemaphoreSlim _setting = new(1, 1);

    /// <summary>Changes a setting. One after the other, and always on top of what the service has now, so no change undoes another.</summary>
    public async void Set(Func<AppSettings, AppSettings> change)
    {
        await _setting.WaitAsync();
        try
        {
            if (await Do<AppSettings>(Commands.Settings) is { } before && await Do<AppSettings>(Commands.SetSettings, change(before)) is { } now)
            {
                Use(now);
                Changed?.Invoke();
            }
        }
        finally
        {
            _setting.Release();
        }
    }

    public void Say(string title, string text) => Show(new SmallWindow(title, Look.Accent, close => [Ui.Text(text, Look.Text, line: 27), Ui.Button("Close", close, gold: true)]));

    // ---- files

    /// <summary>Lets the user choose where a file goes, and saves it there. Null when they changed their mind.</summary>
    public string? SaveAs(string name, string text)
    {
        var ask = new SaveFileDialog { FileName = name, Filter = "Text file|*.txt", DefaultExt = ".txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
        if (ask.ShowDialog() != true)
        {
            return null;
        }

        try
        {
            File.WriteAllText(ask.FileName, text);
            return ask.FileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say("The file couldn't be saved", "Try another folder, like your desktop.");
            return null;
        }
    }

    /// <summary>Calls back on the window's own thread.</summary>
    public static void Later(Action what) => Dispatcher.CurrentDispatcher.BeginInvoke(what);

    public static string Sha(Notice notice) => notice.Mods.FirstOrDefault() ?? "";
}
