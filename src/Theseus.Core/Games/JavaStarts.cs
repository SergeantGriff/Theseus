using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Theseus.Core.Games;

/// <summary>
/// Windows itself reports every program that starts. This listens for java.exe and javaw.exe, so Theseus never has to keep
/// looking for them. It needs the service's rights. The idea is Rempart's (EtwHub); this one listens to a single thing.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class JavaStarts : IDisposable
{
    private const int Settings = 120, Log = 448;
    private static readonly Guid Programs = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716"); // Microsoft-Windows-Kernel-Process

    public static int Mode = 0x100 | 0x10, FlushEvery = 100, FlushByHand = 0;
    private Timer? _flush;
    private readonly string _name;
    private readonly Action<int> _started;
    private readonly Action<string> _log;
    private readonly EachEvent _each;
    private readonly ulong _session, _reading;
    private readonly Thread _thread;
    private volatile bool _ended;

    /// <param name="name">What the listening is called in Windows. There can only be one with each name.</param>
    /// <param name="started">Gets the program's number. It has to return quickly.</param>
    public JavaStarts(string name, Action<int> started, Action<string> log)
    {
        _name = name;
        _started = started;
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
            var programs = Programs;
            Check(EnableTraceEx2(_session, ref programs, 1, 4, 0x10, 0, 0, IntPtr.Zero));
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
                _log($"Windows stopped reporting new programs ({result})");
            }
        })
        { IsBackground = true, Name = "Theseus, new programs", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        if (FlushByHand > 0)
        {
            _flush = new Timer(_ => { IntPtr s = MakeSettings(); _ = ControlTraceW(_session, null, s, 3); Marshal.FreeHGlobal(s); }, null, FlushByHand, FlushByHand);
        }
    }

    /// <summary>False when Windows stopped reporting. Then it has to be started again.</summary>
    public bool Works => !_ended;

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
        Marshal.WriteInt32(settings, 64, Mode); // as it happens, and the next number is in thousandths of a second
        Marshal.WriteInt32(settings, 68, FlushEvery);
        Marshal.WriteInt32(settings, 116, Settings);
        return settings;
    }

    private void Each(IntPtr record)
    {
        try
        {
            // Event 1 is a program that starts. It begins with the program's number and also holds the path of its file.
            int size = (ushort)Marshal.ReadInt16(record, 86);
            if (Marshal.ReadInt16(record, 40) != 1 || size < 8)
            {
                return;
            }

            IntPtr data = Marshal.ReadIntPtr(record, 96);
            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            if (IsJava(bytes))
            {
                _started(BitConverter.ToInt32(bytes, 0));
            }
        }
        catch (Exception ex)
        {
            _log("a new program couldn't be looked at: " + ex.Message);
        }
    }

    // The parts in front of the path differ between versions of Windows, so it looks for the end of the path anywhere.
    internal static bool IsJava(byte[] data)
    {
        foreach (int start in new[] { 0, 1 })
        {
            string text = Encoding.Unicode.GetString(data, start, (data.Length - start) & ~1);
            if (text.Contains("\\java.exe\0", StringComparison.OrdinalIgnoreCase) || text.Contains("\\javaw.exe\0", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
        _flush?.Dispose();
        End(_session);
        _ = CloseTrace(_reading);
        _thread.Join(TimeSpan.FromSeconds(5));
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
