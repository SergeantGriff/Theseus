// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Engine/SetupEngine.cs.
// Changed: English, Theseus names, two services, and Windows Settings keeps its Uninstall button until the files are really
// gone.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace Theseus.Setup.Engine;

/// <summary>Installs and removes Theseus. If any step of an install fails, the PC goes back to the way it was.</summary>
internal sealed class SetupEngine
{
    private readonly SetupLog _log;

    public SetupEngine(SetupLog log) => _log = log;

    /// <summary>True when the uninstaller is the last file left in the Theseus folder, because it's still running.</summary>
    public bool RunsFromInside { get; private set; }

    /// <summary>How far an install is: 0 copying, 1 verifying, 2 setting up protection, 3 starting, 4 testing and 5 done.</summary>
    public Action<int>? Progress { get; set; }

    /// <summary>The user pressed Cancel. The install stops before its next step, and everything is put back.</summary>
    public bool Cancelled { get; set; }

    public bool Install(Payload payload, string version, SetupOptions options)
    {
        void At(int progress)
        {
            if (Cancelled)
            {
                throw new OperationCanceledException("It was cancelled.");
            }

            Progress?.Invoke(progress);
        }

        bool exception = false, desktop = options.Desktop || (options.KeepSettings && File.Exists(WindowsIntegration.DesktopShortcut));
        string dir = WindowsIntegration.InstallDir, backup = WindowsIntegration.BackupDir;
        bool touched = false, backedUp = false, copying = false, integrating = false, hadServices = ServiceOps.Exist;
        string step = "verifying the package";
        try
        {
            if (!payload.Verify())
            {
                throw new InvalidDataException("This installer is damaged. Nothing was changed.");
            }

            if (IsOlder(version, WindowsIntegration.InstalledVersion))
            {
                throw new InvalidOperationException($"Theseus {WindowsIntegration.InstalledVersion} is installed, and this is the older {version}. Nothing was changed.");
            }

            At(0);
            step = "looking for an interrupted install";
            touched = true;
            RecoverInterrupted();

            step = "stopping Theseus";
            ServiceOps.Stop(dir, _log);
            WindowsIntegration.CloseProgramsUnder(dir, _log);

            step = "keeping the old version";
            if (Directory.Exists(dir))
            {
                Move(dir, backup);
                backedUp = true;
            }

            if (options.AntivirusException && !Antivirus.Has(dir))
            {
                step = "adding the antivirus exception";
                exception = Antivirus.Add(dir, _log); // without it, Theseus still gets installed
            }

            step = "copying Theseus";
            copying = true;
            long size = payload.ExtractTo(dir);
            At(1);
            step = "verifying every file";
            if (payload.FirstWrong(dir) is { } wrong)
            {
                throw new InvalidDataException("This file isn't the one from the installer: " + wrong);
            }

            At(2);

            step = "adding Theseus to Windows";
            integrating = true;
            WindowsIntegration.SetShortcut(WindowsIntegration.StartMenuShortcut, true);
            WindowsIntegration.SetShortcut(WindowsIntegration.DesktopShortcut, desktop);
            WindowsIntegration.WriteUninstallEntry(version, size);

            if (exception || options.ExceptionByHand)
            {
                Antivirus.Remember(byTheseus: exception);
            }

            step = "setting up protection";
            ServiceOps.Create(dir, _log);
            At(3);
            step = "starting Theseus";
            ServiceOps.Start(_log);
            if (!options.KeepSettings)
            {
                step = "saving what you chose";
                if (ServiceOps.Ask(dir, Questions.Setup, options.Json, _log, 20)?.Contains("\"ok\":true") != true)
                {
                    throw new InvalidOperationException("Theseus didn't take the choices.");
                }
            }

            At(4);
            step = "testing it with a harmless fake mod";
            string? test = ServiceOps.Ask(dir, Questions.SelfTest, null, _log, 120);
            if (test is null || !test.Contains("\"worked\":true") || test.Contains("\"worked\":false"))
            {
                throw new InvalidOperationException("The test didn't pass: " + test);
            }

            At(5);
            step = "finishing";
            if (backedUp)
            {
                Move(backup, WindowsIntegration.OldDir); // from here on the new version counts, even after a power cut
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Stopped while {step}", ex);
            if (touched)
            {
                Undo(backedUp, copying, integrating, hadServices);
            }

            if (exception)
            {
                Attempt("the antivirus exception", () => Antivirus.Remove(dir, _log));
            }

            return false;
        }

        if (WindowsIntegration.DeleteDirectory(WindowsIntegration.OldDir).Count > 0)
        {
            _log.Warn("The old version's folder couldn't be removed yet. The next install or uninstall removes it.");
        }

        _log.Info("Installed " + version);
        return true;
    }

    private static bool IsOlder(string version, string? installed) => Version.TryParse(version, out var mine) && Version.TryParse(installed ?? "", out var theirs) && mine < theirs;

    private void Undo(bool backedUp, bool copying, bool integrating, bool hadServices)
    {
        // Each step is on its own, so one that fails never stops the others.
        if (integrating)
        {
            Attempt("the new services", () => ServiceOps.Stop(WindowsIntegration.InstallDir, _log));
            Attempt("the new version's programs", () => WindowsIntegration.CloseProgramsUnder(WindowsIntegration.InstallDir, _log));
            if (!hadServices)
            {
                Attempt("the services", () => ServiceOps.Remove(_log)); // before its files, or Windows still tries to start it
            }
        }

        if (copying)
        {
            Attempt("the new files", () => WindowsIntegration.DeleteDirectory(WindowsIntegration.InstallDir));
        }

        if (backedUp)
        {
            Attempt("the old version", () => Move(WindowsIntegration.BackupDir, WindowsIntegration.InstallDir));
            if (integrating)
            {
                Attempt("its line in Windows Settings", WindowsIntegration.PutBackUninstallEntry);
            }
        }
        else if (integrating)
        {
            Attempt("the Start menu shortcut", () => WindowsIntegration.SetShortcut(WindowsIntegration.StartMenuShortcut, false));
            Attempt("the desktop shortcut", () => WindowsIntegration.SetShortcut(WindowsIntegration.DesktopShortcut, false));
            Attempt("the line in Windows Settings", WindowsIntegration.RemoveUninstallEntry);
        }

        if (hadServices && File.Exists(WindowsIntegration.UiExe))
        {
            Attempt("the old version's services", () =>
            {
                ServiceOps.Create(WindowsIntegration.InstallDir, _log);
                ServiceOps.Start(_log);
            });
        }
        else if (!hadServices && integrating)
        {
            Attempt("what Theseus adds to Windows", WindowsIntegration.RemoveTraces);
            Attempt("the records", () => WindowsIntegration.DeleteData(_log));
        }

        _log.Info("Put the PC back the way it was.");
    }

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error("Couldn't put back " + what, ex);
        }
    }

    /// <summary>A power cut in the middle of an install can leave the old version set aside. Put it back first.</summary>
    private void RecoverInterrupted()
    {
        string dir = WindowsIntegration.InstallDir, backup = WindowsIntegration.BackupDir;
        WindowsIntegration.DeleteDirectory(WindowsIntegration.OldDir);
        if (Directory.Exists(backup))
        {
            _log.Warn("An earlier install was interrupted. Putting the old version back first.");
            ServiceOps.Stop(dir, _log);
            WindowsIntegration.CloseProgramsUnder(dir, _log);
            WindowsIntegration.DeleteDirectory(dir);
            Move(backup, dir);
        }
    }

    private static void Move(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(500);
            }
        }
    }

    /// <summary>Something the user should know after it was removed.</summary>
    public string Left { get; private set; } = "";

    public bool Uninstall(UninstallOptions options)
    {
        try
        {
            string dir = WindowsIntegration.InstallDir;
            string self = Assembly.GetExecutingAssembly().Location;
            RunsFromInside = self.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);

            if (options.DeleteHeld && ServiceOps.Ask(dir, Questions.DeleteHeld, null, _log, 60)?.Contains("\"ok\":true") != true)
            {
                Left = "The held mods couldn't be deleted. They're still in your mods folder, switched off.";
            }

            bool exception = Antivirus.AddedByTheseus;
            ServiceOps.Stop(dir, _log);
            WindowsIntegration.CloseProgramsUnder(dir, _log);
            ServiceOps.Remove(_log);
            var left = WindowsIntegration.DeleteDirectory(dir, RunsFromInside ? self : null)
                .Concat(WindowsIntegration.DeleteData(_log, options.KeepQuarantine, options.KeepBackups))
                .Concat(WindowsIntegration.DeleteDirectory(WindowsIntegration.BackupDir))
                .Concat(WindowsIntegration.DeleteDirectory(WindowsIntegration.OldDir)).ToList();
            if (left.Count > 0)
            {
                throw new IOException("Something is still using: " + string.Join(", ", left.Take(5)));
            }

            WindowsIntegration.SetShortcut(WindowsIntegration.StartMenuShortcut, false);
            WindowsIntegration.SetShortcut(WindowsIntegration.DesktopShortcut, false);
            WindowsIntegration.RemoveTraces();
            if (exception)
            {
                Antivirus.Remove(dir, _log);
            }

            WindowsIntegration.RemoveUninstallEntry();
            _log.Info("Uninstalled.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Theseus couldn't be fully removed. Uninstall is still in Windows Settings, so it can be tried again", ex);
            return false;
        }
    }
}
