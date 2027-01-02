using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Theseus.Core.Talk;

/// <summary>One message between the window and the service. Adapted from Rempart's IpcProtocol.</summary>
public sealed class Message
{
    /// <summary>"req" asks, "res" answers, and "evt" is something the service says by itself.</summary>
    public string T { get; set; } = "req";
    public int Id { get; set; }
    public string Cmd { get; set; } = "";
    public JsonElement? Data { get; set; }
    public bool Ok { get; set; } = true;
    public string? Err { get; set; }

    /// <summary>The channel only exists on this PC. It can't be reached over a network.</summary>
    public const string Channel = "Theseus.Control.v1";

    private const int Most = 16 << 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static JsonElement? Pack(object? value) => value is null ? null : JsonSerializer.SerializeToElement(value, value.GetType(), Json);

    public static T? Unpack<T>(JsonElement? data) => data is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } e ? e.Deserialize<T>(Json) : default;

    public static async Task Write(Stream to, Message message, CancellationToken stop)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, Json), all = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(all, body.Length);
        body.CopyTo(all, 4);
        await to.WriteAsync(all, stop).ConfigureAwait(false);
        await to.FlushAsync(stop).ConfigureAwait(false);
    }

    /// <summary>The next message, or null when the other side is gone.</summary>
    public static async Task<Message?> Read(Stream from, CancellationToken stop)
    {
        var size = new byte[4];
        if (await from.ReadAtLeastAsync(size, 4, false, stop).ConfigureAwait(false) < 4)
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(size);
        if (length is <= 0 or > Most)
        {
            throw new InvalidDataException("a message of an impossible size");
        }

        var body = new byte[length];
        return await from.ReadAtLeastAsync(body, length, false, stop).ConfigureAwait(false) < length ? null : JsonSerializer.Deserialize<Message>(body, Json);
    }
}

/// <summary>What the window can ask, and what the service says by itself.</summary>
public static class Commands
{
    public const string Status = "status";
    public const string Settings = "settings", SetSettings = "settings.set", SetKey = "key.set";
    public const string Notices = "notices", CloseNotice = "notice.close";
    public const string UseAnyway = "mod.use", KeepOut = "mod.keepOut", QuarantineMod = "mod.quarantine", DeleteMod = "mod.delete", UseForNow = "mods.useForNow";
    public const string Quarantine = "quarantine", Restore = "quarantine.restore", DeleteForGood = "quarantine.delete";
    public const string PlayWith = "game.playWith", PlayWithout = "game.playWithout", CloseGame = "game.close";
    public const string FullScan = "scan.full", PauseScan = "scan.pause", StopScan = "scan.stop";
    public const string Updates = "updates", CheckUpdates = "updates.check", UpdateMods = "updates.install", SkipUpdate = "updates.skip", GoBack = "updates.goBack", PlayWithOld = "game.playWithOld";
    public const string Backups = "backups", BackUpNow = "backups.now", RestoreSettings = "backups.restore", ChangedSettings = "backups.changes", CrashPack = "crashPack";
    public const string Mods = "mods", Mod = "mod", ScanMod = "mod.scan", History = "history";
    public const string ScanProgress = "scan.progress", ScanTime = "scan.time", ScanFolder = "scan.folder", ScanFiles = "scan.files", AskedFiles = "scan.asked", Packs = "scan.packs", Waiting = "game.waiting";
    public const string Usage = "usage", Parts = "parts", CheckParts = "parts.check", PartsLater = "parts.later", PartsDetails = "parts.details";
    public const string SelfTest = "test", Report = "report", DeleteLogs = "logs.delete", Recommended = "settings.recommended";
    public const string Pause = "pause", Resume = "resume";

    /// <summary>Windows asked the user about a window that wants to lower the protection, and they said yes.</summary>
    public const string Approve = "approve";

    /// <summary>Theseus stops for an update or to be uninstalled. Only its own installer can ask, and only after Windows asked the user.</summary>
    public const string Stop = "stop";

    /// <summary>What was chosen in the installer, right after it started Theseus, and what the user wants before it's uninstalled. Only the installer can ask.</summary>
    public const string Setup = "setup", DeleteHeld = "held.delete";

