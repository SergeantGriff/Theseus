using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Theseus.Core.Windows;

/// <summary>
/// The user Theseus works for, while they're logged in: their rights, their folders, and a way to start a program on their
/// desktop. Only the service can ask Windows for these.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class UserSession : IDisposable
{
    private readonly Lock _gate = new();
    private SafeAccessTokenHandle? _rights;
    private int _session = -1;
    private string _owner = "";

    /// <summary>The user's Windows number (SID). Empty means nobody was chosen yet.</summary>
    public string Owner
    {
        get => _owner;
        set
        {
            _owner = value;
            Refresh();
        }
    }

    /// <summary>Their rights, without administrator rights. Null while they aren't logged in.</summary>
    public SafeAccessTokenHandle? Rights
    {
        get
        {
            lock (_gate)
            {
                return _rights;
            }
        }
    }

    /// <summary>Looks who's logged in. Called when somebody logs in or out.</summary>
    public void Refresh()
    {
        var found = Users().FirstOrDefault(u => u.Sid == _owner);
        lock (_gate)
        {
            _rights = found.Rights; // the old one closes itself when nothing uses it any more
            _session = found.Rights is null ? -1 : found.Session;
        }
    }

    /// <summary>The user who sits at the PC right now, or "".</summary>
    public static string WhoIsHere()
    {
        var users = Users();
        int atThePc = WTSGetActiveConsoleSessionId();
        return (users.FirstOrDefault(u => u.Session == atThePc).Sid ?? users.FirstOrDefault().Sid) ?? "";
    }

    private static List<(int Session, string Sid, SafeAccessTokenHandle Rights)> Users()
    {
        var users = new List<(int, string, SafeAccessTokenHandle)>();
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out IntPtr all, out int count))
        {
            return users;
        }

        for (int i = 0; i < count; i++)
        {
            int session = Marshal.ReadInt32(all, i * 24);
            if (session != 0 && WTSQueryUserToken(session, out var rights))
            {
                using var identity = new WindowsIdentity(rights.DangerousGetHandle());
                users.Add((session, identity.User!.Value, rights));
            }
        }

        WTSFreeMemory(all);
        return users;
    }

    public static readonly Guid Downloads = new("374de290-123f-4565-9164-39c4925e467b"), AppData = new("3eb685db-65f9-4cf6-a03a-e3ef65729f3d"), Profile = new("5e6c858f-0e22-4760-9afe-ea3317b67173"),
        LocalAppData = new("f1b32785-6fba-4fcf-9d55-7b8e7f157091");

    /// <summary>One of the user's own folders, wherever they moved it. Null when they aren't logged in.</summary>
    public string? Folder(Guid which)
    {
        if (Rights is not { } rights || SHGetKnownFolderPath(which, 0x4000, rights, out IntPtr text) != 0)
        {
            return null;
        }

        string path = Marshal.PtrToStringUni(text)!;
        Marshal.FreeCoTaskMem(text);
        return path;
    }

    /// <summary>What the user is called in Windows, so a file for someone else can leave it out. Empty when they aren't logged in.</summary>
    public IReadOnlyList<string> Names()
    {
        if (Rights is not { } rights)
        {
            return [];
        }

        using var identity = new WindowsIdentity(rights.DangerousGetHandle());
        string account = identity.Name[(identity.Name.IndexOf('\\') + 1)..], full = "";
        if (NetUserGetInfo(null, account, 10, out IntPtr about) == 0)
        {
            full = Marshal.PtrToStringUni(Marshal.ReadIntPtr(about, 3 * IntPtr.Size)) ?? "";
            _ = NetApiBufferFree(about);
        }

        return [.. new[] { account, full, Path.GetFileName(Folder(Profile)) ?? "" }.Concat(full.Split(' ')).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr about);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr about);

    /// <summary>Starts a program on the user's desktop, with their rights. Null when they aren't logged in.</summary>
    public SafeProcessHandle? Start(string program, string words)
    {
        SafeAccessTokenHandle rights;
        lock (_gate)
        {
            if (_rights is null)
            {
                return null;
            }

            rights = _rights;
        }

        IntPtr environment = CleanEnvironment(rights), desktop = Marshal.StringToHGlobalUni("winsta0\\default");
        try
        {
            var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = desktop };
            const uint unicode = 0x400;
            if (!CreateProcessAsUserW(rights, program, new StringBuilder($"\"{program}\" {words}"), IntPtr.Zero, IntPtr.Zero, false, unicode, environment,
                    Path.GetDirectoryName(program)!, ref start, out var made))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            CloseHandle(made.Thread);
            return new SafeProcessHandle(made.Process, true);
        }
        finally
        {
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(desktop);
        }
    }

    // The user's own settings, without the ones that make .NET load extra code. Any program could have added those.
    private static IntPtr CleanEnvironment(SafeAccessTokenHandle rights)
    {
        if (!CreateEnvironmentBlock(out IntPtr block, rights, false))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        var clean = new StringBuilder();
        for (IntPtr at = block; ;)
        {
            string one = Marshal.PtrToStringUni(at)!;
            if (one.Length == 0)
            {
                break;
            }

            at += (one.Length + 1) * 2;
            if (!new[] { "DOTNET_", "COMPlus_", "CORECLR_", "COR_" }.Any(s => one.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
            {
                clean.Append(one).Append('\0');
            }
        }

        DestroyEnvironmentBlock(block);
        return Marshal.StringToHGlobalUni(clean.Append('\0').ToString());
    }

    public void Dispose() => _rights?.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharsWide, CharsHigh, Fill, Flags;
        public short Show, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern int WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(int session, out SafeAccessTokenHandle token);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid which, uint flags, SafeAccessTokenHandle token, out IntPtr path);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr block, SafeAccessTokenHandle token, bool inherit);

    [DllImport("userenv.dll")]
    private static extern bool DestroyEnvironmentBlock(IntPtr block);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string program, StringBuilder line, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfo start, out ProcessInfo made);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
