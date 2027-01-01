using System.Text;
using Theseus.Core.Guarding;
using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>
/// Reads test mods, which are plain text files. Their words say what the scanner should find: DANGEROUS, KNOWN (exact known
/// malware), WEAK, REVIEW, BROKEN (can't be read) and NOTAMOD. "gives=a" and "needs=b" are mod IDs.
/// </summary>
internal sealed class PretendReader : IModReader
{
    public int Reads;

    public string RulesVersion { get; set; } = "1";

    /// <summary>A word that the rules suddenly find serious.</summary>
    public string NewRuleName { get; set; } = "new-rule";
    public string? NewRule { get; set; }

    /// <summary>Stands still while it's reading until this is set.</summary>
    public ManualResetEventSlim Go { get; } = new(true);

    public bool IsMod(PrivateCopy copy, CancellationToken stop = default) => !File.ReadAllText(copy.File).Contains("NOTAMOD");

    public IReadOnlyDictionary<string, string> Language(PrivateCopy copy, CancellationToken stop = default) => new Dictionary<string, string>();

    public void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default)
    {
        Go.Wait(stop);
        Interlocked.Increment(ref Reads);
        string text = File.ReadAllText(copy.File);
        if (text.Contains("BROKEN"))
        {
            record.Read = record.Read == ReadState.NotYet ? ReadState.FailedOnce : ReadState.CannotRead;
            return;
        }

        List<string> Ids(string start) => [.. text.Split([' ', '\n']).Where(w => w.StartsWith(start, StringComparison.Ordinal)).Select(w => w[start.Length..])];
        record.Read = ReadState.Read;
        (record.Gives, record.Needs, record.ModIds) = (Ids("gives="), Ids("needs="), Ids("gives="));
        record.KnownMalware = text.Contains("KNOWN");
        record.OwnFlags = text.Contains("DANGEROUS") || text.Contains("KNOWN") ? [new Flag(ScanMethod.TheseusScanner, true, false, "test", "Steals saved passwords")]
            : text.Contains("REVIEW") ? [new Flag(ScanMethod.TheseusScanner, false, true, "test", "Names something thieves look for")]
            : text.Contains("WEAK") ? [new Flag(ScanMethod.TheseusScanner, false, false, "test", "Can download extra files")] : [];
        if (NewRule is not null && text.Contains(NewRule))
        {
            record.OwnFlags.Add(new Flag(ScanMethod.TheseusScanner, true, false, "new", "Found by a new rule") { Rules = [NewRuleName] });
        }

        // "can=Internet", "lib=name/Ability", "v=2.0", and "code=a-b" for a mod made of the code of a and of b
        (record.Abilities, record.Version, record.Hosts) = (Ids("can="), Ids("v=").FirstOrDefault() ?? "", Ids("host="));
        record.Libraries = [.. Ids("lib=").Select(l => l.Split('/')).Select(l => new Library(l[0], l[0] + l[1], [l[1]]))];
        record.Shapes = [.. Ids("code=").SelectMany(c => c.Split('-')).SelectMany(c => Enumerable.Range(0, 20).SelectMany(i => System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(c + i)).Take(8)))];
    }
}

/// <summary>A pretend PC: a mods folder, a Downloads folder, a pretend internet, and Theseus watching over them.</summary>
internal sealed class TestPc : IDisposable
{
    private readonly string _root;

    /// <param name="work">A folder for pretend PCs.</param>
    /// <param name="installed">Theseus already looked at the empty mods folder once.</param>
    /// <param name="settings">The defaults when left out.</param>
    /// <param name="again">The folder of a pretend PC that was used before, such as after a power cut.</param>
    public TestPc(string work, bool installed = true, GuardSettings? settings = null, string? again = null)
    {
        _root = again ?? Path.Combine(work, "pc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Mods);
        Directory.CreateDirectory(Downloads);
        Directory.CreateDirectory(Data);
        Settings = (settings ?? new GuardSettings()) with { ModsFolders = [Mods], DownloadFolders = [Downloads] };
        if (installed)
        {
            Start();
            Run();
        }
    }

    public string Root => _root;
    public string Game => Path.Combine(_root, "game");
    public string Mods => Path.Combine(Game, "mods");
    public string Downloads => Path.Combine(_root, "Downloads");
    public string Data => Path.Combine(_root, "data");
    public GuardSettings Settings { get; set; }
    public PretendReader Reader { get; } = new();

    /// <summary>Set before <see cref="Start"/>: something else than the pretend reader, such as the real mod opener.</summary>
    public IModReader? RealReader { get; set; }

    /// <summary>Set before <see cref="Start"/>: time passes by itself, and <see cref="ModKeeper.Run"/> does the work.</summary>
    public bool RealTime { get; set; }

    /// <summary>Set before <see cref="Start"/>: asks the real Modrinth.</summary>
    public bool RealInternet { get; set; }
    public PretendClock Clock { get; } = new(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));
    public List<string> Log { get; } = [];
    public List<Notice> Told { get; } = [];
    public ModKeeper Keeper { get; private set; } = null!;