    /// <summary>Installs the newest version of Theseus.</summary>
    public const string UpdateTheseus = "parts.install";

    /// <summary>Said to the window of another user of this PC, before the service hangs up.</summary>
    public const string OtherUser = "user.other";

    /// <summary>The answer when Windows has to ask the user first.</summary>
    public const string NeedsApproval = "NEEDS_APPROVAL";

    // The service says these by itself.
    public const string NoticeEvent = "notice", StatusEvent = "status";
}

public sealed record ModChoice(string Sha256);

public sealed record QuarantineChoice(string Id);

public sealed record GameChoice(string Folder);

public sealed record KeyChoice(string Site, string Key);

public sealed record NoticeChoice(string Key);

/// <param name="Paths">The mods that get their new version.</param>
public sealed record UpdateChoice(List<string> Paths);

public sealed record OldChoice(string Id);

/// <param name="Id">A saved copy of the settings.</param>
public sealed record CopyChoice(string Id);

/// <summary>Everything the Mods page shows about updates.</summary>
public sealed record UpdatesAnswer(IReadOnlyList<Updating.ModUpdate> Updates, IReadOnlyList<Updating.OldVersion> Old, DateTime? Checked);

public sealed record PathsChoice(List<string> Paths);

/// <param name="All">Every result, not only the flagged ones.</param>
public sealed record ResultsChoice(bool All);

public sealed record DaysChoice(int Days);

public sealed record ScanTimeAnswer(int Mods, int? Seconds);

/// <param name="Updating">The new version is being downloaded or installed.</param>
/// <param name="Trouble">Why the last update didn't work.</param>
public sealed record PartsAnswer(IReadOnlyList<Updating.PartView> Parts, DateTime? Checked, string NewTheseus, bool Updating = false, string Trouble = "");

/// <summary>What was chosen in the installer. An empty key wasn't given.</summary>
public sealed record SetupChoices(string VirusTotalKey, string CurseForgeKey, bool StartWithWindows, bool HoldNewMods);

/// <param name="Different">How many settings are different now. Null when the copy is damaged.</param>
public sealed record CopyAnswer(Backups.SettingsCopy Copy, int? Different);

/// <param name="On">True pauses the scan, false goes on.</param>
public sealed record ScanPause(bool On);

/// <param name="Minutes">10 or 60. Null pauses until the PC restarts.</param>
public sealed record PauseChoice(int? Minutes);

/// <param name="Window">The number of the program whose window asked.</param>
public sealed record Approval(int Window);

/// <summary>What the Dashboard shows first.</summary>
public sealed record StatusAnswer
{
    public string Version { get; init; } = "";
    public bool Paused { get; init; }

    /// <summary>Null while it's paused until the PC restarts.</summary>
    public DateTime? PausedUntil { get; init; }
    public bool SelfProtection { get; init; }
    public bool Firewall { get; init; }

    /// <summary>Parts that should be on but don't work right now, in plain words.</summary>
    public List<string> Broken { get; init; } = [];

    /// <summary>"Theseus scanner", "VirusTotal" and "Modrinth records", with Working, Not working or Off.</summary>
    public Dictionary<string, string> Methods { get; init; } = [];
    public int Installed { get; init; }
    public DateTime? LastFullScan { get; init; }
    public DateTime? NextScan { get; init; }

    /// <summary>The mods that wait for the user.</summary>
    public IReadOnlyList<Guarding.ModView> Attention { get; init; } = [];

    /// <summary>A dangerous mod ran, and the user hasn't closed that warning.</summary>
    public bool DangerousRan { get; init; }

    /// <summary>The scan that's running now, or empty.</summary>
    public string Scan { get; init; } = "";
    public bool HasVirusTotalKey { get; init; }
    public bool VirusTotalKeyWorks { get; init; }
    public bool HasCurseForgeKey { get; init; }
    public Dictionary<string, DateTime> SiteDates { get; init; } = [];
    public bool Playing { get; init; }
    public int InQuarantine { get; init; }
    public int Held { get; init; }
}
