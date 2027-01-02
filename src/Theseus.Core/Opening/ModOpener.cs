using System.Text.Json;
using System.Text.Json.Serialization;
using Theseus.Core.Scanning;
using Theseus.Core.Windows;

namespace Theseus.Core.Opening;

/// <summary>Where the programs that read mods are.</summary>
/// <param name="Opener">Theseus.Opener.exe, with the Theseus rules.</param>
/// <param name="Node">Theseus's own copy of Node.js, for the mod checker.</param>
/// <param name="Host">The script that runs the mod checker.</param>
/// <param name="Checker">The mod checker, exactly as its author made it.</param>
public sealed record OpenerFiles(string Opener, string Node, string Host, string Checker)
{
    /// <summary>Where they are once Theseus is installed.</summary>
    public static OpenerFiles In(string programFolder)
    {
        string own = Path.Combine(programFolder, "opener");
        return new OpenerFiles(Path.Combine(programFolder, "Theseus.Opener.exe"), Path.Combine(own, "Theseus.Node.exe"), Path.Combine(own, "host.cjs"), Path.Combine(own, "minecraft-mod-malware-checker.html"));
    }

    /// <summary>Extra words in front of the opener's own. Only tests need them.</summary>
    public IReadOnlyList<string> OpenerStart { get; init; } = [];
}

/// <summary>A private copy of a mod, with a plain name, in a folder of its own. It's deleted when the scan is done.</summary>
public sealed class PrivateCopy : IDisposable
{
    private PrivateCopy(string folder, Fingerprint print)
    {
        Folder = folder;
        Print = print;
    }

    public string Folder { get; }
    public string File => Path.Combine(Folder, "mod.jar");

    /// <summary>The fingerprints of exactly what's in the copy, so nothing can be swapped between scanning and judging.</summary>
    public Fingerprint Print { get; }

    // Reading a file never fills the disk that Theseus's own records need.
    private const long Spare = 50 << 20;

    public static PrivateCopy Take(string mod, string workFolder, bool own = false)
    {
        long size = own ? new FileInfo(mod).Length : UserRights.Run(() => new FileInfo(mod).Length);
        if (new DriveInfo(Path.GetFullPath(workFolder)).AvailableFreeSpace < size + Spare)
        {
            throw new IOException("there isn't enough room on the disk");
        }

        string folder = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            return new PrivateCopy(folder, Fingerprint.CopyAndTake(mod, Path.Combine(folder, "mod.jar"), own));
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The work folder is emptied every time Theseus starts.
        }
    }
}

/// <summary>Reads what's inside a mod. Only the mod opener does that, never the program that asks.</summary>
public interface IModReader
{
    /// <summary>The Theseus scanner. Writes what it finds in the record.</summary>
    void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default);

    /// <summary>Whether a file from Downloads is a mod or a modpack at all.</summary>
    bool IsMod(PrivateCopy copy, CancellationToken stop = default);

    /// <summary>The names in the mod's own English language file, for showing its settings. Empty when there are none.</summary>
    IReadOnlyDictionary<string, string> Language(PrivateCopy copy, CancellationToken stop = default);

    /// <summary>Changes when the scanning rules do.</summary>
    string RulesVersion { get; }
}

