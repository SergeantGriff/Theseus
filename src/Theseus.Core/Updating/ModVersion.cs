using System.Globalization;
using System.Text.Json;
using Theseus.Core.Online;

namespace Theseus.Core.Updating;

/// <summary>One version of a mod on Modrinth.</summary>
public sealed record ModVersion
{
    public required string Project { get; init; }
    public required string Id { get; init; }
    public string Number { get; init; } = "";
    public DateTime Published { get; init; }
    public bool Finished { get; init; }
    public IReadOnlyList<string> Games { get; init; } = [];
    public IReadOnlyList<string> Loaders { get; init; } = [];

    /// <summary>The Modrinth projects it can't work without.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];
    public string FileName { get; init; } = "";
    public string Address { get; init; } = "";
    public string Sha512 { get; init; } = "";
    public long Size { get; init; }

    /// <summary>The biggest mod that Theseus downloads.</summary>
    public const long Largest = 512L << 20;

    /// <summary>
    /// A name from the internet only counts when it's a plain file name that Windows allows, and a .jar.
    /// </summary>
    public static bool IsSafeName(string name) =>
        name.Length is > 4 and <= 200 && name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && !name.StartsWith('.') && !name.StartsWith(' ')
        && !name.Any(c => c < ' ' || c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.Surrogate)
        && !IsDevice(name);

    // Windows still treats names such as CON.jar and COM1.x.jar as devices.
    private static bool IsDevice(string name) => name.Split('.')[0].TrimEnd().ToUpperInvariant() is var first
        && (first is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || (first.Length == 4 && first[..3] is "COM" or "LPT"));

    /// <summary>Reads one version out of an answer from Modrinth. Null when anything about it is missing or strange.</summary>
    public static ModVersion? Read(JsonElement version)
    {
        try
        {
            var files = version.GetProperty("files").EnumerateArray().ToList();
            var file = files.FirstOrDefault(f => f.GetProperty("primary").GetBoolean());
            file = file.ValueKind == JsonValueKind.Undefined && files.Count > 0 ? files[0] : file;
            string project = version.GetProperty("project_id").GetString()!, id = version.GetProperty("id").GetString()!, sha512 = file.GetProperty("hashes").GetProperty("sha512").GetString()!;
            if (!Plain(project) || !Plain(id) || sha512.Length != 128 || !sha512.All(char.IsAsciiHexDigitLower))
            {
                return null;
            }

            return new ModVersion
            {
                Project = project,
                Id = id,
                Number = version.GetProperty("version_number").GetString() is { Length: <= 100 } number ? number : "",
                Published = DateTime.Parse(version.GetProperty("date_published").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
                Finished = version.GetProperty("version_type").GetString() == "release",
                Games = Words(version.GetProperty("game_versions")),
                Loaders = Words(version.GetProperty("loaders")),
                Needs = [.. version.GetProperty("dependencies").EnumerateArray().Where(d => d.GetProperty("dependency_type").GetString() == "required").Select(d => d.GetProperty("project_id").GetString() ?? "").Where(Plain)],
                FileName = file.GetProperty("filename").GetString()!,
                Address = file.GetProperty("url").GetString()!,
                Sha512 = sha512,
                Size = file.GetProperty("size").GetInt64()
            };
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException or ArgumentNullException)
        {
            return null;
        }
    }

    private static bool Plain(string text) => text.Length is > 0 and < 40 && text.All(char.IsAsciiLetterOrDigit);

    private static List<string> Words(JsonElement list) => [.. list.EnumerateArray().Select(w => w.GetString() ?? "")];

    /// <summary>
    /// Whether this is a good update for a mod: finished, newer, for the same Minecraft and loader, and a real file on
    /// Modrinth's own server.
    /// </summary>
    public bool Follows(ModVersion now, GameInfo game) =>
        Project == now.Project && Finished && Published > now.Published && Sha512 != now.Sha512 && Games.Contains(game.Minecraft) && Loaders.Intersect(game.Loaders).Any()
        && Loaders.Intersect(now.Loaders).Any() && Size is > 0 and <= Largest && Uri.TryCreate(Address, UriKind.Absolute, out var address) && address is { Scheme: "https", Host: Web.Files };
}

/// <summary>Asks Modrinth, and CurseForge when there's a key, which newer versions there are.</summary>
public sealed class UpdateSource(Web web, Func<string?> curseForgeKey)
{
    private const int AtOnce = 200, Minecraft = 432;

