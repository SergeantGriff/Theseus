// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Program.cs.
// Changed: English, Theseus names, and plain message boxes until the installer pages are built in stage 8.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using Theseus.Setup.Engine;

namespace Theseus.Setup;

internal static class Program
{
    private const int Ok = 0, Cancelled = 1602, Failed = 1603, AlreadyRunning = 1618;
    private const uint Information = 0x40, Warning = 0x30, YesNo = 0x4, SecondButton = 0x100;

    /// <summary>/quiet, /uninstall, /desktop and /log FILE. /stop is for the installer of a newer version.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        bool quiet = Has(args, "/quiet"), uninstall = Has(args, "/uninstall");
        int at = Array.FindIndex(args, a => a.Equals("/log", StringComparison.OrdinalIgnoreCase));
        string? logPath = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;

        if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Version.Major < 10)
        {
            return Say(quiet, "Theseus needs 64-bit Windows 10 or 11.", Warning, Failed);
        }

        if (!IsAdministrator())
        {
            return RunAsAdministrator(args);
        }

        if (Has(args, "/stop"))
        {
            // The newer installer isn't in the Theseus folder, so Theseus doesn't listen to it. It does to this copy.
            var stopLog = new SetupLog();
            bool stopping = ServiceOps.AskToStop(stopLog);
            if (logPath is not null)
            {
                stopLog.Save(logPath);
            }

            return stopping ? Ok : Failed;
        }

        using var one = new Mutex(false, @"Global\TheseusSetup");
        try
        {
            if (!one.WaitOne(0))
            {
                return Say(quiet, "Theseus Setup is already open.", Information, AlreadyRunning);
            }
        }
        catch (AbandonedMutexException)
        {
            // The last one crashed. This one has its place now.
        }

        try
        {
            return Run(quiet, uninstall, Has(args, "/desktop"), logPath);
        }
        finally
        {
            one.ReleaseMutex();
        }
    }

    private static int Run(bool quiet, bool uninstall, bool desktop, string? logPath)
    {
        var log = new SetupLog();
        var engine = new SetupEngine(log);
        var payload = Payload.OpenEmbedded();
        bool done;
        if (uninstall || payload is null)
        {
            if (!WindowsIntegration.IsInstalled)
            {
                return Say(quiet, "Theseus isn't installed.", Information, Ok);
            }

            if (!quiet && Native.MessageBoxW(IntPtr.Zero, "Uninstall Theseus?", "Theseus", YesNo | Information | SecondButton) != 6)
            {
                return Cancelled;
            }

            done = engine.Uninstall();
        }
        else
        {
            if (!quiet && Native.MessageBoxW(IntPtr.Zero,
                    "Theseus is unfinished. This is only for testing. It scans mods and moves dangerous ones to Quarantine, but it has no pages yet.\n\nInstall it?",
                    "Theseus", YesNo | Information | SecondButton) != 6)
            {
                return Cancelled;
            }

            string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            done = engine.Install(payload, version, desktop);
        }

        string? saved = done && logPath is null ? null : log.Save(logPath);
        int code = done
            ? Say(quiet, uninstall || payload is null ? "Theseus was removed." : "Theseus was installed. Its test window is in the Start menu.", Information, Ok)
            : Say(quiet, "That didn't work." + (saved is null ? "" : " What happened is in " + saved), Warning, Failed);
        if (done && engine.RunsFromInside)
        {
            WindowsIntegration.RemoveOwnFolderAfterExit(); // the very last thing, after any message is closed
        }

        return code;
    }

    private static bool Has(string[] args, string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static int Say(bool quiet, string text, uint icon, int code)
    {
        if (!quiet)
        {
            Native.MessageBoxW(IntPtr.Zero, text, "Theseus", icon);
        }

        return code;
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int RunAsAdministrator(string[] args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "") + "\"")),
                UseShellExecute = true,
                Verb = "runas"
            });
            process!.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return Cancelled; // Windows asked, and the answer was no
        }
    }
}
