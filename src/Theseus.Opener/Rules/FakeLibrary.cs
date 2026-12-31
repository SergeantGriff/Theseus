using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Theseus.Opener.Rules;

/// <summary>
/// Finds a packed library that uses a well-known name but isn't that library: it has code the real one doesn't have, starts
/// programs when the real one never does, or reaches into Minecraft. The idea is from Rempart's LibraryIdentity.cs (GPL v3),
/// which does this for Windows libraries. No code was taken from it.
/// </summary>
internal sealed partial class FakeLibrary
{
    internal sealed record Known(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("ids")] string[] Ids,
        [property: JsonPropertyName("code")] string[] Code,
        [property: JsonPropertyName("startsPrograms")] bool StartsPrograms,
        [property: JsonPropertyName("usesGame")] bool UsesGame);

    private sealed class Seen
    {
        public string? Id;
        public readonly List<string> Poms = [];
        public readonly HashSet<string> Classes = new(StringComparer.Ordinal);
        public bool StartsPrograms, UsesGame;
    }

    public static IReadOnlyList<Known> Table { get; } = Load();

    private readonly Dictionary<Jar, Seen> _jars = [];
    private readonly Dictionary<string, string> _packedAs = new(StringComparer.Ordinal); // where it is -> group:name, from NeoForge's list

    [GeneratedRegex(@"^META-INF/maven/([^/]+)/([^/]+)/pom\.properties$")]
    private static partial Regex Pom();

    [GeneratedRegex(@"[-_]v?\d.*$")]
    private static partial Regex VersionPart();

    public void Look(Jar jar)
    {
        if (jar.Parent is null)
        {
            return;
        }

        var seen = _jars[jar] = new Seen();
        seen.Poms.AddRange(jar.Entries.Select(e => Pom().Match(e)).Where(m => m.Success).Select(m => m.Groups[1].Value + ":" + m.Groups[2].Value));
    }

    public void Look(Piece piece, ClassFile? code)
    {
        if (piece.Kind == PieceKind.Text && piece.Name == "META-INF/jarjar/metadata.json")
        {
            ReadPackedList(piece);
        }

        if (!_jars.TryGetValue(piece.Jar, out var seen))
        {
            return;
        }

        if (piece.Kind == PieceKind.Text && piece.Name == "fabric.mod.json")
        {
            seen.Id = ModIds.Read(piece.Name, piece.Data)?.Id;
        }

        if (code is null || code.Name.Length == 0 || code.Name.EndsWith("module-info", StringComparison.Ordinal))
        {
            return;
        }

        seen.Classes.Add(code.Name);
        seen.StartsPrograms |= code.Calls.Any(c => c is "java/lang/Runtime.exec" or "java/lang/ProcessBuilder.start" or "java/lang/ProcessBuilder.<init>");
        seen.UsesGame |= code.UsedClasses.Any(c => c.StartsWith("net/minecraft/", StringComparison.Ordinal) || c.StartsWith("com/mojang/authlib/", StringComparison.Ordinal));
    }

    public void Finish(Findings findings)
    {
        foreach (var (jar, seen) in _jars)
        {
            if (Identify(jar, seen) is not { } known)
            {
                continue;
            }

            string? stranger = seen.Classes.FirstOrDefault(c => !known.Code.Any(p => c.StartsWith(p, StringComparison.Ordinal)));
            string? why = stranger is not null ? "it has code that the real one doesn't"
                : seen.StartsPrograms && !known.StartsPrograms ? "it starts programs, and the real one never does"
                : seen.UsesGame && !known.UsesGame ? "it reaches into Minecraft, and the real one never does"
                : null;
            if (why is not null)
            {
                findings.Add("fake-library", Weight.Review, "fake-library:" + jar.Where, $"A library inside it calls itself {known.Name}, but {why}",
                    stranger is null ? jar.Where : jar.Where + " > " + stranger);
            }
        }
    }

    private Known? Identify(Jar jar, Seen seen)
    {
        if (_packedAs.TryGetValue(jar.Where, out string? packedAs))
        {
            return Table.FirstOrDefault(k => k.Ids.Any(id => Matches(id, packedAs)));
        }

        if (seen.Id is { } fabricId)
        {
            return Table.FirstOrDefault(k => k.Ids.Any(id => MatchesFabric(id, fabricId)));
        }

        if (seen.Poms.Count > 0)
        {
            // More than one means several libraries were put together, so none of them speaks for the whole.
            return seen.Poms.Count == 1 ? Table.FirstOrDefault(k => k.Ids.Any(id => Matches(id, seen.Poms[0]))) : null;
        }

        string file = VersionPart().Replace(Path.GetFileNameWithoutExtension(jar.Name.Split('/')[^1]), "");
        return Table.FirstOrDefault(k => k.Ids.Any(id => id.Contains(':') && !id.EndsWith('*') && id.Split(':')[1] == file));
    }

    private static bool Matches(string pattern, string id) =>
        pattern.EndsWith('*') ? id.StartsWith(pattern[..^1], StringComparison.Ordinal) : id == pattern;

    // Fabric's build tool turns com.google.code.gson:gson into com_google_code_gson_gson.
    private static bool MatchesFabric(string pattern, string id)
    {
        string turned = pattern.Contains(':') ? pattern.Replace('.', '_').Replace(':', '_').ToLowerInvariant() : pattern;
        return turned.EndsWith('*') ? id.StartsWith(turned[..^1], StringComparison.Ordinal) : id == turned;
    }

    private void ReadPackedList(Piece piece)
    {
        try
        {
            using var json = JsonDocument.Parse(piece.Data);
            foreach (var jar in json.RootElement.GetProperty("jars").EnumerateArray())
            {
                var id = jar.GetProperty("identifier");
                string path = jar.GetProperty("path").GetString() ?? "";
                _packedAs[piece.Jar.Where.Length == 0 ? path : piece.Jar.Where + " > " + path] = id.GetProperty("group").GetString() + ":" + id.GetProperty("artifact").GetString();
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Without a list that can be read, the library's own files say what it is.
        }
    }

    private static List<Known> Load()
    {
        using var stream = typeof(FakeLibrary).Assembly.GetManifestResourceStream("libraries.json")!;
        return JsonSerializer.Deserialize<List<Known>>(stream)!;
    }
}
