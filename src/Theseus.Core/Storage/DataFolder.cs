using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Theseus.Core.Storage;

/// <summary>
/// C:\ProgramData\Theseus, with Quarantine, backups, records and logs. Only Windows itself, which the service runs as, can
/// change anything in it. Administrators can read it, and other programs can't even do that.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DataFolder
{
    private static readonly SecurityIdentifier Windows_ = new(WellKnownSidType.LocalSystemSid, null), Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null),
        Opener = new(WellKnownSidType.LocalServiceSid, null);

    /// <summary>Makes the folder, or closes it off again. Returns what was wrong with it, for the log.</summary>
    public static string? Prepare(string path)
    {
        string? problem = null;
        var info = new DirectoryInfo(path);
        if (info.Exists && (info.LinkTarget is not null || !IsOurs(info)))
        {
            // Any program can make a folder in ProgramData. One that was there before Theseus isn't trusted.
            string aside = path + ".old-" + Guid.NewGuid().ToString("N")[..8];
            info.MoveTo(aside);
            problem = $"a folder with Theseus's name was there already, so it was set aside as {Path.GetFileName(aside)}";
        }
        else if (File.Exists(path))
        {
            File.Move(path, path + ".old-" + Guid.NewGuid().ToString("N")[..8]);
            problem = "a file had the name of Theseus's folder, so it was set aside";
        }

        var rights = Rights();
        if (!Directory.Exists(path))
        {
            rights.CreateDirectory(path);
        }

        new DirectoryInfo(path).SetAccessControl(rights);
        string work = Path.Combine(path, "work");
        Directory.CreateDirectory(work);

        // The mod opener may read its private copies, and nothing else in here.
        var opener = new DirectorySecurity();
        opener.SetAccessRuleProtection(true, false);
        Allow(opener, Windows_, FileSystemRights.FullControl);
        Allow(opener, Opener, FileSystemRights.ReadAndExecute);
        new DirectoryInfo(work).SetAccessControl(opener);
        return problem;
    }

    /// <summary>It's the real one: a folder that only Windows or an administrator can have made, and not a link to another place.</summary>
    public static bool IsReady(string path) => new DirectoryInfo(path) is { Exists: true, LinkTarget: null } info && IsOurs(info);

    private static DirectorySecurity Rights()
    {
        var rights = new DirectorySecurity();
        rights.SetOwner(Windows_);
        rights.SetAccessRuleProtection(true, false);
        Allow(rights, Windows_, FileSystemRights.FullControl);
        Allow(rights, Administrators, FileSystemRights.ReadAndExecute);
        return rights;
    }

    private static void Allow(DirectorySecurity rights, SecurityIdentifier who, FileSystemRights what) =>
        rights.AddAccessRule(new FileSystemAccessRule(who, what, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));

    private static bool IsOurs(DirectoryInfo folder) =>
        folder.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && (owner == Windows_ || owner == Administrators);
}
