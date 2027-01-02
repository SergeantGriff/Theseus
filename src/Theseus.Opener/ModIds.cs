using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Theseus.Opener;

/// <summary>What a mod says about itself. Anyone can write anything here, so it's a claim, never proof.</summary>
internal sealed record ModId(string Loader, string Id, string Version, string Name)
{
    /// <summary>Other IDs it answers to.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> AlsoCalled { get; init; } = [];

    /// <summary>The mods it can't work without.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Needs { get; init; } = [];
}

internal static partial class ModIds
{
    /// <summary>The files that make a .jar a Minecraft mod, for every loader Theseus supports.</summary>
    public static readonly string[] Files = ["fabric.mod.json", "quilt.mod.json", "META-INF/neoforge.mods.toml", "META-INF/mods.toml", "mcmod.info"];

    public const string ModrinthPack = "modrinth.index.json", CurseForgePack = "manifest.json";

    private static readonly JsonDocumentOptions Loose = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    // Not mods anyone could add or remove.
    private static readonly HashSet<string> NotMods = new(StringComparer.Ordinal) { "minecraft", "java", "fabricloader", "fabric-loader", "quilt_loader", "forge", "neoforge" };

    [GeneratedRegex("\"(id|modid|version|name)\"\\s*:\\s*\"([^\"\\\\]{1,200})\"")]
    private static partial Regex JsonLine();

    [GeneratedRegex("""^\s*(modId|version|displayName)\s*=\s*(?:"(?<2>[^"\r\n]{1,200})"|'(?<2>[^'\r\n]{1,200})')""", RegexOptions.Multiline)]
    private static partial Regex TomlLine();

    // The start of a part, such as [[mods]]. In a comment or a text, two brackets mean nothing.
    [GeneratedRegex("""^[ \t]*\[\[[ \t]*([^\]\r\n]{1,200}?)[ \t]*\]\]""", RegexOptions.Multiline)]
    private static partial Regex TomlPart();

    private static IEnumerable<(string Name, string Text)> TomlParts(string text)
    {
        for (var part = TomlPart().Match(text); part.Success;)
        {
            var next = part.NextMatch();
            yield return (part.Groups[1].Value, text[(part.Index + part.Length)..(next.Success ? next.Index : text.Length)]);
            part = next;
        }
    }

    public static ModId? Read(string file, byte[] data)
    {
        string text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        return file switch
        {
            "fabric.mod.json" => FromJson("Fabric", text, root => root, "id", mod => (Names(mod, "provides"), Names(mod, "depends"))),
            "quilt.mod.json" => FromJson("Quilt", text, root => root.GetProperty("quilt_loader"), "id", mod => (Names(mod, "provides"), Names(mod, "depends"))),
            "mcmod.info" => FromJson("Forge", text, FirstOldForgeMod, "modid", _ => ([], [])), // these lists are rarely true
            "META-INF/mods.toml" => FromToml("Forge", text),
            "META-INF/neoforge.mods.toml" => FromToml("NeoForge", text),
            _ => null
        };
    }

    /// <summary>The pack's name when this file says that the whole thing is a modpack.</summary>
    public static string? ReadPack(string file, byte[] data)
    {
        if (file is not (ModrinthPack or CurseForgePack))
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(data, Loose);
            var root = json.RootElement;
            bool pack = file == ModrinthPack ? Text(root, "game") == "minecraft" : Text(root, "manifestType") == "minecraftModpack";
            return pack ? Text(root, "name") : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static ModId? FromJson(string loader, string text, Func<JsonElement, JsonElement> find, string id, Func<JsonElement, (IReadOnlyList<string> AlsoCalled, IReadOnlyList<string> Needs)> others)
    {
        try
        {
            using var json = JsonDocument.Parse(text, Loose);
            var mod = find(json.RootElement);
            string found = Text(mod, id);
            var (called, needs) = others(mod);
            return found.Length == 0 ? null : new ModId(loader, found, Text(mod, "version"), Text(mod, "name") is { Length: > 0 } name ? name : mod.TryGetProperty("metadata", out var about) ? Text(about, "name") : "") { AlsoCalled = called, Needs = [.. needs.Where(n => !NotMods.Contains(n))] };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Some real mods have line breaks inside their texts. Minecraft's loaders allow that and this reader doesn't.
            var parts = JsonLine().Matches(text).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);
            return parts.TryGetValue(id, out string? found) ? new ModId(loader, found, parts.GetValueOrDefault("version", ""), parts.GetValueOrDefault("name", "")) : null;
        }
    }

    private static JsonElement FirstOldForgeMod(JsonElement root) => root.ValueKind == JsonValueKind.Array ? root[0] : root.GetProperty("modList")[0];

    private static ModId? FromToml(string loader, string text)
    {
        if (TomlParts(text).FirstOrDefault(p => p.Name == "mods").Text is not { } mods)
        {
            return null;
        }

        var parts = TomlLine().Matches(mods).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);
        return parts.TryGetValue("modId", out string? id)
            ? new ModId(loader, id, parts.GetValueOrDefault("version", ""), parts.GetValueOrDefault("displayName", "")) { Needs = NeedsInToml(text, id) }
            : null;
    }

    // [[dependencies.examplemod]] parts, each with a modId and either mandatory=true or type="required".
    private static List<string> NeedsInToml(string text, string id)
    {
        var needs = new List<string>();
        foreach (var (head, part) in TomlParts(text).Take(500))
        {
            if (head.StartsWith("dependencies.", StringComparison.Ordinal) && head["dependencies.".Length..].Trim('"', '\'', ' ') == id
                && Dependency().Matches(part).ToDictionaryOfFirst() is var lines && lines.TryGetValue("modId", out string? other)
                && !NotMods.Contains(other) && lines.GetValueOrDefault("mandatory", "true") == "true" && lines.GetValueOrDefault("type", "required") == "required")
            {
                needs.Add(other);
            }
        }

        return needs;
    }

    [GeneratedRegex("""^\s*(modId|mandatory|type)\s*=\s*["']?([^"'\s#]{1,100})""", RegexOptions.Multiline)]
    private static partial Regex Dependency();

    private static Dictionary<string, string> ToDictionaryOfFirst(this MatchCollection found) =>
        found.GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);

    // A list of IDs can be {"id": "version"}, ["id"] or [{"id": "id"}]. Quilt also writes "group:id", and lists of which any will do.
    private static List<string> Names(JsonElement mod, string list)
    {
        var names = new List<string>();
        if (mod.TryGetProperty(list, out var all))
        {
            if (all.ValueKind == JsonValueKind.Object)
            {
                names.AddRange(all.EnumerateObject().Select(p => p.Name));
            }
            else if (all.ValueKind == JsonValueKind.Array)
            {
                foreach (var one in all.EnumerateArray())
                {
                    if (one.ValueKind == JsonValueKind.String)
                    {
                        names.Add(one.GetString()!);
                    }
                    else if (Text(one, "id") is { Length: > 0 } id && !(one.TryGetProperty("optional", out var optional) && optional.ValueKind == JsonValueKind.True))
                    {
                        names.Add(id);
                    }
                }
            }
        }

        return [.. names.Select(n => n[(n.LastIndexOf(':') + 1)..])];
    }

    private static string Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
