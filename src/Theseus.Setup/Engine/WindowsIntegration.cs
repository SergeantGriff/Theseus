// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Engine: InstalledProduct.cs, WindowsIntegration.cs
// and ServiceOps.cs (CloseProgramsUnder).
// Changed: English, Theseus names, open windows are asked to close before they are forced,
// folder links are never followed, and nothing waits for a restart to be deleted.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Theseus.Setup.Engine;

/// <summary>Where Theseus goes, what it adds to Windows, and how that is taken away again.</summary>
internal static class WindowsIntegration
{
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Theseus";
    public const string UninstallerName = "Theseus.Setup.exe";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Theseus");

    /// <summary>The old version while a new one is being installed. If this exists later, that install never finished.</summary>
    public static string BackupDir => InstallDir + ".backup";

    /// <summary>The old version once the new one is in place. It only waits to be deleted.</summary>
    public static string OldDir => InstallDir + ".old";

    public static string UiExe => Path.Combine(InstallDir, "Theseus.exe");

    public static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Theseus.lnk");

    public static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Theseus.lnk");

    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Theseus");

    public static bool IsInstalled => File.Exists(UiExe) || Registry.LocalMachine.OpenSubKey(UninstallKey) is not null || ServiceOps.Exist;

    public static void SetShortcut(string path, bool present)
    {
        if (!present)
        {
            File.Delete(path);
            return;
        }

        var link = (Native.IShellLinkW)new Native.ShellLink();
        try
        {
            link.SetPath(UiExe);
            link.SetWorkingDirectory(InstallDir);
            link.SetDescription("Theseus Automatic Mod Scanner");
            link.SetIconLocation(UiExe, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>The "Theseus" line in Windows Settings, with its Uninstall button.</summary>
    public static void WriteUninstallEntry(string version, long sizeBytes)
    {
        string uninstaller = Path.Combine(InstallDir, UninstallerName);
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Theseus");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Theseus");
        key.SetValue("DisplayIcon", UiExe + ",0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        key.SetValue("UninstallString", $"\"{uninstaller}\" /uninstall");
        key.SetValue("QuietUninstallString", $"\"{uninstaller}\" /uninstall /quiet");
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>The version that's installed now, or null.</summary>
    public static string? InstalledVersion
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
            return File.Exists(UiExe) ? key?.GetValue("DisplayVersion") as string : null;
        }
    }

    /// <summary>After a failed update: the line says the old version again.</summary>
    public static void PutBackUninstallEntry() => WriteUninstallEntry(FileVersionInfo.GetVersionInfo(UiExe).ProductVersion ?? "", new DirectoryInfo(InstallDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length));

    public static void RemoveUninstallEntry() => Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);

    /// <summary>What Theseus itself adds to Windows while it runs.</summary>
    public static void RemoveTraces()
    {
        using (var run = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
        {
            run?.DeleteValue("Theseus", false);
        }

        foreach (string kind in new[] { "Minimal", "Network" })
        {
            Registry.LocalMachine.DeleteSubKeyTree($@"SYSTEM\CurrentControlSet\Control\SafeBoot\{kind}\Theseus", false);
        }

        // Windows goes on collecting events for a program that was ended the hard way.
        foreach (string watch in new[] { "Theseus", "Theseus-Guard" })
        {
            Native.StopEventWatch(watch);
        }
    }

    /// <summary>Quarantine, records and logs. Only the service may change them, so an administrator first has to take them back.</summary>
    public static List<string> DeleteData(SetupLog log, bool keepQuarantine = false, bool keepBackups = false)
    {
        if (!Directory.Exists(DataDir))
        {
            return [];
        }

        if (!IsOurs(new DirectoryInfo(DataDir)))
        {
            log.Warn($"{DataDir} isn't Theseus's own folder, so it stays as it is.");
            return [DataDir];
        }

        Native.EnablePrivilege("SeTakeOwnershipPrivilege");
        Native.EnablePrivilege("SeRestorePrivilege");

        // What's kept stays exactly as locked as it was, with the key that opens it again when Theseus is installed again.
        var keep = new List<string>();
        if (keepQuarantine && HasAny("quarantine", "*.locked"))
        {
            keep.Add("quarantine");
        }

        if (keepBackups && HasAny("backups", "*.zip"))
        {
            keep.Add("backups");
        }

        var data = new DirectoryInfo(DataDir);
        if (keep.Count == 0)
        {
            TakeBack(data, log);
            return DeleteDirectory(DataDir);
        }

        keep.AddRange(["key.bin", "key.bin.bak"]);
        string rights = data.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner).GetSecurityDescriptorSddlForm(AccessControlSections.Access | AccessControlSections.Owner);
        var left = new List<string>();
        TakeBack(data, log, inside: false);
        try
        {
            foreach (var item in data.GetFileSystemInfos().Where(i => !keep.Contains(i.Name, StringComparer.OrdinalIgnoreCase)))
            {
                if (item is DirectoryInfo folder)
                {
                    if ((folder.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        TakeBack(folder, log);
                    }

                    left.AddRange(DeleteDirectory(folder.FullName));
                }
                else
                {
                    TakeBack((FileInfo)item, log);
                    Try(item.FullName, left, item.Delete);
                }
            }
        }
        finally
        {
            var before = new DirectorySecurity();
            before.SetSecurityDescriptorSddlForm(rights, AccessControlSections.Access | AccessControlSections.Owner);
            data.SetAccessControl(before);
        }

        log.Info("Kept: " + string.Join(", ", keep));
        return left;
    }

    // Any program can make a folder with this name before Theseus is installed, or a link to another place. Taking that over
    // with administrator rights would change somebody else's files.
    private static bool IsOurs(DirectoryInfo folder)
    {
        try
        {
            return (folder.Attributes & FileAttributes.ReparsePoint) == 0 && folder.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
                && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool HasAny(string folder, string files)
    {
        try
        {
            string path = Path.Combine(DataDir, folder);
            return Directory.Exists(path) && Directory.EnumerateFiles(path, files).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // better keep it than lose it
        }
    }

    private static void TakeBack(FileInfo file, SetupLog log)
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        try
        {
            var owner = new FileSecurity();
            owner.SetOwner(administrators);
            file.SetAccessControl(owner);
            var rights = new FileSecurity();
            rights.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, AccessControlType.Allow));
            file.SetAccessControl(rights);
            file.Attributes = FileAttributes.Normal;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Warn($"{file.Name} may stay behind: {ex.Message}");
        }
    }

