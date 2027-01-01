using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Theseus.Core.Opening;

/// <summary>
/// The locked box on Windows. The program inside has no administrator rights and no privileges, can't change any normal file
/// or setting, can't start another program, can't see the clipboard or other windows, and is stopped when it uses too much
/// memory or time. It also ends whenever Theseus does.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsBox : IBox
{
    private const int MostOutput = 1 << 20;

    private static long _used;

    /// <summary>The processor time of every program that ran in a box so far.</summary>
    public static TimeSpan Used => TimeSpan.FromTicks(Interlocked.Read(ref _used));

    private static void Count(SafeFileHandle cage)
    {
        var times = new long[6]; // the first two are the time in programs and the time in Windows
        if (QueryInformationJobObject(cage, 1, times, times.Length * sizeof(long), IntPtr.Zero))
        {
            Interlocked.Add(ref _used, times[0] + times[1]);
        }
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int kind, [Out] long[] value, int size, IntPtr needed);

    public BoxAnswer Run(BoxJob job, CancellationToken stop)
    {
        using var token = LowRightsToken();
        using var cage = Cage(job);
        CreatePipeOrThrow(out var readEnd, out var writeEnd);
        using (readEnd)
        using (writeEnd)
        using (var nothing = CreateFileW("NUL", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            Check(SetHandleInformation(writeEnd, 1, 1));
            Check(SetHandleInformation(nothing, 1, 1));
            using var process = Start(job, token, cage, writeEnd, nothing);
            writeEnd.Dispose(); // so that reading ends when the program does

            var output = new StringBuilder();
            var reader = Task.Run(() => ReadAll(readEnd, output));
            string? problem = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (WaitForSingleObject(process, 200) != 0)
            {
                if (stop.IsCancellationRequested)
                {
                    problem = "the scan was stopped";
                }
                else if (clock.Elapsed > job.Deadline)
                {
                    problem = "it took too long";
                }

                if (problem is not null)
                {
                    TerminateJobObject(cage, 1);
                    _ = WaitForSingleObject(process, 5000);
                    break;
                }
            }

            _ = GetExitCodeProcess(process, out uint code);
            Count(cage);
            if (!reader.Wait(TimeSpan.FromSeconds(10)))
            {
                problem ??= "its answer never ended";
            }

            stop.ThrowIfCancellationRequested();
            string text;
            lock (output)
            {
                text = output.ToString();
            }

            // Windows ends a program with one of these codes when it goes over the job's processor time.
            problem ??= code is 0xC0000044 or 0x718 ? "it took too long" : null;
            return new BoxAnswer(unchecked((int)code), text, problem);
        }
    }

    private static void ReadAll(SafeFileHandle from, StringBuilder to)
    {
        var part = new byte[8192];
        var decoder = Encoding.UTF8.GetDecoder();
        var letters = new char[8200];
        while (ReadFile(from, part, part.Length, out int n, IntPtr.Zero) && n > 0)
        {
            int count = decoder.GetChars(part, 0, n, letters, 0);
            lock (to)
            {
                if (to.Length < MostOutput)
                {
                    to.Append(letters, 0, count);
                }
            }
        }
    }

    // ---- who the program runs as: this user, minus everything that matters. For the service, which is Windows itself, that
    // would still be somebody who may read everything. So there it's Windows' own account for unimportant things, minus the same.

    private static bool ForService
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.IsSystem;
        }
    }

    private static SafeAccessTokenHandle StartingPoint(uint access)
    {
        SafeAccessTokenHandle token;
        if (ForService)
        {
            const int asService = 5;
            Check(LogonUserW("LOCAL SERVICE", "NT AUTHORITY", null, asService, 0, out token));
        }
        else
        {
            Check(OpenProcessToken(GetCurrentProcess(), access, out token));
        }

        return token;
    }

    private static SafeAccessTokenHandle LowRightsToken()
    {
        const uint assign = 0x1, duplicate = 0x2, query = 0x8, adjustDefault = 0x80;
        const uint noPrivileges = 0x1, normalUser = 0x4;
        using (var own = StartingPoint(assign | duplicate | query | adjustDefault))
        {
            var administrators = Sid(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            var low = Sid(new SecurityIdentifier("S-1-16-4096"));
            try
            {
                var disabled = new[] { new SidAndAttributes { Sid = administrators } };
                Check(CreateRestrictedToken(own, noPrivileges | normalUser, 1, disabled, 0, IntPtr.Zero, 0, IntPtr.Zero, out var token));

                // Low integrity: Windows refuses every change to a normal file, folder or setting.
                var label = new SidAndAttributes { Sid = low, Attributes = 0x20 };
                Check(SetTokenInformation(token, 25, ref label, Marshal.SizeOf<SidAndAttributes>() + 12));

                // What the program makes for itself belongs to this user, so that it can use it.
                using var identity = new WindowsIdentity(own.DangerousGetHandle());
                var list = new RawAcl(2, 2);
                list.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x10000000, identity.User!, false, null));
                list.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x10000000, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), false, null));
                var bytes = new byte[list.BinaryLength];
                list.GetBinaryForm(bytes, 0);
                var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    var acl = pinned.AddrOfPinnedObject();
                    Check(SetTokenInformation(token, 6, ref acl, IntPtr.Size));
                }
                finally
                {
                    pinned.Free();
                }

                return token;
            }
            finally
            {
                Marshal.FreeHGlobal(administrators);
                Marshal.FreeHGlobal(low);
            }
        }
    }

    private static IntPtr Sid(SecurityIdentifier sid)
    {
        var bytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(bytes, 0);
        var memory = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        return memory;
    }

    // ---- what the program may use

    private static SafeFileHandle Cage(BoxJob job)
    {
        var cage = CreateJobObjectW(IntPtr.Zero, null);
        Check(!cage.IsInvalid);
        const uint processTime = 0x2, oneProcess = 0x8, priority = 0x20, processMemory = 0x100, noErrorWindow = 0x400, endWithTheseus = 0x2000;
        var limits = new ExtendedLimits
        {
            Basic = new BasicLimits
            {
                PerProcessUserTime = job.ProcessorTime.Ticks,
                Flags = processTime | oneProcess | priority | processMemory | noErrorWindow | endWithTheseus,
                ActiveProcesses = 1,
                PriorityClass = 0x40 // the lowest
            },
            ProcessMemory = (nuint)job.MemoryMB << 20
        };
        Check(SetInformationJobObject(cage, 9, ref limits, Marshal.SizeOf<ExtendedLimits>()));
        uint window = 0xFF; // no clipboard, no other windows, no settings, no logging off
        Check(SetInformationJobObject(cage, 4, ref window, sizeof(uint)));
        return cage;
    }

    private static SafeProcessHandle Start(BoxJob job, SafeAccessTokenHandle token, SafeFileHandle cage, SafeFileHandle output, SafeFileHandle nothing)
    {
        nint size = 0;
        _ = InitializeProcThreadAttributeList(IntPtr.Zero, 4, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        var data = Marshal.AllocHGlobal(64);
        var ownDesktop = Marshal.StringToHGlobalUni(""); // the service has no desktop to share, so Windows gives the program its own
        var environment = Marshal.StringToHGlobalUni(string.Concat(job.Environment.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase).Select(e => $"{e.Key}={e.Value}\0")) + "\0");
        try
        {
            Check(InitializeProcThreadAttributeList(list, 4, 0, ref size));
            Marshal.WriteIntPtr(data, 0, output.DangerousGetHandle());
            Marshal.WriteIntPtr(data, 8, nothing.DangerousGetHandle());
            Marshal.WriteIntPtr(data, 16, cage.DangerousGetHandle());
            Marshal.WriteInt32(data, 24, 1); // may not start other programs
            Marshal.WriteInt64(data, 32, (1L << 32) | (1L << 52)); // no add-ons from other programs, no code from a network folder
            Check(UpdateProcThreadAttribute(list, 0, 0x00020002, data, 16, IntPtr.Zero, IntPtr.Zero)); // the only two handles it gets
            Check(UpdateProcThreadAttribute(list, 0, 0x0002000D, data + 16, 8, IntPtr.Zero, IntPtr.Zero)); // in the cage from the first moment
            Check(UpdateProcThreadAttribute(list, 0, 0x0002000E, data + 24, 4, IntPtr.Zero, IntPtr.Zero));
            Check(UpdateProcThreadAttribute(list, 0, 0x00020007, data + 32, 8, IntPtr.Zero, IntPtr.Zero));

            var start = new StartupInfoEx
            {
                Info = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = 0x100,
                    Desktop = ForService ? ownDesktop : IntPtr.Zero,
                    Input = nothing.DangerousGetHandle(),
                    Output = output.DangerousGetHandle(),
                    Error = nothing.DangerousGetHandle()
                },
                Attributes = list
            };
            const uint noConsole = 0x8, lowestPriority = 0x40, unicode = 0x400, extended = 0x80000;
            var line = new StringBuilder(Quote(job.Program));
            foreach (string argument in job.Arguments)
            {
                line.Append(' ').Append(Quote(argument));
            }

            Check(CreateProcessAsUserW(token, job.Program, line, IntPtr.Zero, IntPtr.Zero, true, noConsole | lowestPriority | unicode | extended,
                environment, job.Folder, ref start, out var made));
            CloseHandle(made.Thread);
            return new SafeProcessHandle(made.Process, true);
        }
        finally
        {
            DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(ownDesktop);
        }
    }

    /// <summary>Writes an argument the way Windows programs read it back.</summary>
    internal static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\"") < 0)
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }

        return quoted.Append('\\', slashes * 2).Append('"').ToString();
    }

    private static void Check(bool worked)
    {
        if (!worked)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private static void CreatePipeOrThrow(out SafeFileHandle read, out SafeFileHandle write) => Check(CreatePipe(out read, out write, IntPtr.Zero, 0));

    // ---- Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTime, PerJobUserTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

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
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUserW(string name, string domain, string? password, int kind, int provider, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(SafeAccessTokenHandle token, uint flags, uint disableCount, [In] SidAndAttributes[] disable,
        uint deleteCount, IntPtr delete, uint restrictCount, IntPtr restrict, out SafeAccessTokenHandle made);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int kind, ref SidAndAttributes value, int size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int kind, ref IntPtr value, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref uint value, int size);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint code);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr security, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle file, byte[] data, int size, out int read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, nint attribute, IntPtr value, nint size, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string program, StringBuilder line, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfoEx start, out ProcessInfo made);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
