using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Theseus.Opener;

/// <summary>What a mod says about itself. Anyone can write anything here, so it's a claim, never proof.</summary>
internal sealed record ModId(string Loader, string Id, string Version, string Name);

internal static partial class ModIds
{
    /// <summary>The files that make a .jar a Minecraft mod, for every loader Theseus supports.</summary>
    public static readonly string[] Files = ["fabric.mod.json", "quilt.mod.json", "META-INF/neoforge.mods.toml", "META-INF/mods.toml", "mcmod.info"];

    public const string ModrinthPack = "modrinth.index.json", CurseForgePack = "manifest.json";

    private static readonly JsonDocumentOptions Loose = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    [GeneratedRegex("\"(id|modid|version|name)\"\\s*:\\s*\"([^\"\\\\]{1,200})\"")]
    private static partial Regex JsonLine();

    [GeneratedRegex("""^\s*(modId|version|displayName)\s*=\s*["']([^"']{1,200})["']""", RegexOptions.Multiline)]
    private static partial Regex TomlLine();

    public static ModId? Read(string file, byte[] data)
    {
        string text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        return file switch
        {
            "fabric.mod.json" => FromJson("Fabric", text, root => root, "id", "name"),
            "quilt.mod.json" => FromJson("Quilt", text, root => root.GetProperty("quilt_loader"), "id", "name"),
            "mcmod.info" => FromJson("Forge", text, FirstOldForgeMod, "modid", "name"),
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

    private static ModId? FromJson(string loader, string text, Func<JsonElement, JsonElement> find, string id, string name)
    {
        try
        {
            using var json = JsonDocument.Parse(text, Loose);
            var mod = find(json.RootElement);
            string found = Text(mod, id);
            return found.Length == 0 ? null : new ModId(loader, found, Text(mod, "version"), Text(mod, name));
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
        int mods = text.IndexOf("[[mods]]", StringComparison.Ordinal);
        if (mods < 0)
        {
            return null;
        }

        int end = text.IndexOf("[[", mods + 8, StringComparison.Ordinal);
        var parts = TomlLine().Matches(end < 0 ? text[mods..] : text[mods..end]).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);
        return parts.TryGetValue("modId", out string? id) ? new ModId(loader, id, parts.GetValueOrDefault("version", ""), parts.GetValueOrDefault("displayName", "")) : null;
    }

    private static string Text(JsonElement from, string name) =>
        from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
