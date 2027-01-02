// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Program.cs.
// Changed: English, Theseus names, and its own windows.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using Theseus.Setup.Engine;
using Theseus.Setup.Pages;

namespace Theseus.Setup;

/// <summary>A window that ends with an answer for whoever started this program.</summary>
internal interface IResult
{
    int Result { get; }
}

internal static class Program
{
    public const int Ok = 0, HeldStay = 3, Cancelled = 1602, Failed = 1603, AlreadyRunning = 1618;
    private const uint Information = 0x40, Warning = 0x30;

    /// <summary>
    /// /quiet, /uninstall, /desktop, /exception for the antivirus exception, /update and /log FILE. /quarantine, /held and /backups, each with "keep" or "delete", say what
    /// an uninstall does with them. /stop and /ask are for the installer of a newer version.
    /// </summary>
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
            // The uninstall question comes first, and Windows asks when it's answered.
            return uninstall && !quiet ? Show(() => new UninstallWindow()) : RunAsAdministrator(args);
        }

        if (Has(args, "/ask"))
        {
            return ServiceOps.Answer(int.TryParse(args[args.Length - 1], out int seconds) ? Math.Max(1, Math.Min(seconds, 300)) : 20);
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

        using var one = OnlyOne(out bool another);
        return another ? Say(quiet, "Theseus Setup is already open.", Information, AlreadyRunning) : Run(quiet, uninstall, args, logPath);
    }

    // A file that only administrators can hold open. Any program could take a shared name, and then Theseus couldn't be updated
    // or removed any more. It's gone again when this program ends, also when it crashes.
    private static FileStream? OnlyOne(out bool another)
    {
        another = false;
        var rights = new FileSecurity();
        rights.SetAccessRuleProtection(true, false);
        foreach (var who in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
        {
            rights.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(who, null), FileSystemRights.FullControl, AccessControlType.Allow));
        }

        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Theseus Setup.lock");
            return new FileStream(file, FileMode.OpenOrCreate, FileSystemRights.FullControl, FileShare.None, 1, FileOptions.DeleteOnClose, rights);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            another = ex.HResult == unchecked((int)0x80070020); // somebody has it open
            return null;
        }
    }

    private static int Run(bool quiet, bool uninstall, string[] args, string? logPath)
    {
        var payload = Payload.OpenEmbedded();
        uninstall |= payload is null;
        if (uninstall && !WindowsIntegration.IsInstalled)
        {
            return Say(quiet, "Theseus isn't installed.", Information, Ok);
        }

        if (!quiet)
        {
            int code = Show(() => uninstall ? new UninstallWindow() : new SetupWindow(payload!, Version));
            if (RemoveFolder)
            {
                WindowsIntegration.RemoveOwnFolderAfterExit();
            }

            return code;
        }

        var log = new SetupLog();
        var engine = new SetupEngine(log);
        bool done = uninstall ? engine.Uninstall(UninstallOptions.From(args))
            : engine.Install(payload!, Version, new SetupOptions { Desktop = Has(args, "/desktop"), AntivirusException = Has(args, "/exception"), KeepSettings = WindowsIntegration.InstalledVersion is not null });
        if (!done || logPath is not null)
        {
            log.Save(logPath);
        }

        if (done && engine.RunsFromInside)
        {
            WindowsIntegration.RemoveOwnFolderAfterExit(); // the very last thing
        }

        return !done ? Failed : engine.Left.Length > 0 ? HeldStay : Ok;
    }

    /// <summary>The uninstall window did everything itself, and only its own file is left.</summary>
    public static bool RemoveFolder { get; set; }

    public static string Version => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    // The application has to be there before the window: the fonts and pictures inside this program can't be found without it.
    private static int Show(Func<Window> make)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = make();
        app.Run(window);
        return window is IResult { Result: var code } ? code : Cancelled;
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

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static int RunAsAdministrator(string[] args)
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
