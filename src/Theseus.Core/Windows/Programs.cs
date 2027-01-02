using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Theseus.Core.Windows;

/// <summary>Waits for a program to end.</summary>
public sealed class ProgramWait : WaitHandle
{
    public ProgramWait(SafeProcessHandle program) => SafeWaitHandle = new SafeWaitHandle(program.DangerousGetHandle(), false);
}

/// <summary>
/// Closes Theseus's own programs off from others, and checks who another program really is. Adapted from Rempart's
/// CitadelNative, InterfaceGuard and ClientIntegrity.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Programs
{
    /// <summary>For the service and the guard: no other account may stop, change or freeze this program.</summary>
    public static bool CloseOff() => Protect("D:P(A;;0x1FFFFF;;;SY)(A;;0x101000;;;BA)(A;;0x1000;;;AU)(D;;WDWO;;;OW)");

    /// <summary>For the window: others may still close and read it, as screen readers do, but not change it.</summary>
    public static bool CloseOffWindow() => Protect("D:P(A;;0x1FFFFF;;;SY)(A;;0x101411;;;BA)(A;;0x101411;;;AU)(D;;WDWO;;;OW)");

    private static bool Protect(string rights)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(rights, 1, out IntPtr descriptor, out _))
        {
            return false;
        }

        bool worked = SetKernelObjectSecurity(GetCurrentProcess(), 0x4, descriptor);
        _ = LocalFree(descriptor);
        uint noHooks = 1, noForeignCode = 0x3; // nothing gets added through Windows hooks, from another PC or from a low-rights program
        _ = SetProcessMitigationPolicy(6, ref noHooks, 4);
        _ = SetProcessMitigationPolicy(10, ref noForeignCode, 4);
        return worked;
    }

    /// <summary>Windows is in safe mode. Theseus steps aside then, so the PC can always be repaired.</summary>
    public static bool SafeMode => GetSystemMetrics(67) != 0;

    /// <summary>The PC is shutting down or restarting.</summary>
    public static bool ShuttingDown => GetSystemMetrics(0x2000) != 0;

    /// <summary>The code a program ended with.</summary>
    public static uint ExitCodeOf(SafeProcessHandle program) => GetExitCodeProcess(program, out uint code) ? code : 0;

    /// <summary>The path of a running program's file, or null.</summary>
    public static string? PathOf(int id)
    {
        using var program = OpenProcess(0x1000, false, id);
        return program.IsInvalid ? null : PathOf(program);
    }

    public static string? PathOf(SafeProcessHandle program)
    {
        var text = new StringBuilder(32768);
        int size = text.Capacity;
        return QueryFullProcessImageNameW(program, 0, text, ref size) ? text.ToString() : null;
    }

    /// <summary>A handle that keeps this number from going to another program.</summary>
    public static SafeProcessHandle Open(int id) => OpenProcess(0x1000 | 0x00100000, false, id);

    /// <summary>Ends a program the hard way.</summary>
    public static bool Kill(int id)
    {
        using var program = OpenProcess(0x1, false, id);
        return !program.IsInvalid && TerminateProcess(program, 1);
    }

    /// <summary>Windows asked the user, and they said yes.</summary>
    public static bool IsElevated(SafeProcessHandle program)
    {
        if (!OpenProcessToken(program, 0x8, out var token))
        {
            return false;
        }

        using (token)
        {
            return GetTokenInformation(token, 20, out int elevated, 4, out _) && elevated != 0;
        }
    }

    /// <summary>The Windows number (SID) of the user that a program runs for, or "".</summary>
    public static string UserOf(SafeProcessHandle program)
    {
        if (!OpenProcessToken(program, 0x8, out var token))
        {
            return "";
        }

        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
        {
            return identity.User?.Value ?? "";
        }
    }

    /// <summary>
    /// The first piece of code in a program that a normal program could have put there, or null when there's none. A virus with
    /// the user's own rights might add its code to the window of Theseus, to give orders in its place.
    /// </summary>
    /// <param name="id">The program's number.</param>
    /// <param name="ownFolder">The Theseus folder.</param>
    public static string? ForeignCode(int id, string ownFolder)
    {
        using var program = OpenProcess(0x0410, false, id);
        if (program.IsInvalid)
        {
            return "something that can't be checked";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var name = new StringBuilder(32768);
        nint size = Marshal.SizeOf<MemoryPart>();
        for (IntPtr at = 0; VirtualQueryEx(program, at, out var part, size) != 0; at = part.Start + part.Size)
        {
            if (part.Kind == 0x1000000 && K32GetMappedFileNameW(program, part.Start, name, name.Capacity) > 0 && seen.Add(name.ToString()))
            {
                string path = NormalPath(name.ToString());
                if (!IsIn(path, ownFolder) && !SafePlaces.Any(p => IsIn(path, p)) && !(IsIn(path, WindowsFolder) && CameWithWindows(path)) && !OnlyAdministratorsCanChange(path))
                {
                    return path;
                }
            }
        }

        return seen.Count == 0 ? "something that can't be checked" : null;
    }

    private static readonly string WindowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    private static readonly string[] SafePlaces =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
    ];

    private static bool IsIn(string path, string folder) => folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    // Everyone can put files in some folders of Windows, such as Temp. Those belong to whoever put them there.
    private static bool CameWithWindows(string path)
    {
        try
        {
            return IsTrusted((SecurityIdentifier)new FileInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    // An antivirus program may keep its own code somewhere else, but never where any program could change it.
    internal static bool OnlyAdministratorsCanChange(string path)
    {
        try
        {
            return IsClosed(new FileInfo(path).GetAccessControl()) && IsClosed(new DirectoryInfo(Path.GetDirectoryName(path)!).GetAccessControl());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsClosed(FileSystemSecurity rights)
    {
        const FileSystemRights change = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        return IsTrusted((SecurityIdentifier)rights.GetOwner(typeof(SecurityIdentifier))!)
            && rights.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .All(r => r.AccessControlType != AccessControlType.Allow || (r.FileSystemRights & change) == 0 || IsTrusted((SecurityIdentifier)r.IdentityReference));
    }

    private static bool IsTrusted(SecurityIdentifier who) =>
        who.IsWellKnown(WellKnownSidType.LocalSystemSid) || who.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
        || who.Value.StartsWith("S-1-5-80-956008885-", StringComparison.Ordinal); // Windows' own installer

    /// <summary>\Device\HarddiskVolume3\x is C:\x.</summary>
    public static string NormalPath(string device)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            var target = new StringBuilder(1024);
            string letter = drive.Name[..2];
            if (QueryDosDeviceW(letter, target, target.Capacity) > 0 && device.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return letter + device[target.Length..];
            }
        }

        return device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryPart
    {
        public IntPtr Start, AllocationStart;
        public uint AllocationProtect;
        public ushort Partition;
        public nint Size;
        public uint State, Protect, Kind;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle program, uint code);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int what);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessMitigationPolicy(int policy, ref uint flags, nuint size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr descriptor, out uint size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(IntPtr handle, uint what, IntPtr descriptor);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle program, int kind, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle program, out uint code);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle program, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int what, out int value, int size, out int needed);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint VirtualQueryEx(SafeProcessHandle program, IntPtr at, out MemoryPart part, nint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int K32GetMappedFileNameW(SafeProcessHandle program, IntPtr at, StringBuilder name, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int QueryDosDeviceW(string letter, StringBuilder target, int size);
}