/// <summary>
/// The first Scan Method. Two programs read a private copy of the mod, each in a locked box: the mod checker, and Theseus's
/// own rules. Nothing here ever opens the mod itself.
/// </summary>
public sealed class ModOpener(IBox box, OpenerFiles files, Action<string> log) : IModReader
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private enum Weight { Mild, Review, Serious }

    private sealed record OpenerFinding(string Rule, Weight Weight, string Topic, string Text, string Where);

    private sealed record OpenerMod(string Loader, string Id, string Version, string Name);

    private sealed record OpenerAnswer(bool Ok, string? Error, string? Kind, List<OpenerMod>? Mods, List<string>? Gives, List<string>? Needs, string? PackName, List<OpenerFinding>? Findings, string? Problem, List<string>? Abilities, List<Library>? Libraries, List<string>? Hosts, byte[]? Shapes);

    private sealed record CheckerFinding(string Id, string Tier, string Name);

    private sealed record CheckerAnswer(bool Ok, string? Error, string? Level, int Score, string? Label, string? Why, List<CheckerFinding>? Found, bool Incomplete);

    /// <summary>Reads the mod and writes what was found in its record. The second time it can't be read, that's final.</summary>
    public void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default)
    {
        var flags = new List<Flag>();
        record.KnownMalware = false;
        string? problem = ReadWithOwnRules(copy, record, flags, stop);
        problem = ReadWithChecker(copy, record, flags, stop) ?? problem;
        record.OwnFlags = flags;
        record.ReadProblem = problem ?? "";
        record.Read = problem is null ? ReadState.Read : record.Read == ReadState.NotYet ? ReadState.FailedOnce : ReadState.CannotRead;
        if (problem is not null)
        {
            log($"couldn't read {record.Name}: {problem}");
        }
    }

    /// <summary>The fingerprint of the files that have the rules in them.</summary>
    public string RulesVersion => field ??= Version();

    private string Version()
    {
        using var all = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (string file in new[] { files.Opener, Path.ChangeExtension(files.Opener, ".dll"), files.Host, files.Checker }.Concat(files.OpenerStart).Where(File.Exists))
        {
            using var read = File.OpenRead(file);
            all.AppendData(System.Security.Cryptography.SHA256.HashData(read));
        }

        return Convert.ToHexStringLower(all.GetHashAndReset())[..32];
    }

    public bool IsMod(PrivateCopy copy, CancellationToken stop = default) =>
        Ask<OpenerAnswer>(OwnRules(copy), stop, out _) is { Ok: true, Kind: "mod" or "modpack" };

    private sealed record LanguageAnswer(bool Ok, Dictionary<string, string>? Language);

    public IReadOnlyDictionary<string, string> Language(PrivateCopy copy, CancellationToken stop = default) =>
        Ask<LanguageAnswer>(OwnRules(copy, "--language"), stop, out _) is { Ok: true, Language: { } names } ? names : new Dictionary<string, string>();

    private BoxJob OwnRules(PrivateCopy copy, params string[] also) => new(files.Opener, [.. files.OpenerStart, .. also, copy.File], copy.Folder)
    {
        Environment = Settings(("DOTNET_EnableDiagnostics", "0"), ("DOTNET_GCHeapHardLimit", "0x80000000"), ("DOTNET_gcServer", "0"))
    };

    private string? ReadWithOwnRules(PrivateCopy copy, ScanRecord record, List<Flag> flags, CancellationToken stop)
    {
        if (Ask<OpenerAnswer>(OwnRules(copy), stop, out string? problem) is not { } answer)
        {
            return problem;
        }

        if (!answer.Ok)
        {
            return answer.Error ?? "it can't be opened";
        }

        record.Kind = answer.Kind ?? "";
        record.ModIds = Ids((answer.Mods ?? []).Select(m => m.Id), 20);
        record.Gives = Ids(answer.Gives, 300);
        record.Needs = Ids(answer.Needs, 100);
        record.KnownMalware |= (answer.Findings ?? []).Any(f => f is { Rule: "known-malware", Weight: Weight.Serious });
        flags.AddRange((answer.Findings ?? []).Select(f => new Flag(ScanMethod.TheseusScanner, f.Weight == Weight.Serious, f.Weight == Weight.Review, f.Topic, f.Text) { Rules = [f.Rule] }));
        record.Title = answer.Mods is [var named, ..] && named.Name is { Length: > 0 and <= 100 } title ? title : "";
        record.Version = answer.Mods is [var first, ..] && first.Version.Length <= 100 ? first.Version : "";
        record.Abilities = Ids(answer.Abilities, 20);
        record.Libraries = [.. (answer.Libraries ?? []).Take(200)];
        record.Hosts = Ids(answer.Hosts, 50);
        record.Shapes = answer.Shapes is { } shapes && shapes.Length % 8 == 0 ? shapes : [];
        foreach (var finding in answer.Findings ?? [])
        {
            log($"{record.Name}: {finding.Rule} in {finding.Where}");
        }

        return answer.Problem;
    }

    private string? ReadWithChecker(PrivateCopy copy, ScanRecord record, List<Flag> flags, CancellationToken stop)
    {
        // Node only gets to read these three files. It can't save, start programs or go online.
        var job = new BoxJob(files.Node,
            ["--permission", "--max-old-space-size=2048", "--allow-fs-read=" + files.Host, "--allow-fs-read=" + files.Checker, "--allow-fs-read=" + copy.File, files.Host, files.Checker, copy.File],
            copy.Folder)
        { Environment = Settings() };
        if (Ask<CheckerAnswer>(job, stop, out string? problem) is not { } answer)
        {
            return problem;
        }

        if (!answer.Ok || answer.Level is null || answer.Label is null)
        {
            return answer.Error ?? "the checker gave no rating";
        }

        record.CheckerLevel = answer.Level;
        record.CheckerLabel = answer.Label;
        record.CheckerScore = answer.Score;
        record.CheckerWhy = answer.Why ?? "";
        record.CheckerFound = [.. (answer.Found ?? []).Select(f => f.Name)];
        record.KnownMalware |= (answer.Found ?? []).Any(f => f.Tier == "red" && f.Id.StartsWith("fam-", StringComparison.Ordinal)); // its rules for one known family

        var rating = CheckerRating.Read(answer.Level, answer.Label, answer.Incomplete, out bool surprise);
        if (surprise)
        {
            log($"the mod checker gave a rating Theseus doesn't know: {answer.Level}, {answer.Label}");
        }

        if (rating is Rating.Serious or Rating.NeedsReview or Rating.Weak)
        {
            flags.Add(new Flag(ScanMethod.TheseusScanner, rating == Rating.Serious, rating == Rating.NeedsReview, "checker", record.CheckerFound.FirstOrDefault() ?? answer.Label)
            {
                Rules = [.. (answer.Found ?? []).Where(f => f.Tier == "red").Select(f => f.Id).DefaultIfEmpty("checker")]
            });
        }

        return rating == Rating.Unreadable ? "parts of it couldn't be read" : null;
    }

    private static List<string> Ids(IEnumerable<string>? ids, int most) => [.. (ids ?? []).Where(id => id.Length is > 0 and <= 100).Distinct().Take(most)];

    private T? Ask<T>(BoxJob job, CancellationToken stop, out string? problem) where T : class
    {
        var answer = box.Run(job, stop);
        string? line = answer.Output.Split('\n').LastOrDefault(l => l.StartsWith('{'));
        if (line is not null)
        {
            try
            {
                problem = null;
                return JsonSerializer.Deserialize<T>(line, Json);
            }
            catch (JsonException)
            {
                // the same as no answer
            }
        }

        problem = answer.Problem ?? $"the scanner stopped (code {answer.ExitCode})";
        return null;
    }

    // Programs in the box don't get this PC's settings, only what they can't start without.
    private static Dictionary<string, string> Settings(params (string Name, string Value)[] more)
    {
        var settings = more.ToDictionary(m => m.Name, m => m.Value);
        if (Environment.GetEnvironmentVariable("SystemRoot") is { } windows)
        {
            settings["SystemRoot"] = windows;
        }

        return settings;
    }
}
