using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace Theseus.Core.Windows;

/// <summary>Looks after a Windows service from the outside. Partly adapted from Rempart's CitadelNative.</summary>
[SupportedOSPlatform("windows")]
public static class ServiceControl
{
    /// <summary>
    /// Only Windows itself can stop, change or delete the service. Administrators can look at it and start it, and users can
    /// look at it.
    /// </summary>
    public const string Locked = "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLORC;;;BA)(A;;CCLCSWLORC;;;IU)(A;;CCLCSWLORC;;;SU)";

    /// <summary>The same, and the user can start it too, for when Theseus doesn't start with Windows.</summary>
    public const string LockedButStartable = "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLORC;;;BA)(A;;CCLCSWRPLORC;;;IU)(A;;CCLCSWLORC;;;SU)";

    /// <summary>What a normal Windows service allows, except that users can't give it orders of its own (CR).</summary>
    public const string Open = "D:(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLORC;;;IU)(A;;CCLCSWLORC;;;SU)";

    private const uint ReadRights = 0x20000, WriteRights = 0x40000, Rights = 0x4;

    /// <summary>The number of the running program, 0 when it's stopped, and null when there's no such service.</summary>
    public static int? ProgramOf(string name) => With(name, 0x4, service =>
    {
        var status = new int[9];
        return QueryServiceStatusEx(service, 0, status, 36, out _) ? status[1] == 1 ? 0 : status[7] : (int?)null;
    });

    /// <summary>Starts it. True when it's starting or running.</summary>
    public static bool Start(string name) => With(name, 0x10, service =>
        StartServiceW(service, 0, IntPtr.Zero) || Marshal.GetLastPInvokeError() == 1056);

    /// <summary>
    /// Gives it an order of Theseus's own: the service is still moving, or the guard should make room for an update. Windows
    /// only passes it on from programs with the right to, so unlike a shared name, no other program can take its place.
    /// </summary>
    public static bool Tell(string name, uint order) => With(name, 0x100, service => ControlService(service, order, new int[7]));

    /// <summary>Orders for the guard helper.</summary>
    public const uint StillMoving = 200, MakeRoom = 201;

