using System.Text.Json;
using System.Text.Json.Serialization;
using Theseus.Core.Scanning;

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
        return new OpenerFiles(Path.Combine(programFolder, "Theseus.Opener.exe"), Path.Combine(own, "node.exe"), Path.Combine(own, "host.cjs"), Path.Combine(own, "minecraft-mod-malware-checker.html"));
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

    public static PrivateCopy Take(string mod, string workFolder)
    {
        string folder = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            return new PrivateCopy(folder, Fingerprint.CopyAndTake(mod, Path.Combine(folder, "mod.jar")));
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

/// <summary>
/// The first Scan Method. Two programs read a private copy of the mod, each in a locked box: the mod checker, and Theseus's
/// own rules. Nothing here ever opens the mod itself.
/// </summary>
public sealed class ModOpener(IBox box, OpenerFiles files, Action<string> log)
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

    private sealed record OpenerAnswer(bool Ok, string? Error, string? Kind, List<OpenerMod>? Mods, string? PackName, List<OpenerFinding>? Findings, string? Problem);

    private sealed record CheckerFinding(string Id, string Tier, string Name);

    private sealed record CheckerAnswer(bool Ok, string? Error, string? Level, int Score, string? Label, string? Why, List<CheckerFinding>? Found, bool Incomplete);

    /// <summary>Reads the mod and writes what was found in its record. The second time it can't be read, that's final.</summary>
    public void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default)
    {
        var flags = new List<Flag>();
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

    private string? ReadWithOwnRules(PrivateCopy copy, ScanRecord record, List<Flag> flags, CancellationToken stop)
    {
        var job = new BoxJob(files.Opener, [.. files.OpenerStart, copy.File], copy.Folder)
        {
            Environment = Settings(("DOTNET_EnableDiagnostics", "0"), ("DOTNET_GCHeapHardLimit", "0x80000000"), ("DOTNET_gcServer", "0"))
        };
        if (Ask<OpenerAnswer>(job, stop, out string? problem) is not { } answer)
        {
            return problem;
        }

        if (!answer.Ok)
        {
            return answer.Error ?? "it can't be opened";
        }

        record.Kind = answer.Kind ?? "";
        record.ModIds = [.. (answer.Mods ?? []).Select(m => m.Id).Where(id => id.Length is > 0 and <= 100).Distinct().Take(20)];
        flags.AddRange((answer.Findings ?? []).Select(f => new Flag(ScanMethod.TheseusScanner, f.Weight == Weight.Serious, f.Weight == Weight.Review, f.Topic, f.Text)));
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

        var rating = CheckerRating.Read(answer.Level, answer.Label, answer.Incomplete, out bool surprise);
        if (surprise)
        {
            log($"the mod checker gave a rating Theseus doesn't know: {answer.Level}, {answer.Label}");
        }

        if (rating is Rating.Serious or Rating.NeedsReview or Rating.Weak)
        {
            flags.Add(new Flag(ScanMethod.TheseusScanner, rating == Rating.Serious, rating == Rating.NeedsReview, "checker", record.CheckerFound.FirstOrDefault() ?? answer.Label));
        }

        return rating == Rating.Unreadable ? "parts of it couldn't be read" : null;
    }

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
