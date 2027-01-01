using System.Text.Json;
using Theseus.Core.Backups;
using Theseus.Core.Guarding;
using Theseus.Core.Protecting;
using Theseus.Core.Scanning;
using Theseus.Core.Settings;
using Theseus.Core.Talk;
using Theseus.Core.Updating;
using Theseus.UI;

namespace Theseus.Pictures;

/// <summary>A pretend service with the names, dates and numbers from the drawings. It remembers everything it was asked.</summary>
internal sealed class Examples : IBrain
{
    public static readonly DateTime Now = new(2026, 12, 29, 17, 45, 0, DateTimeKind.Local);

    private const string Mods = @"C:\Users\You\AppData\Roaming\.minecraft\mods", More = @"D:\Test world\mods";

    public bool Connected => true;
    public event Action<bool>? ConnectionChanged;
    public event Action<string, JsonElement?>? Heard;

    public List<string> Asked { get; } = [];
    public AppSettings Settings { get; set; } = new() { ModsFolders = [Mods, More], DownloadFolders = [@"C:\Users\You\Downloads"] };
    public Dictionary<string, object?> Answers { get; } = [];

    private static DateTime On(int month, int day, int hour = 12, int minute = 0) => new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Local).ToUniversalTime();

    private static ModView Mod(string name, string version, DateTime added, ModRating rating = ModRating.Clean) => new()
    {
        Sha256 = name.Replace(" ", "").ToLowerInvariant(), Name = name, File = name + ".jar", Path = Mods + "\\" + name + ".jar", Folder = Mods, Version = version, Rating = rating, Scanner = new("Nothing found", false), Modrinth = new("Official file", false), Engines = 72,
        CameFrom = "modrinth.com", Added = added, LastScan = On(12, 29, 9)
    };

    private static ModUpdate Update(string name, string from, string to) => new()
    {
        Path = Mods + "\\" + name + ".jar", Name = name, From = from, To = to, Version = new ModVersion { Project = "Example", Id = "Example2", Number = to, Published = On(12, 26), FileName = name + "-2.jar" }
    };

    public static readonly ModView Storage = Mod("Example Storage", "5.0.2", On(12, 29, 16, 12), ModRating.Suspicious) with
    {
        Held = true, Why = HoldReason.TwoMethods, Methods = 2, Reasons = ["Can download and run other code", "1 of 72 engines flagged it"], Scanner = new("Can download and run other code", true), EnginesFlagged = 1, CameFrom = "Downloads folder"
    };

    public static readonly ModView Bad = Mod("Example Mod", "", On(12, 29, 15, 42), ModRating.Dangerous) with
    {
        Path = "", Folder = "", Threat = "Password stealer", ThreatDoes = "It tries to steal your saved passwords and logins.", ThreatMayHaveDone = "It may have stolen your passwords or other information.", Methods = 2, EnginesFlagged = 5, Scanner = new("Reads saved logins, then sends them to a website", true),
        Modrinth = new("No record of it", true), CameFrom = "Downloads folder"
    };

    public static readonly ModView Weak = Mod("Example Mod", "1.0", On(12, 29, 15, 42), ModRating.Suspicious) with { Methods = 1, Reasons = ["It can download extra files"], Scanner = new("It can download extra files", true), CameFrom = "Downloads folder" };

    public static readonly ModView Two = Weak with { Held = true, Methods = 2, Reasons = ["It can download extra files", "No record of it"], Modrinth = new("No record of it", true) };

    public IReadOnlyList<ModView> Installed { get; set; } =
    [
        Storage, Mod("Example Minimap", "2.4.1", On(12, 28)) with { IsUpdate = true, Update = Update("Example Minimap", "2.4.1", "2.5.0"), OldId = "old", OldVersion = "2.4.0" }, Mod("Example Shaders", "1.8.0", On(12, 12)),
        Mod("Example Animals", "3.1.0", On(12, 3), ModRating.Trusted), Mod("Example Weather", "1.2.7", On(12, 3)) with { Update = Update("Example Weather", "1.2.7", "1.3.0") }, Mod("Example Library", "0.9.4", On(11, 28)), Mod("Example Building", "4.4.0", On(11, 28))
    ];

    public StatusAnswer Status { get; set; } = new()
    {
        Version = "1.0", SelfProtection = true, Firewall = true, Methods = new Dictionary<string, string> { ["Theseus scanner"] = "Working", ["VirusTotal"] = "Working", ["Modrinth records"] = "Working" },
        Installed = 87, LastFullScan = On(12, 27), NextScan = On(1, 3).AddYears(1), InQuarantine = 3, Held = 1, HasVirusTotalKey = true, VirusTotalKeyWorks = true, SiteDates = new Dictionary<string, DateTime> { ["example.com"] = On(12, 28) },
        Attention = [Weak with { Held = true, Reasons = ["Can download files"] }]
    };

    public QuarantineView[] Quarantine { get; set; } =
    [
        new("1", "Example Mod", On(12, 29, 15, 42), false, false, Bad with { Modrinth = new("No record of it", false) }, ["Example Storage"]), new("2", "Second Example", On(12, 28, 19), false, false, Bad with { Name = "Second Example", Threat = "Downloads hidden files" }, []),
        new("3", "Third Example", On(12, 21), false, false, Bad with { Name = "Third Example", Threat = "Fake copy of another mod" }, [])
    ];

    public ScanView Scan { get; set; } = new();

    public static readonly ScanView Running = new()
    {
        Kind = "Full scan", All = 87, Done = 52, Current = "Example Mod", SecondsLeft = 600, Clean = 50, Suspicious = 1, Dangerous = 1,
        Results = [Bad with { Name = "Second Example" }, Weak with { Name = "Third Example", Path = "x" }]
    };

    private static HistoryLine Line(DateTime when, string name, HistoryColor color, string text) => new(when, name.StartsWith("Weekly", StringComparison.Ordinal) ? "" : name.Replace(" ", "").ToLowerInvariant(), name, color, text);

    public Task<T?> Ask<T>(string what, object? data = null, int timeout = 20000)
    {
        Asked.Add(what + (data is null ? "" : " " + JsonSerializer.Serialize(data)));
        object? answer = Answers.TryGetValue(what, out object? own) ? own : what switch
        {
            Commands.Settings => Settings,
            Commands.SetSettings => Settings = (AppSettings)data!,
            Commands.Status => Status,
            Commands.Mods => Installed,
            Commands.Mod => Installed.Concat([Bad, Weak]).FirstOrDefault(m => m.Sha256 == ((ModChoice)data!).Sha256),
            Commands.Quarantine => Quarantine,
            Commands.ScanProgress => Scan,
            Commands.ScanTime => new ScanTimeAnswer(87, 1500),
            Commands.AskedFiles => Array.Empty<AskedView>(),
            Commands.History => new[]
            {
                Line(On(12, 29, 16, 12), "Example Storage", HistoryColor.Orange, "Suspicious. Held until you choose."), Line(On(12, 29, 16, 10), "Example Minimap", HistoryColor.Green, "Scanned. Clean."), Line(On(12, 29, 9, 5), "Weekly scan", HistoryColor.Green, "87 mods scanned. Nothing new."),
                Line(On(12, 28, 19, 48), "Example Weather", HistoryColor.Red, "Dangerous. Moved to Quarantine."), Line(On(12, 28, 18, 30), "Example Shaders", HistoryColor.Green, "Updated to 1.8.0. Clean."), Line(On(12, 28, 18, 2), "Example Animals", HistoryColor.Gold, "You chose to trust it."),
                Line(On(12, 27, 13, 15), "Example Library", HistoryColor.Green, "Scanned. Clean.")
            },
            Commands.Backups => new[] { Copy(On(12, 29, 17, 40), 0), Copy(On(12, 28, 21, 12), 2), Copy(On(12, 27, 16, 5), 14) },
            Commands.Usage => new UsageNow(0.1, 34, [.. Enumerable.Range(0, 30).Select(i => new UsagePoint(Now.AddMinutes(i * 2), i is >= 8 and <= 11 ? new[] { 3.5, 4.5, 4, 3 }[i - 8] : 0.2, i is >= 8 and <= 11 ? new[] { 120.0, 140, 132, 110 }[i - 8] : i == 12 ? 60 : 34, i is >= 8 and <= 11 ? "a scan" : ""))]),
            Commands.Parts => new PartsAnswer([.. Parts.All.Select(p => new PartView(p, "x", p.Name.StartsWith("Minecraft Mod", StringComparison.Ordinal)))], On(12, 29, 9), ""),
            Commands.Recommended => Settings.WithRecommendedProtection(),
            Commands.SelfTest => new[] { new TestStep("Made a harmless fake mod", true), new TestStep("The Theseus scanner read it", true), new TestStep("It was recognized as dangerous", true), new TestStep("It was secured, and the secured copy can't run", true), new TestStep("The fake mod was deleted", true) },
            Commands.Packs => new[] { new FoundPack("CurseForge", "Example pack", @"C:\x\mods") },
            Commands.Report or Commands.CrashPack or Commands.PartsDetails => "Theseus 1.0\nWindows 10.0",
            Commands.BackUpNow => 1,
            _ => typeof(T) == typeof(bool) || typeof(T) == typeof(object) ? true : null
        };

        // Through JSON and back, the way it comes from the real service.
        return Task.FromResult(Message.Unpack<T>(Message.Pack(answer)));
    }

    private static CopyAnswer Copy(DateTime when, int different) => new(new SettingsCopy { Id = when.ToString("dd"), Game = @"C:\Users\You\AppData\Roaming\.minecraft", When = when }, different);

    public void Say(string what) => Heard?.Invoke(what, null);

    public void Leave() => ConnectionChanged?.Invoke(false);

    // ---- notifications

    public static Notice Notice(NoticeKind kind, ModView? mod = null, params (string Name, string Value)[] facts) => new()
    {
        Key = "x", Kind = kind, Mods = mod is null ? [] : [mod.Sha256], When = On(12, 29, 15, 42), Folder = Mods, Facts = facts.ToDictionary(f => f.Name, f => f.Value)
    };

    public static readonly WaitView Wait = new([Weak], 20, 0.65, false, false);
}