    /// <summary>Windows starts it by itself.</summary>
    public static bool StartsWithWindows(string name)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        return key?.GetValue("Start") is 2;
    }

    public static bool SetRights(string name, string rights)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(rights, 1, out IntPtr descriptor, out _))
        {
            return false;
        }

        try
        {
            return With(name, WriteRights | ReadRights, s => SetServiceObjectSecurity(s, Rights, descriptor));
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    public static string? GetRights(string name) => With(name, ReadRights, s =>
    {
        _ = QueryServiceObjectSecurity(s, Rights, null, 0, out int needed);
        var data = new byte[Math.Max(needed, 1)];
        return QueryServiceObjectSecurity(s, Rights, data, needed, out _) ? new RawSecurityDescriptor(data, 0).GetSddlForm(AccessControlSections.Access) : null;
    });

    /// <summary>Whether anyone but Windows itself may stop, change or delete it.</summary>
    public static bool IsLocked(string rights)
    {
        foreach (string part in rights.Split('(').Skip(1))
        {
            string[] rule = part.Split(')')[0].Split(';');
            if (rule.Length < 6 || rule[0] != "A" || rule[5] is "SY" or "S-1-5-18")
            {
                continue;
            }

            if (rule[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? !uint.TryParse(rule[2][2..], System.Globalization.NumberStyles.HexNumber, null, out uint all) || (all & 0x500D0022) != 0
                : rule[2].Chunk(2).Any(r => new string(r) is "WP" or "DC" or "SD" or "WD" or "WO" or "GA" or "GW"))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>What Windows does when the program ends without saying that it stopped: starts it again after each of these waits.</summary>
    public static bool RestartAfter(string name, params int[] seconds) => With(name, 0x2 | 0x10, service =>
    {
        IntPtr memory = Marshal.AllocHGlobal(40 + (8 * seconds.Length));
        try
        {
            Marshal.WriteInt32(memory, 86400); // after a day without trouble it starts counting again
            Marshal.WriteIntPtr(memory, 8, IntPtr.Zero);
            Marshal.WriteIntPtr(memory, 16, IntPtr.Zero);
            Marshal.WriteInt32(memory, 24, seconds.Length);
            Marshal.WriteIntPtr(memory, 32, memory + 40);
            for (int i = 0; i < seconds.Length; i++)
            {
                Marshal.WriteInt32(memory, 40 + (8 * i), 1);
                Marshal.WriteInt32(memory, 44 + (8 * i), seconds[i] * 1000);
            }

            int also = 1; // also when it stops by itself with an error
            return ChangeServiceConfig2W(service, 2, memory) & ChangeServiceConfig2W(service, 4, ref also);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    });

    private static T? With<T>(string name, uint access, Func<IntPtr, T?> use)
    {
        IntPtr manager = OpenSCManagerW(null, null, 0x1), service = IntPtr.Zero;
        if (manager == IntPtr.Zero)
        {
            return default;
        }

        try
        {
            service = OpenServiceW(manager, name, access);
            return service == IntPtr.Zero ? default : use(service);
        }
        finally
        {
            if (service != IntPtr.Zero)
            {
                CloseServiceHandle(service);
            }

            CloseServiceHandle(manager);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int kind, [Out] int[] status, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr service, uint order, [Out] int[] status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartServiceW(IntPtr service, int count, IntPtr words);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig2W(IntPtr service, int kind, IntPtr value);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig2W(IntPtr service, int kind, ref int value);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceObjectSecurity(IntPtr service, uint what, IntPtr descriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceObjectSecurity(IntPtr service, uint what, byte[]? descriptor, int size, out int needed);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr descriptor, out uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}

public enum EndReason
{
    /// <summary>The PC shuts down or restarts.</summary>
    Shutdown,

    /// <summary>It stopped itself.</summary>
    Own,

    /// <summary>Somebody asked Windows to stop it. Only possible while Self-protection is off.</summary>
    Asked
}

/// <summary>
/// A program that Windows runs in the background. While it's locked it doesn't take the order to stop, so "net stop" and the
/// Services window get a no from Windows. The idea is Rempart's (FortressLifetime).
/// </summary>
[SupportedOSPlatform("windows")]
public abstract class WindowsService(string name)
{
    private readonly ManualResetEventSlim _end = new();
    private readonly Lock _gate = new();
    private Handler? _handler; // Windows calls this for as long as the service runs
    private Main? _main;
    private IntPtr _status;
    private EndReason _reason = EndReason.Own;
    private uint _exitCode;
    private bool _locked = true, _running;

    /// <summary>Refuses the order to stop.</summary>
    protected bool Locked
    {
        get => _locked;
        set
        {
            _locked = value;
            if (_running)
            {
                Say(4);
            }
        }
    }

    /// <summary>Runs until the service ends. False when Windows didn't start this program as a service.</summary>
    public bool Run()
    {
        _main = RunService;
        IntPtr text = Marshal.StringToHGlobalUni(name), table = Marshal.AllocHGlobal(32);
        Marshal.WriteIntPtr(table, 0, text);
        Marshal.WriteIntPtr(table, 8, Marshal.GetFunctionPointerForDelegate(_main));
        Marshal.WriteInt64(table, 16, 0);
        Marshal.WriteInt64(table, 24, 0);
        bool worked = StartServiceCtrlDispatcherW(table);
        int problem = Marshal.GetLastPInvokeError();
        Marshal.FreeHGlobal(table);
        Marshal.FreeHGlobal(text);
        return worked || (problem == 1063 ? false : throw new Win32Exception(problem));
    }

    /// <summary>Starts working. It has to return within a few seconds.</summary>
    protected abstract void OnStart();

    protected abstract void OnEnd(EndReason reason);

    /// <summary>The PC woke up.</summary>
    protected virtual void OnWake()
    {
    }

    /// <summary>Somebody logged in or out, or came back.</summary>
    protected virtual void OnSession()
    {
    }

    /// <summary>Another part of Theseus gave it an order.</summary>
    protected virtual void OnOrder(uint order)
    {
    }

    /// <summary>Ends the service from the inside. With a code other than 0, Windows starts it again later.</summary>
    protected void End(uint exitCode = 0)
    {
        _exitCode = exitCode;
        _end.Set();
    }

    private void RunService(int count, IntPtr words)
    {
        _handler = Handle;
        _status = RegisterServiceCtrlHandlerExW(name, _handler, IntPtr.Zero);
        if (_status == IntPtr.Zero)
        {
            return;
        }

        Say(2);
        try
        {
            OnStart();
            _running = true;
            Say(4);
            _end.Wait();
            _running = false;
            Say(3);
            OnEnd(_reason);
        }
        catch (Exception ex)
        {
            _exitCode = 1;
            Failed(ex);
        }

        _running = false;
        Say(1);
    }

    /// <summary>Starting or ending went wrong. Windows starts the service again.</summary>
    protected virtual void Failed(Exception problem)
    {
    }

    private uint Handle(uint what, uint kind, IntPtr data, IntPtr context)
    {
        const uint stop = 1, look = 4, shutdown = 5, power = 13, session = 14, soonShutdown = 15;
        try
        {
            switch (what)
            {
                case look:
                    return 0;
                case shutdown or soonShutdown:
                    _reason = EndReason.Shutdown;
                    _end.Set();
                    return 0;
                case stop when !_locked:
                    _reason = EndReason.Asked;
                    _end.Set();
                    return 0;
                case power:
                    if (kind is 0x12 or 0x7) // back from sleep
                    {
                        OnWake();
                    }

                    return 0;
                case session:
                    OnSession();
                    return 0;
                case >= 128 and <= 255:
                    OnOrder(what);
                    return 0;
                default:
                    return 120;
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
            return 0;
        }
    }

    private void Say(uint state)
    {
        const uint stop = 0x1, power = 0x40, session = 0x80, soonShutdown = 0x100;
        lock (_gate)
        {
            uint accepts = state == 4 ? power | session | soonShutdown | (_locked ? 0 : stop) : 0;
            var status = new Status { Type = 0x10, State = state, Accepts = accepts, ExitCode = state == 1 ? _exitCode : 0, WaitHint = state is 2 or 3 ? 30000u : 0 };
            _ = SetServiceStatus(_status, ref status);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        public uint Type, State, Accepts, ExitCode, OwnExitCode, CheckPoint, WaitHint;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void Main(int count, IntPtr words);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint Handler(uint what, uint kind, IntPtr data, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcherW(IntPtr table);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(string name, Handler handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr service, ref Status status);
}
