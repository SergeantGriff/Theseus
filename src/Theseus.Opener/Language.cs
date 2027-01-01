using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Theseus.Opener;

/// <summary>Reads the names of a mod's settings from its own English language file.</summary>
internal static class Language
{
    private const int MostBytes = 8 << 20, MostLetters = 700_000, LongestName = 80;

    private static readonly string[] Hints = ["config", "option", "setting", "gui", "screen", "menu", "cloth", "yacl"];

    public static Dictionary<string, string> In(Stream mod)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        int letters = 0;
        using var zip = new ZipArchive(mod, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries.Where(e => IsEnglish(e.FullName)).Take(20))
        {
            using var inside = entry.Open();
            var data = new byte[MostBytes];
            int size = inside.ReadAtLeast(data, data.Length, false);
            if (size == data.Length)
            {
                continue; // no real one is that big
            }

            string text = Encoding.UTF8.GetString(data, 0, size).TrimStart('\uFEFF');
            foreach (var (key, name) in entry.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? FromJson(text) : FromLines(text))
            {
                // Only what could name a setting. The names of blocks and items aren't needed.
                if (name.Length is 0 or > LongestName || key.Length > 200 || !Hints.Any(h => key.Contains(h, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                letters += key.Length + name.Length + 6;
                if (letters > MostLetters)
                {
                    return names;
                }

                names[key] = name;
            }
        }

        return names;
    }

    private static bool IsEnglish(string path)
    {
        string[] parts = path.Split('/');
        return parts is ["assets", _, "lang", var file] && file.ToLowerInvariant() is "en_us.json" or "en_us.lang";
    }

    private static List<(string, string)> FromJson(string text)
    {
        try
        {
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return json.RootElement.ValueKind != JsonValueKind.Object ? [] : [.. json.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).Select(p => (p.Name, p.Value.GetString()!))];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static List<(string, string)> FromLines(string text) =>
        [.. text.Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith('#') && l.Contains('=')).Select(l => (l[..l.IndexOf('=')], l[(l.IndexOf('=') + 1)..]))];
}