    /// <summary>Which versions these files are, by their fingerprint. Null when Modrinth doesn't answer.</summary>
    public Task<Dictionary<string, ModVersion>?> Now(IReadOnlyList<string> sha512, CancellationToken stop) =>
        Ask("version_files", sha512, part => new { hashes = part, algorithm = "sha512" }, stop);

    /// <summary>The newest finished version of each. Null when Modrinth doesn't answer.</summary>
    public Task<Dictionary<string, ModVersion>?> Newest(IReadOnlyList<string> sha512, GameInfo game, CancellationToken stop) =>
        Ask("version_files/update", sha512, part => new { hashes = part, algorithm = "sha512", loaders = game.Loaders, game_versions = new[] { game.Minecraft }, version_types = new[] { "release" } }, stop);

    private async Task<Dictionary<string, ModVersion>?> Ask(string what, IReadOnlyList<string> sha512, Func<string[], object> body, CancellationToken stop)
    {
        var all = new Dictionary<string, ModVersion>();
        foreach (string[] part in sha512.Chunk(AtOnce))
        {
            var answer = await web.Ask(new Uri("https://api.modrinth.com/v2/" + what), null, JsonSerializer.Serialize(body(part)), stop).ConfigureAwait(false);
            if (answer.Code != 200)
            {
                return null;
            }

            try
            {
                using var json = JsonDocument.Parse(answer.Body);
                foreach (var found in json.RootElement.EnumerateObject())
                {
                    if (part.Contains(found.Name) && ModVersion.Read(found.Value) is { } version)
                    {
                        all[found.Name] = version;
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return null;
            }
        }

        return all;
    }

    public Task<bool> Download(ModVersion version, string to, CancellationToken stop) => web.Download(new Uri(version.Address), to, version.Size, stop);

    /// <summary>
    /// The pages of CurseForge mods that have a newer finished version, with its file name. By the mod's CurseForge
    /// fingerprint. Empty without a key.
    /// </summary>
    public async Task<Dictionary<uint, (string Page, string File)>> OnCurseForge(IReadOnlyCollection<uint> prints, GameInfo game, CancellationToken stop)
    {
        var all = new Dictionary<uint, (string, string)>();
        if (curseForgeKey() is not { Length: > 0 } key || prints.Count == 0)
        {
            return all;
        }

        try
        {
            var known = await web.Ask(new Uri($"https://api.curseforge.com/v1/fingerprints/{Minecraft}"), ("x-api-key", key), JsonSerializer.Serialize(new { fingerprints = prints }), stop).ConfigureAwait(false);
            if (known.Code != 200)
            {
                return all;
            }

            using var found = JsonDocument.Parse(known.Body);
            var mine = found.RootElement.GetProperty("data").GetProperty("exactMatches").EnumerateArray()
                .Select(m => (Mod: m.GetProperty("id").GetInt64(), File: m.GetProperty("file").GetProperty("id").GetInt64(), Print: m.GetProperty("file").GetProperty("fileFingerprint").GetUInt32())).ToList();
            if (mine.Count == 0)
            {
                return all;
            }

            var about = await web.Ask(new Uri("https://api.curseforge.com/v1/mods"), ("x-api-key", key), JsonSerializer.Serialize(new { modIds = mine.Select(m => m.Mod).Distinct() }), stop).ConfigureAwait(false);
            if (about.Code != 200)
            {
                return all;
            }

            int[] loaders = [.. game.Loaders.Select(l => l switch { "forge" => 1, "fabric" => 4, "quilt" => 5, _ => 6 })];
            using var mods = JsonDocument.Parse(about.Body);
            foreach (var mod in mods.RootElement.GetProperty("data").EnumerateArray())
            {
                long id = mod.GetProperty("id").GetInt64();
                string page = mod.GetProperty("links").GetProperty("websiteUrl").GetString() ?? "";
                var newest = mod.GetProperty("latestFilesIndexes").EnumerateArray()
                    .Where(f => f.GetProperty("gameVersion").GetString() == game.Minecraft && f.GetProperty("releaseType").GetInt32() == 1 && f.TryGetProperty("modLoader", out var loader) && loader.ValueKind == JsonValueKind.Number && loaders.Contains(loader.GetInt32()))
                    .Select(f => (Id: f.GetProperty("fileId").GetInt64(), Name: f.GetProperty("filename").GetString() ?? "")).OrderByDescending(f => f.Id).FirstOrDefault();
                foreach (var (_, _, print) in mine.Where(m => m.Mod == id && newest.Id > m.File && page.StartsWith("https://www.curseforge.com/minecraft/", StringComparison.Ordinal)))
                {
                    all[print] = (page, newest.Name);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // An answer that can't be read is the same as no news.
        }

        return all;
    }
}