    /// <summary>What VirusTotal answers for everything: 200, 503, 401 or 429.</summary>
    public int VirusTotalCode { get; set; } = 200;
    public int ModrinthCode { get; set; } = 200;

    /// <summary>How many engines flag a file, or null when VirusTotal has never seen it.</summary>
    public Dictionary<string, int?> Engines { get; } = [];
    public HashSet<string> NotOnModrinth { get; } = [];
    public List<string> Asked { get; } = [];

    /// <summary>The versions of mods that are on the pretend Modrinth.</summary>
    public PretendModrinth Modrinth { get; } = new();
    public string? CurseForgeKey { get; set; }
    public bool Playing { get; set; }

    public ModKeeper Start()
    {
        Keeper?.Dispose();
        var key = MasterKey.Open(Data);
        var web = RealInternet ? new Web() : new Web(new PretendInternet(Answer));
        TimeProvider clock = RealTime ? TimeProvider.System : Clock;
        Keeper = new ModKeeper(Data, key, RealReader ?? Reader, new VirusTotal(web, new SealedTable<VirusTotalUse>(Path.Combine(Data, "vt.txt"), key.For("vt")), () => "k", clock),
            new ModRecords(web, () => null, clock), () => Settings, l => { lock (Log) { Log.Add(l); } }, clock, new Theseus.Core.Updating.UpdateSource(web, () => CurseForgeKey)) { Playing = () => Playing };
        Keeper.NoticeChanged += Told.Add;
        return Keeper;
    }

    private (int, string) Answer(HttpRequestMessage question)
    {
        string address = question.RequestUri!.ToString(), last = question.RequestUri.Segments[^1];
        if (Modrinth.Answer(question) is { } about)
        {
            return about;
        }

        if (question.RequestUri.Host == "www.virustotal.com")
        {
            lock (Asked)
            {
                Asked.Add(last);
            }

            int? engines = Engines.GetValueOrDefault(last, 0);
            return VirusTotalCode != 200 ? (VirusTotalCode, "") : engines is null ? (404, "")
                : (200, $"{{\"data\":{{\"attributes\":{{\"last_analysis_stats\":{{\"malicious\":{engines},\"suspicious\":0,\"undetected\":{70 - engines},\"harmless\":0}}}}}}}}");
        }

        return ModrinthCode != 200 ? (ModrinthCode, "") : NotOnModrinth.Contains(last) ? (404, "")
            : (200, "{\"project_id\":\"Known1\",\"published\":\"2020-01-01T00:00:00Z\",\"downloads\":100000}");
    }

    /// <summary>Lets time pass and everything finish. Two seconds go by in each round.</summary>
    public void Run(int rounds = 12)
    {
        for (int i = 0; i < rounds; i++)
        {
            Clock.Now += TimeSpan.FromSeconds(2);
            Keeper.LookNow();
            Keeper.Step();
            Keeper.Jobs().Wait();
        }

        Keeper.Step();
    }

    public string Put(string name, string content, string? folder = null)
    {
        string path = Path.Combine(folder ?? Mods, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public static string Sha(string content) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    public string[] InMods => [.. Directory.GetFiles(Mods, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Mods, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    public string[] InDownloads => [.. Directory.GetFiles(Downloads).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];
    public QuarantinedMod[] InQuarantine => Keeper.Show((_, _, q) => q.All.ToArray());
    public HeldMod[] Held => Keeper.Show((_, h, _) => h.All.ToArray());
    public Notice[] Notices => Keeper.Show((m, _, _) => m.Notices.ToArray());
    public string LockedCopies => string.Join(", ", Directory.GetFiles(Path.Combine(Data, "quarantine"), "*.locked").Select(Path.GetFileName));

    public string State => $"mods: {string.Join(", ", InMods)}; Downloads: {string.Join(", ", InDownloads)}; Quarantine: {string.Join(", ", InQuarantine.Select(q => q.Name + " " + q.Stage))}; notices: {string.Join(", ", Notices.Select(n => n.Kind))}; log: {string.Join(" | ", Log.TakeLast(8))}";

    public bool Has(string content, string name) => File.Exists(Path.Combine(Mods, name)) && File.ReadAllText(Path.Combine(Mods, name)) == content;

    public void Dispose() => Keeper?.Dispose();
}
