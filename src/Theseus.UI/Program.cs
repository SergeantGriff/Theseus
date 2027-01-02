using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Theseus.Core.Games;
using Theseus.Core.Talk;
using Theseus.Core.Windows;

namespace Theseus.UI;

internal static class Program
{
    // Theseus.exe                     shows the window, also when it's already running
    // Theseus.exe --tray              starts without a window
    // Theseus.exe --approve NUMBER    after Windows asked the user: tells the service that they said yes to that window
    // Theseus.exe --close-game NUMBER clicks the X of a game, for the service, which can't reach the desktop
    [STAThread]
    public static int Main(string[] args)
    {
        Programs.CloseOffWindow();
        if (args is ["--close-game", var game] && int.TryParse(game, out int number))
        {
            return WindowsPrograms.AskWindowsToClose(number) ? 0 : 1;
        }

        if (args is ["--approve", var window] && int.TryParse(window, out number))
        {
            return Approve(number).GetAwaiter().GetResult();
        }

        bool hidden = args is ["--tray"];
        try
        {
            return Show(hidden);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException && hidden && AnotherOne())
        {
            return 0; // the shield is there already, started as administrator, and this one may not talk to it
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // Another program took Theseus's names, so that its window and its warnings stay away. It does without them. That
            // can mean two shields by the clock, which is better than none.
            using var own = new EventWaitHandle(false, EventResetMode.AutoReset);
            return new App(own, hidden).Run();
        }
    }

    // Whether the real Theseus is running for this user already. Only its name doesn't prove that.
    private static bool AnotherOne()
    {
        using var me = Process.GetCurrentProcess();
        bool found = false;
        foreach (var other in Process.GetProcessesByName(me.ProcessName))
        {
            using (other)
            {
                try
                {
                    found |= other.Id != me.Id && other.SessionId == me.SessionId && string.Equals(Programs.PathOf(other.Id), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
                }
                catch (InvalidOperationException)
                {
                    // It ended just now.
                }
            }
        }

        return found;
    }

    private static int Show(bool hidden)
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Theseus.Show");
        using var one = new Mutex(false, @"Local\Theseus.Window");
        try
        {
            if (!one.WaitOne(0) && AnotherOne())
            {
                if (!hidden)
                {
                    show.Set();
                }

                return 0;
            }
        }
        catch (AbandonedMutexException)
        {
            // The last one was ended the hard way. This one has its place now.
        }

        return new App(show, hidden).Run();
    }

    /// <summary>
    /// Windows asks the user, on a screen where no program can click for them. Then this program starts once more, with
    /// administrator rights, only to pass the answer on. The idea is Rempart's (ConsentMode).
    /// </summary>
    public static Task<bool> AskWindows() => Task.Run(() =>
    {
        try
        {
            using var asked = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--approve " + Environment.ProcessId) { UseShellExecute = true, Verb = "runas" });
            return asked is not null && asked.WaitForExit(120_000) && asked.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false; // the user said no
        }
    });

    private static async Task<int> Approve(int window)
    {
        using var service = new PipeClient(Path.Combine(AppContext.BaseDirectory, "Theseus.Service.exe"));
        service.Start();
        for (int i = 0; i < 80 && !service.Connected; i++)
        {
            await Task.Delay(100);
        }

        try
        {
            return service.Connected && await service.Ask<bool>(Commands.Approve, new Approval(window)) ? 0 : 2;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            return 2;
        }
    }
}
