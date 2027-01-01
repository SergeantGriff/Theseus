using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Theseus.Core.Games;

/// <summary>Pauses, reads and closes programs on Windows. Partly adapted from Rempart's ProcessNative.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrograms : IPrograms
{
    /// <summary>
    /// Clicks the X of a game's windows. The service can't reach the user's desktop, so it sets this to something that can.
    /// </summary>
    public Func<int, bool> CloseWindows { get; init; } = AskWindowsToClose;

    public IProgram? Open(int id)
    {
        const uint terminate = 0x1, readMemory = 0x10, ask = 0x400, pause = 0x800, wait = 0x00100000;
        var handle = OpenProcess(terminate | readMemory | ask | pause | wait, false, id);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        return new Program(id, handle, CloseWindows);
    }

    public IReadOnlyList<int> RunningJava()
    {
        var found = new List<int>();
        foreach (string name in new[] { "java", "javaw" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    found.Add(process.Id);
                }
            }
        }

        return found;
    }

    /// <summary>The same as clicking the X of each of a program's windows. False when it has none on this desktop.</summary>
    public static bool AskWindowsToClose(int program)
    {
        const uint close = 0x10, owner = 4;
        bool asked = false;
        EnumWindows((window, extra) =>
        {
            _ = GetWindowThreadProcessId(window, out uint id);
            if (id == (uint)program && IsWindowVisible(window) && GetWindow(window, owner) == IntPtr.Zero)
            {
                asked |= PostMessageW(window, close, IntPtr.Zero, IntPtr.Zero);
            }

            return true;
        }, IntPtr.Zero);
        return asked;
    }

    private sealed class Program : IProgram
    {
        private readonly SafeProcessHandle _handle;
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly RegisteredWaitHandle _watch;
        private readonly Waitable _waitable;

        private readonly Func<int, bool> _closeWindows;

        public Program(int id, SafeProcessHandle handle, Func<int, bool> closeWindows)
        {
            _closeWindows = closeWindows;
            Id = id;
            _handle = handle;
            Started = GetProcessTimes(handle, out long started, out _, out _, out _) ? DateTime.FromFileTimeUtc(started) : default;
            _waitable = new Waitable(handle);
            _watch = ThreadPool.RegisterWaitForSingleObject(_waitable, (_, _) => _ended.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
        }

        public int Id { get; }
        public DateTime Started { get; }
        public string CommandLine => FromStartSettings(0x70);
        public string Folder => FromStartSettings(0x38);
        public bool HasEnded => WaitForSingleObject(_handle, 0) == 0;
        public int? ExitCode => HasEnded && GetExitCodeProcess(_handle, out int code) ? code : null;
        public Task Ended => _ended.Task;

        public bool Pause() => NtSuspendProcess(_handle) == 0;

        public void Resume() => _ = NtResumeProcess(_handle);

        // Ending it with code 0 keeps a launcher from calling it a crash.
        public void End() => _ = TerminateProcess(_handle, 0);

        public bool AskToClose() => _closeWindows(Id);

        // Windows keeps what a program was started with in the program's own memory. This reads one text from there: its
        // length in bytes, then where it is.
        private string FromStartSettings(int offset)
        {
            var basic = new IntPtr[6];
            if (NtQueryInformationProcess(_handle, 0, basic, basic.Length * IntPtr.Size, out _) != 0
                || Read(basic[1] + 0x20, 8) is not { } settings || Read((IntPtr)BitConverter.ToInt64(settings) + offset, 16) is not { } text)
            {
                return "";
            }

            int length = BitConverter.ToUInt16(text);
            return length > 0 && Read((IntPtr)BitConverter.ToInt64(text, 8), length) is { } letters ? System.Text.Encoding.Unicode.GetString(letters) : "";
        }

        private byte[]? Read(IntPtr from, int size)
        {
            var data = new byte[size];
            return ReadProcessMemory(_handle, from, data, size, out var read) && read == size ? data : null;
        }

        public void Dispose()
        {
            _watch.Unregister(null);
            _waitable.Dispose();
            _handle.Dispose();
        }

        private sealed class Waitable : WaitHandle
        {
            public Waitable(SafeProcessHandle process) => SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), false);
        }
    }

    private delegate bool EachWindow(IntPtr window, IntPtr extra);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int code);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint code);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long started, out long ended, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr from, [Out] byte[] to, nint size, out nint read);

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(SafeProcessHandle process);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(SafeProcessHandle process);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int what, [Out] IntPtr[] answer, int size, out int written);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EachWindow each, IntPtr extra);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint which);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
}
