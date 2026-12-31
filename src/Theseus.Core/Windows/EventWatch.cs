using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Theseus.Core.Windows;

/// <param name="By">The number of the program that did it.</param>
/// <param name="Data">What the event says. Its first four bytes are often the number of the program it's about.</param>
public readonly record struct WindowsEvent(Guid Source, int Id, int By, byte[] Data)
{
    public int About => Data.Length < 4 ? 0 : BitConverter.ToInt32(Data);

    /// <summary>
    /// The path of a program's file, somewhere in the data, or null. The parts in front of it differ between versions of
    /// Windows, so this looks for where the path starts.
    /// </summary>
    public string? ProgramPath()
    {
        const string start = "\\Device\\";
        foreach (int offset in new[] { 0, 1 })
        {
            string text = Encoding.Unicode.GetString(Data, offset, (Data.Length - offset) & ~1);
            int at = text.IndexOf(start, StringComparison.OrdinalIgnoreCase);
            if (at >= 0 && text.IndexOf('\0', at) is > 0 and var end)
            {
                return text[at..end];
            }
        }

        return null;
    }
}

/// <summary>One of Windows' own reporters, and which of its events to hear about.</summary>
public sealed record WindowsReporter(Guid Source, ulong Topics, params int[] Events)
{
    /// <summary>Every program that starts (Microsoft-Windows-Kernel-Process).</summary>
    public static readonly WindowsReporter ProgramStarts = new(new Guid("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716"), 0x10, 1);

    /// <summary>Every time a program ends another one (Microsoft-Windows-Kernel-Audit-API-Calls).</summary>
    public static readonly WindowsReporter ProgramKills = new(new Guid("e02a841c-75a3-4fa7-afc8-ae09cf9b7f23"), 0, 2);
}

