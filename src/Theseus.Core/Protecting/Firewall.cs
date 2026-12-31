using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Theseus.Core.Protecting;

/// <summary>A rule of another program that cuts Theseus off from the internet.</summary>
/// <param name="Name">What that program called its rule.</param>
/// <param name="Program">Which Theseus program it's aimed at.</param>
public sealed record ForeignBlock(string Name, string Program);

/// <summary>
/// The firewall for Theseus, and for nothing else. Nothing can connect in to any Theseus program. Only the service goes
/// online, and only encrypted (port 443) or to look up a site's address. The rules live in Windows itself, but only as long
/// as the service runs, so they can never leave the PC without internet. Adapted from Rempart's WfpSession and WfpNative.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Firewall : IDisposable
{
    private const uint Block = 0x1001, Allow = 0x1002;
    private const int Equal = 0, Byte = 1, Number16 = 2, Number64 = 4, Blob = 12;

    private static readonly Guid
        Out4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82"), Out6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"),
        In4 = new("e1cd9fe7-f4b5-4273-96c0-592e487b8650"), In6 = new("a3b42c97-9f04-4672-b87e-cee9c483257f"),
        ByProgram = new("d78e1e87-8644-4ea5-9437-d809ecefc971"), ByProtocol = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7"),
        ByRemotePort = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");

    private readonly Lock _gate = new();
    private readonly string _online;
    private readonly List<string> _all;
    private readonly List<ulong> _rules = [];
    private readonly Dictionary<string, string> _programs = new(StringComparer.OrdinalIgnoreCase); // the name Windows uses, and the path
    private IntPtr _engine;
    private Guid _layer;

    /// <param name="online">The only program that may go online.</param>
    /// <param name="offline">The ones that may not.</param>
    public Firewall(string online, IEnumerable<string> offline)
    {
        _online = online;
        _all = [online, .. offline];
    }

    public bool IsOn => _engine != IntPtr.Zero;

    /// <summary>The numbers Windows gave the rules.</summary>
    internal IReadOnlyList<ulong> Rules => _rules;

    /// <summary>Puts every rule in place, all or none. Throws when Windows refuses.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (IsOn)
            {
                return;
            }

            _engine = OpenEngine(temporary: true);
            try
            {
                _layer = Guid.NewGuid();
                IntPtr name = Marshal.StringToHGlobalUni("Theseus");
                try
                {
                    var layer = new SubLayer { Key = _layer, Name = name, About = name, Weight = 0x7FFE };
                    Check(FwpmSubLayerAdd0(_engine, ref layer, IntPtr.Zero));
                }
                finally
                {
                    Marshal.FreeHGlobal(name);
                }

                PutRules();
            }
            catch
            {
                Stop();
                throw;
            }
        }
    }

    /// <summary>Takes every rule away.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (IsOn)
            {
                _ = FwpmEngineClose0(_engine); // Windows removes the rules together with the session
                _engine = IntPtr.Zero;
                _rules.Clear();
            }
        }
    }

    /// <summary>
    /// Puts the rules back when something took one away, and starts when it couldn't start before, because Windows' own part
    /// for it wasn't ready yet. True when something had taken a rule away.
    /// </summary>
    public bool Repair()
    {
        lock (_gate)
        {
            if (!IsOn)
            {
                Start();
                return false;
            }

            if (_rules.TrueForAll(IsThere))
            {
                return false;
            }

            Stop();
            Start();
            return true;
        }
    }

    private bool IsThere(ulong id)
    {
        uint code = FwpmFilterGetById0(_engine, id, out IntPtr rule);
        if (code == 0)
        {
            FwpmFreeMemory0(ref rule);
        }

        return code == 0; // anything else means that it's gone, or that Windows started its own part for this again
    }

    private void PutRules()
    {
        Check(FwpmTransactionBegin0(_engine, 0));
        bool done = false;
        _rules.Clear();
        _programs.Clear();
        try
        {
            foreach (string program in _all.Where(File.Exists)) // one that's missing can't go online either
            {
                Check(FwpmGetAppIdFromFileName0(program, out IntPtr id));
                try
                {
                    _programs[TextOf(id)] = program;
                    foreach (var (way, incoming) in new[] { (Out4, false), (Out6, false), (In4, true), (In6, true) })
                    {
                        if (!incoming && program == _online)
                        {
                            Add(way, id, Allow, 2, tcp: true, port: 443);
                            Add(way, id, Allow, 2, tcp: true, port: 53);
                            Add(way, id, Allow, 2, tcp: false, port: 53);
                        }

                        Add(way, id, Block, 1, null, 0);
                    }
                }
                finally
                {
                    FwpmFreeMemory0(ref id);
                }
            }

            Check(FwpmTransactionCommit0(_engine));
            done = true;
        }
        finally
        {
            if (!done)
            {
                _ = FwpmTransactionAbort0(_engine);
            }
        }
    }

    private void Add(Guid way, IntPtr program, uint action, ulong weight, bool? tcp, ushort port)
    {
        int size = Marshal.SizeOf<Condition>();
        IntPtr conditions = Marshal.AllocHGlobal(size * 3), order = Marshal.AllocHGlobal(8), name = Marshal.StringToHGlobalUni("Theseus");
        try
        {
            uint count = 0;
            void If(Guid what, int type, ulong value) => Marshal.StructureToPtr(new Condition { What = what, Match = Equal, Type = type, Value = value }, conditions + (size * (int)count++), false);
            If(ByProgram, Blob, (ulong)program);
            if (tcp is { } isTcp)
            {
                If(ByProtocol, Byte, isTcp ? 6u : 17u);
                If(ByRemotePort, Number16, port);
            }

            Marshal.WriteInt64(order, (long)weight);
            var rule = new Rule
            {
                Key = Guid.NewGuid(), Name = name, About = name, Way = way, Layer = _layer, WeightType = Number64, Weight = (ulong)order,
                Count = count, Conditions = conditions, Action = action
            };
            Check(FwpmFilterAdd0(_engine, ref rule, IntPtr.Zero, out ulong id));
            _rules.Add(id);
        }
        finally
        {
            Marshal.FreeHGlobal(conditions);
            Marshal.FreeHGlobal(order);
            Marshal.FreeHGlobal(name);
        }
    }

    /// <summary>
    /// Rules of other programs that block the one Theseus program that goes online. That's how malware silences a security
    /// program without stopping it.
    /// </summary>
    public IReadOnlyList<ForeignBlock> ForeignBlocks()
    {
        var found = new List<ForeignBlock>();
        lock (_gate)
        {
            IntPtr engine = IsOn ? _engine : OpenEngine(temporary: true);
            try
            {
                string online = OnlineName();
                Check(FwpmFilterCreateEnumHandle0(engine, IntPtr.Zero, out IntPtr all));
                uint count;
                do
                {
                    Check(FwpmFilterEnum0(engine, all, 500, out IntPtr page, out count));
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr rule = Marshal.ReadIntPtr(page, i * 8);
                        if (Aims(rule, online))
                        {
                            IntPtr name = Marshal.ReadIntPtr(rule, 16);
                            found.Add(new ForeignBlock(name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(name) ?? "", _online));
                        }
                    }

                    if (page != IntPtr.Zero)
                    {
                        FwpmFreeMemory0(ref page);
                    }
                }
                while (count == 500);
                _ = FwpmFilterDestroyEnumHandle0(engine, all);
            }
            finally
            {
                if (engine != _engine)
                {
                    _ = FwpmEngineClose0(engine);
                }
            }
        }

        return [.. found.Distinct()];
    }

    private string OnlineName()
    {
        Check(FwpmGetAppIdFromFileName0(_online, out IntPtr id));
        string name = TextOf(id);
        FwpmFreeMemory0(ref id);
        return name;
    }

    // Offsets are the ones of the Rule below, the way Windows gives it back.
    private bool Aims(IntPtr rule, string program)
    {
        var way = Marshal.PtrToStructure<Guid>(rule + 64);
        if ((uint)Marshal.ReadInt32(rule, 128) != Block || (way != Out4 && way != Out6) || Marshal.PtrToStructure<Guid>(rule + 80) == _layer)
        {
            return false;
        }

        int count = Marshal.ReadInt32(rule, 112);
        IntPtr conditions = Marshal.ReadIntPtr(rule, 120);
        for (int i = 0; i < count; i++)
        {
            var condition = Marshal.PtrToStructure<Condition>(conditions + (i * 40));
            if (condition.What == ByProgram && condition.Type == Blob && condition.Match == Equal && condition.Value != 0
                && TextOf((IntPtr)condition.Value).Equals(program, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // A length and where the letters are.
    private static string TextOf(IntPtr blob) => Marshal.PtrToStringUni(Marshal.ReadIntPtr(blob, 8), Marshal.ReadInt32(blob) / 2).TrimEnd('\0');

    private static IntPtr OpenEngine(bool temporary)
    {
        IntPtr name = Marshal.StringToHGlobalUni("Theseus");
        try
        {
            var session = new Session { Name = name, About = name, Flags = temporary ? 1u : 0, Wait = 5000 };
            Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, ref session, out IntPtr engine));
            return engine;
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    private static void Check(uint code)
    {
        if (code != 0)
        {
            throw new InvalidOperationException($"Windows refused the firewall for Theseus (0x{code:X8})");
        }
    }

    public void Dispose() => Stop();

    /// <summary>Sites that Theseus asks, but that the PC's own list of addresses sends somewhere else.</summary>
    public static IReadOnlyList<string> RedirectedSites(string hostsFile, IEnumerable<string> sites)
    {
        try
        {
            var redirected = File.ReadLines(hostsFile).Take(200_000).Select(l => l.Split('#')[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                .Where(w => w.Length > 1).SelectMany(w => w.Skip(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. sites.Where(redirected.Contains)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // ---- Windows

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct Session
    {
        [FieldOffset(16)] public IntPtr Name;
        [FieldOffset(24)] public IntPtr About;
        [FieldOffset(32)] public uint Flags;
        [FieldOffset(36)] public uint Wait;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct SubLayer
    {
        [FieldOffset(0)] public Guid Key;
        [FieldOffset(16)] public IntPtr Name;
        [FieldOffset(24)] public IntPtr About;
        [FieldOffset(64)] public ushort Weight;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Condition
    {
        [FieldOffset(0)] public Guid What;
        [FieldOffset(16)] public int Match;
        [FieldOffset(24)] public int Type;
        [FieldOffset(32)] public ulong Value;
    }

    [StructLayout(LayoutKind.Explicit, Size = 200)]
    private struct Rule
    {
        [FieldOffset(0)] public Guid Key;
        [FieldOffset(16)] public IntPtr Name;
        [FieldOffset(24)] public IntPtr About;
        [FieldOffset(32)] public uint Flags;
        [FieldOffset(64)] public Guid Way;
        [FieldOffset(80)] public Guid Layer;
        [FieldOffset(96)] public int WeightType;
        [FieldOffset(104)] public ulong Weight;
        [FieldOffset(112)] public uint Count;
        [FieldOffset(120)] public IntPtr Conditions;
        [FieldOffset(128)] public uint Action;
        [FieldOffset(176)] public ulong Id;
    }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint kind, IntPtr who, ref Session session, out IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmEngineClose0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmSubLayerAdd0(IntPtr engine, ref SubLayer layer, IntPtr rights);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterAdd0(IntPtr engine, ref Rule rule, IntPtr rights, out ulong id);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterGetById0(IntPtr engine, ulong id, out IntPtr rule);

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmGetAppIdFromFileName0(string file, out IntPtr id);

    [DllImport("fwpuclnt.dll")]
    private static extern void FwpmFreeMemory0(ref IntPtr memory);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionCommit0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionAbort0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterCreateEnumHandle0(IntPtr engine, IntPtr what, out IntPtr all);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterEnum0(IntPtr engine, IntPtr all, uint most, out IntPtr page, out uint count);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterDestroyEnumHandle0(IntPtr engine, IntPtr all);
}
