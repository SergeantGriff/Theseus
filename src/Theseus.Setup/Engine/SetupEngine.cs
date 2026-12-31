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

    public bool Install(Payload payload, string version, bool desktop)
    {
        string dir = WindowsIntegration.InstallDir, backup = WindowsIntegration.BackupDir;
        bool backedUp = false, copying = false, integrating = false, hadServices = ServiceOps.Exist;
        string step = "verifying the package";
        try
        {
            if (!payload.Verify())
            {
                throw new InvalidDataException("This installer is damaged. Nothing was changed.");
            }

            step = "looking for an interrupted install";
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

            step = "copying Theseus";
            copying = true;
            long size = payload.ExtractTo(dir);

            step = "adding Theseus to Windows";
            integrating = true;
            WindowsIntegration.SetShortcut(WindowsIntegration.StartMenuShortcut, true);
            WindowsIntegration.SetShortcut(WindowsIntegration.DesktopShortcut, desktop);
            WindowsIntegration.WriteUninstallEntry(version, size);

            step = "starting Theseus";
            ServiceOps.Create(dir, _log);
            ServiceOps.Start(_log);

            step = "finishing";
            if (backedUp)
            {
                Move(backup, WindowsIntegration.OldDir); // from here on the new version counts, even after a power cut
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Stopped while {step}", ex);
            Undo(backedUp, copying, integrating, hadServices);
            return false;
        }

        if (WindowsIntegration.DeleteDirectory(WindowsIntegration.OldDir).Count > 0)
        {
            _log.Warn("The old version's folder couldn't be removed yet. The next install or uninstall removes it.");
        }

        _log.Info("Installed " + version);
        return true;
    }

    private void Undo(bool backedUp, bool copying, bool integrating, bool hadServices)
    {
        // Each step is on its own, so one that fails never stops the others.
        if (integrating)
        {
            Attempt("the new services", () => ServiceOps.Stop(WindowsIntegration.InstallDir, _log));
            Attempt("the new version's programs", () => WindowsIntegration.CloseProgramsUnder(WindowsIntegration.InstallDir, _log));
        }

        if (copying)
        {
            Attempt("the new files", () => WindowsIntegration.DeleteDirectory(WindowsIntegration.InstallDir));
        }

        if (backedUp)
        {
            Attempt("the old version", () => Move(WindowsIntegration.BackupDir, WindowsIntegration.InstallDir));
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
            Attempt("the services", () => ServiceOps.Remove(_log));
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

    public bool Uninstall()
    {
        try
        {
            string dir = WindowsIntegration.InstallDir;
            string self = Assembly.GetExecutingAssembly().Location;
            RunsFromInside = self.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);

            ServiceOps.Stop(dir, _log);
            WindowsIntegration.CloseProgramsUnder(dir, _log);
            ServiceOps.Remove(_log);
            var left = WindowsIntegration.DeleteDirectory(dir, RunsFromInside ? self : null)
                .Concat(WindowsIntegration.DeleteData(_log))
                .Concat(WindowsIntegration.DeleteDirectory(WindowsIntegration.BackupDir))
                .Concat(WindowsIntegration.DeleteDirectory(WindowsIntegration.OldDir)).ToList();
            if (left.Count > 0)
            {
                throw new IOException("Something is still using: " + string.Join(", ", left.Take(5)));
            }

            WindowsIntegration.SetShortcut(WindowsIntegration.StartMenuShortcut, false);
            WindowsIntegration.SetShortcut(WindowsIntegration.DesktopShortcut, false);
            WindowsIntegration.RemoveTraces();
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