/// <summary>
/// Windows itself reports what happens on the PC, a few hundredths of a second later. So Theseus never has to keep looking.
/// It needs the service's rights. The idea is Rempart's (EtwHub).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class EventWatch : IDisposable
{
    private const int Settings = 120, Log = 448;

    private readonly string _name;
    private readonly Action<WindowsEvent> _happened;
    private readonly Action<string> _log;
    private readonly EachEvent _each;
    private readonly ulong _session, _reading;
    private readonly Thread _thread;
    private volatile bool _ended;

    /// <param name="name">What the listening is called in Windows. There can only be one with each name.</param>
    /// <param name="happened">Gets each event. It has to return quickly.</param>
    public EventWatch(string name, Action<WindowsEvent> happened, Action<string> log, params WindowsReporter[] reporters)
    {
        _name = name;
        _happened = happened;
        _log = log;
        _each = Each;
        uint code = Begin(out _session);
        if (code == 183)
        {
            End(0); // left over from a Theseus that was stopped the hard way
            code = Begin(out _session);
        }

        Check(code);
        try
        {
            foreach (var reporter in reporters)
            {
                Listen(reporter);
            }

            IntPtr log_ = Marshal.AllocHGlobal(Log), text = Marshal.StringToHGlobalUni(name);
            try
            {
                Marshal.Copy(new byte[Log], 0, log_, Log);
                Marshal.WriteIntPtr(log_, 8, text);
                Marshal.WriteInt32(log_, 28, 0x100 | 0x10000000); // as it happens, in the newer form
                Marshal.WriteIntPtr(log_, 424, Marshal.GetFunctionPointerForDelegate(_each));
                _reading = OpenTraceW(log_);
                if (_reading == ulong.MaxValue)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
            finally
            {
                Marshal.FreeHGlobal(text);
                Marshal.FreeHGlobal(log_);
            }
        }
        catch
        {
            End(_session);
            throw;
        }

        _thread = new Thread(() =>
        {
            uint result = ProcessTrace([_reading], 1, IntPtr.Zero, IntPtr.Zero);
            if (!_ended)
            {
                _ended = true;
                _log($"Windows stopped reporting to {_name} ({result})");
            }
        })
        { IsBackground = true, Name = _name, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>False when Windows stopped reporting. Then it has to be started again.</summary>
    public bool Works => !_ended;

    private void Listen(WindowsReporter reporter)
    {
        // The filter keeps everything else from even reaching Theseus: a yes, the number of events, and which ones.
        int size = 4 + (2 * reporter.Events.Length);
        IntPtr block = Marshal.AllocHGlobal(48 + 16 + size), what = block + 48, events = what + 16;
        try
        {
            Marshal.Copy(new byte[48 + 16 + size], 0, block, 48 + 16 + size);
            Marshal.WriteByte(events, 1);
            Marshal.WriteInt16(events, 2, (short)reporter.Events.Length);
            for (int i = 0; i < reporter.Events.Length; i++)
            {
                Marshal.WriteInt16(events, 4 + (2 * i), (short)reporter.Events[i]);
            }

            Marshal.WriteIntPtr(what, events);
            Marshal.WriteInt32(what, 8, size);
            Marshal.WriteInt32(what, 12, unchecked((int)0x80000200));
            Marshal.WriteInt32(block, 2);
            Marshal.WriteIntPtr(block, 32, what);
            Marshal.WriteInt32(block, 40, 1);
            var source = reporter.Source;
            Check(EnableTraceEx2(_session, ref source, 1, 4, reporter.Topics, 0, 0, block));
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }
    }

    private uint Begin(out ulong session)
    {
        IntPtr settings = MakeSettings();
        try
        {
            return StartTraceW(out session, _name, settings);
        }
        finally
        {
            Marshal.FreeHGlobal(settings);
        }
    }

    private void End(ulong session)
    {
        IntPtr settings = MakeSettings();
        try
        {
            _ = ControlTraceW(session, _name, settings, 1);
        }
        finally
        {
            Marshal.FreeHGlobal(settings);
        }
    }

    private IntPtr MakeSettings()
    {
        int size = Settings + ((_name.Length + 1) * 2);
        IntPtr settings = Marshal.AllocHGlobal(size);
        Marshal.Copy(new byte[size], 0, settings, size);
        Marshal.WriteInt32(settings, 0, size);
        Marshal.WriteInt32(settings, 40, 1); // the precise clock
        Marshal.WriteInt32(settings, 44, 0x00020000);
        Marshal.WriteInt32(settings, 48, 16); // small buffers of 16 KB: only a few programs start each second
        Marshal.WriteInt32(settings, 52, 4);
        Marshal.WriteInt32(settings, 56, 16);

        // As it happens, with one list for all processors, and the wait below in thousandths of a second. With a list for each
        // processor it takes twice as long. Without the last one it takes whole seconds, and Minecraft has its mods by then.
        Marshal.WriteInt32(settings, 64, 0x100 | 0x10000000 | 0x10);
        Marshal.WriteInt32(settings, 68, 20);
        Marshal.WriteInt32(settings, 116, Settings);
        return settings;
    }

    private void Each(IntPtr record)
    {
        try
        {
            int size = (ushort)Marshal.ReadInt16(record, 86);
            var data = new byte[size];
            if (size > 0)
            {
                Marshal.Copy(Marshal.ReadIntPtr(record, 96), data, 0, size);
            }

            _happened(new WindowsEvent(Marshal.PtrToStructure<Guid>(record + 24), (ushort)Marshal.ReadInt16(record, 40), Marshal.ReadInt32(record, 12), data));
        }
        catch (Exception ex)
        {
            _log("an event couldn't be looked at: " + ex.Message);
        }
    }

    private static void Check(uint code)
    {
        if (code != 0)
        {
            throw new Win32Exception((int)code);
        }
    }

    public void Dispose()
    {
        _ended = true;
        End(_session);
        _ = CloseTrace(_reading);
        if (Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EachEvent(IntPtr record);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong session, string name, IntPtr settings);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong session, string? name, IntPtr settings, uint what);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(ulong session, ref Guid provider, uint what, byte level, ulong any, ulong all, uint timeout, IntPtr more);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTraceW(IntPtr log);

    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong[] logs, uint count, IntPtr from, IntPtr to);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong log);
}