    private static void TakeBack(DirectoryInfo folder, SetupLog log, bool inside = true)
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        try
        {
            var owner = new DirectorySecurity();
            owner.SetOwner(administrators);
            folder.SetAccessControl(owner);
            var rights = new DirectorySecurity();
            rights.SetAccessRuleProtection(true, false);
            rights.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, inside ? all : InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            folder.SetAccessControl(rights);
            if (!inside)
            {
                return;
            }

            foreach (var item in folder.GetFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if (item is DirectoryInfo below)
                {
                    TakeBack(below, log);
                }
                else if (item is FileInfo file)
                {
                    TakeBack(file, log);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Warn($"{folder.Name} may stay behind: {ex.Message}");
        }
    }

    /// <summary>Closes Theseus programs that run from <paramref name="directory"/>, except the uninstaller itself.</summary>
    public static void CloseProgramsUnder(string directory, SetupLog log)
    {
        string root = Path.GetFullPath(directory).TrimEnd('\\') + "\\";
        int self = Process.GetCurrentProcess().Id;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                string? path = process.Id == self || process.Id <= 4 ? null : ImagePath(process.Id);
                if (path is null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileName(path), UninstallerName, StringComparison.OrdinalIgnoreCase))
                {
                    continue; // the uninstaller that Windows started with normal rights waits for this one, so it stays
                }

                try
                {
                    bool closed = process.CloseMainWindow() && process.WaitForExit(5000);
                    if (!closed)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }

                    log.Info($"{(closed ? "Closed" : "Forced closed")}: {Path.GetFileName(path)}");
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    log.Warn($"{Path.GetFileName(path)} may still be open: {ex.Message}");
                }
            }
        }
    }

    internal static string? ImagePath(int pid)
    {
        IntPtr handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var text = new StringBuilder(32768);
            int size = text.Capacity;
            return Native.QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString() : null;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }

    /// <summary>Deletes a folder, trying again for a few seconds if something still uses it. Returns what is left.</summary>
    public static List<string> DeleteDirectory(string directory, string? keep = null)
    {
        var left = new List<string>();
        for (int attempt = 0; attempt < 10; attempt++)
        {
            left.Clear();
            if (!Directory.Exists(directory))
            {
                return left;
            }

            DeleteInside(new DirectoryInfo(directory), keep, left);
            if (left.Count == 0)
            {
                return left;
            }

            Thread.Sleep(500);
        }

        return left;
    }

    private static bool DeleteInside(DirectoryInfo directory, string? keep, List<string> left)
    {
        bool empty = true;
        if ((directory.Attributes & FileAttributes.ReparsePoint) == 0) // a link is removed, never what it points to
        {
            foreach (var item in directory.GetFileSystemInfos())
            {
                if (item is DirectoryInfo sub)
                {
                    empty &= DeleteInside(sub, keep, left);
                }
                else if (string.Equals(item.FullName, keep, StringComparison.OrdinalIgnoreCase))
                {
                    empty = false;
                }
                else
                {
                    empty &= Try(item.FullName, left, () =>
                    {
                        item.Attributes = FileAttributes.Normal;
                        item.Delete();
                    });
                }
            }
        }

        return empty && Try(directory.FullName, left, () => directory.Delete(false));
    }

    private static bool Try(string path, List<string> left, Action delete)
    {
        try
        {
            delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            left.Add(path);
            return false;
        }
    }

    /// <summary>
    /// A program can't delete itself while it runs. So Windows' own command window, hidden, waits for the uninstaller to
    /// close and then removes the folder. Only administrators can change that folder, so nothing else can slip in.
    /// </summary>
    public static void RemoveOwnFolderAfterExit()
    {
        string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string command = $"for /l %i in (1,1,200) do @(rmdir /s /q \"{InstallDir}\" 2>nul & if not exist \"{InstallDir}\" exit & \"{system}\\ping.exe\" -n 2 127.0.0.1 >nul)";
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(system, "cmd.exe"),
            Arguments = $"/d /c \"{command}\"",
            WorkingDirectory = system,
            UseShellExecute = false,
            CreateNoWindow = true
        })?.Dispose();
    }
}
