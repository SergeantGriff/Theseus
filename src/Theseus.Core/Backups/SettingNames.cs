using System.Runtime.CompilerServices;

namespace Theseus.Core.Backups;

/// <summary>
/// Turns raw mod setting ids into names a player can read.
/// </summary>
public static class SettingNames
{
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, string>, LanguageIndex> Cache = new();

    private static readonly Dictionary<string, string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fps"] = "FPS",
        ["gui"] = "GUI",
        ["hud"] = "HUD",
        ["fov"] = "FOV",
        ["ui"] = "UI",
        ["ao"] = "AO",
        ["lod"] = "LOD",
        ["xp"] = "XP",
        ["hp"] = "HP",
        ["id"] = "ID",
        ["url"] = "URL",
        ["rgb"] = "RGB",
        ["hdr"] = "HDR",
        ["gpu"] = "GPU",
        ["cpu"] = "CPU",
        ["vsync"] = "VSync",
        ["2d"] = "2D",
        ["3d"] = "3D",
    };

    private static readonly Dictionary<string, string> MinecraftFixed = new(StringComparer.Ordinal)
    {
        ["renderDistance"] = "Render distance",
        ["simulationDistance"] = "Simulation distance",
        ["maxFps"] = "Max framerate",
        ["fov"] = "FOV",
        ["gamma"] = "Brightness",
        ["guiScale"] = "GUI scale",
        ["enableVsync"] = "VSync",
        ["mouseSensitivity"] = "Mouse sensitivity",
        ["graphicsMode"] = "Graphics",
        ["lang"] = "Language",
        ["fullscreen"] = "Fullscreen",
        ["entityShadows"] = "Entity shadows",
        ["renderClouds"] = "Clouds",
        ["ao"] = "Smooth lighting",
        ["mipmapLevels"] = "Mipmap levels",
        ["particles"] = "Particles",
        ["resourcePacks"] = "Resource packs",
    };

    private static readonly string[] BannedPrefixes =
    [
        "block.", "item.", "entity.", "biome.", "sound.", "sounds.", "subtitles.",
        "key.", "effect.", "enchantment.", "advancement.", "advancements.",
        "itemgroup.", "death.", "stat.", "tag.",
    ];

    /// <summary>
    /// The name of a setting for people. From the mod's own language file when it's certain, otherwise a tidied version of the raw name.
    /// </summary>
    public static string Find(string modId, string setting, IReadOnlyDictionary<string, string> language)
    {
        try
        {
            setting ??= "";
            modId ??= "";
            if (language is not null)
            {
                string? fromLanguage = Lookup(setting, language);
                if (fromLanguage is not null)
                {
                    return fromLanguage;
                }
            }

            if (modId.Equals("minecraft", StringComparison.OrdinalIgnoreCase))
            {
                string? fixedName = MinecraftName(setting);
                if (fixedName is not null)
                {
                    return fixedName;
                }
            }

            return Tidy(setting);
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// "rainVolume" becomes "Rain volume".
    /// </summary>
    public static string Tidy(string setting)
    {
        try
        {
            if (string.IsNullOrEmpty(setting))
            {
                return "";
            }

            List<string> parts = SplitRaw(setting);
            if (parts.Count == 0)
            {
                return "";
            }

            string last = parts[^1];
            string normLast = Norm(last);
            if (normLast.Length == 0)
            {
                return "";
            }

            if (IsGeneral(normLast) && parts.Count >= 2)
            {
                string head = FormatSegment(parts[^2]);
                if (head.Length == 0)
                {
                    return FormatSegment(last);
                }

                return head + ": " + normLast;
            }

            return FormatSegment(last);
        }
        catch
        {
            return "";
        }
    }

    private static string? Lookup(string setting, IReadOnlyDictionary<string, string> language)
    {
        string[] parts = NormalizePath(setting);
        if (parts.Length == 0)
        {
            return null;
        }

        LanguageIndex index = Cache.GetValue(language, BuildIndex);
        string last = parts[^1];
        if (!index.ByLast.TryGetValue(last, out List<Hit>? hits))
        {
            return null;
        }

        string path = string.Join('.', parts);
        bool general = IsGeneral(last);
        string? parent = parts.Length >= 2 ? parts[^2] : null;
        string? strongValue = null;
        string? weakValue = null;
        bool strongClash = false;
        bool weakClash = false;
        int strongCount = 0;
        int weakCount = 0;

        for (int i = 0; i < hits.Count; i++)
        {
            Hit hit = hits[i];
            bool strong = EndsWithPath(hit.Path, path);
            if (!strong)
            {
                if (general && (parent is null || !HasPart(hit.Path, parent)))
                {
                    continue;
                }
            }

            if (strong)
            {
                strongCount++;
                if (strongValue is null)
                {
                    strongValue = hit.Value;
                }
                else if (!string.Equals(strongValue, hit.Value, StringComparison.Ordinal))
                {
                    strongClash = true;
                }
            }
            else
            {
                weakCount++;
                if (weakValue is null)
                {
                    weakValue = hit.Value;
                }
                else if (!string.Equals(weakValue, hit.Value, StringComparison.Ordinal))
                {
                    weakClash = true;
                }
            }
        }

        if (strongCount > 0)
        {
            return strongClash ? null : strongValue;
        }

        if (weakCount > 0)
        {
            return weakClash ? null : weakValue;
        }

        return null;
    }

    private static LanguageIndex BuildIndex(IReadOnlyDictionary<string, string> language)
    {
        var byLast = new Dictionary<string, List<Hit>>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in language)
        {
            if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value))
            {
                continue;
            }

            string lowerKey = pair.Key.ToLowerInvariant();
            if (StartsBanned(lowerKey))
            {
                continue;
            }

            List<string> rawParts = SplitRaw(pair.Key);
            while (rawParts.Count > 0 && IsLabel(Norm(rawParts[^1])))
            {
                rawParts.RemoveAt(rawParts.Count - 1);
            }

            if (rawParts.Count == 0)
            {
                continue;
            }

            string normLast = Norm(rawParts[^1]);
            if (normLast.Length == 0 || IsHidden(normLast))
            {
                continue;
            }

            var normParts = new List<string>(rawParts.Count);
            bool settingsKey = false;
            for (int i = 0; i < rawParts.Count; i++)
            {
                string part = Norm(rawParts[i]);
                if (part.Length == 0)
                {
                    continue;
                }

                normParts.Add(part);
                if (IsSettingsPart(part))
                {
                    settingsKey = true;
                }
            }

            if (!settingsKey || normParts.Count == 0)
            {
                continue;
            }

            string? value = Clean(pair.Value);
            if (value is null)
            {
                continue;
            }

            string indexedLast = normParts[^1];
            var hit = new Hit(string.Join('.', normParts), value);
            if (!byLast.TryGetValue(indexedLast, out List<Hit>? list))
            {
                list = new List<Hit>();
                byLast.Add(indexedLast, list);
            }

            list.Add(hit);
        }

        return new LanguageIndex(byLast);
    }

    private static string? MinecraftName(string setting)
    {
        if (setting.Length == 0)
        {
            return null;
        }

        if (MinecraftFixed.TryGetValue(setting, out string? exact))
        {
            return exact;
        }

        List<string> parts = SplitRaw(setting);
        if (parts.Count == 0)
        {
            return null;
        }

        string last = parts[^1];
        if (parts.Count > 1 && MinecraftFixed.TryGetValue(last, out string? byLast))
        {
            return byLast;
        }

        if (last.StartsWith("soundCategory_", StringComparison.Ordinal))
        {
            string suffix = Tidy(last["soundCategory_".Length..]);
            return suffix.Length == 0 ? "Volume" : suffix + " volume";
        }

        if (parts.Count >= 2 && parts[^2] == "key_key")
        {
            string tidy = Tidy(last);
            if (tidy.Length == 0)
            {
                return "Key";
            }

            return "Key: " + LowerLeading(tidy);
        }

        return null;
    }

    private static string LowerLeading(string tidy)
    {
        int space = tidy.IndexOf(' ');
        string first = space < 0 ? tidy : tidy[..space];
        if (Acronyms.ContainsValue(first))
        {
            return tidy;
        }

        if (char.IsUpper(tidy[0]))
        {
            return char.ToLowerInvariant(tidy[0]) + tidy[1..];
        }

        return tidy;
    }

    private static string FormatSegment(string segment)
    {
        var tokens = new List<string>(4);
        int start = 0;
        for (int i = 0; i <= segment.Length; i++)
        {
            bool split = i == segment.Length || segment[i] is '_' or '-' or ' ';
            if (!split)
            {
                continue;
            }

            if (i > start)
            {
                AddTokens(segment[start..i], tokens);
            }

            start = i + 1;
        }

        if (tokens.Count == 0)
        {
            return "";
        }

        var words = new List<string>(tokens.Count);
        for (int i = 0; i < tokens.Count;)
        {
            if (i + 2 < tokens.Count && Acronyms.TryGetValue(tokens[i] + tokens[i + 1] + tokens[i + 2], out string? three))
            {
                words.Add(three);
                i += 3;
                continue;
            }

            if (i + 1 < tokens.Count && Acronyms.TryGetValue(tokens[i] + tokens[i + 1], out string? two))
            {
                words.Add(two);
                i += 2;
                continue;
            }

            words.Add(Shape(tokens[i], words.Count == 0));
            i++;
        }

        return string.Join(' ', words);
    }

    private static void AddTokens(string chunk, List<string> tokens)
    {
        int i = 0;
        while (i < chunk.Length)
        {
            char c = chunk[i];
            if (!char.IsLetterOrDigit(c))
            {
                i++;
                continue;
            }

            int at = i;
            if (char.IsDigit(c))
            {
                i++;
                while (i < chunk.Length && char.IsDigit(chunk[i]))
                {
                    i++;
                }
            }
            else if (char.IsLower(c))
            {
                i++;
                while (i < chunk.Length && char.IsLower(chunk[i]))
                {
                    i++;
                }
            }
            else
            {
                i++;
                while (i < chunk.Length && char.IsUpper(chunk[i]))
                {
                    i++;
                }

                if (i < chunk.Length && char.IsLower(chunk[i]) && i - at > 1)
                {
                    i--;
                }

                while (i < chunk.Length && char.IsLower(chunk[i]))
                {
                    i++;
                }
            }

            tokens.Add(chunk[at..i]);
        }
    }

    private static string Shape(string token, bool first)
    {
        if (Acronyms.TryGetValue(token, out string? canon))
        {
            return canon;
        }

        string lower = token.ToLowerInvariant();
        if (lower.Length == 0 || !first)
        {
            return lower;
        }

        return char.ToUpperInvariant(lower[0]) + lower[1..];
    }

    private static string[] NormalizePath(string setting)
    {
        List<string> raw = SplitRaw(setting);
        if (raw.Count == 0)
        {
            return [];
        }

        var parts = new List<string>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            string part = Norm(raw[i]);
            if (part.Length > 0)
            {
                parts.Add(part);
            }
        }

        return parts.ToArray();
    }

    private static List<string> SplitRaw(string text)
    {
        var parts = new List<string>(4);
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i != text.Length && text[i] != '.')
            {
                continue;
            }

            if (i > start)
            {
                parts.Add(text[start..i]);
            }

            start = i + 1;
        }

        return parts;
    }

    private static string Norm(string part)
    {
        if (part.Length == 0)
        {
            return "";
        }

        char[] buf = new char[part.Length];
        int n = 0;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c is '_' or '-' or ' ')
            {
                continue;
            }

            buf[n++] = char.ToLowerInvariant(c);
        }

        return n == 0 ? "" : new string(buf, 0, n);
    }

    private static string? Clean(string value)
    {
        string text = value;
        if (text.IndexOf('§') >= 0)
        {
            char[] buf = new char[text.Length];
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '§')
                {
                    if (i + 1 < text.Length)
                    {
                        i++;
                    }

                    continue;
                }

                buf[n++] = text[i];
            }

            text = new string(buf, 0, n);
        }

        text = text.Trim();
        if (text.Length > 0 && text[^1] == ':')
        {
            text = text[..^1].TrimEnd();
        }

        if (text.Length == 0 || text.Length > 60)
        {
            return null;
        }

        if (text.Contains("%s", StringComparison.Ordinal) || text.Contains("%d", StringComparison.Ordinal))
        {
            return null;
        }

        return text;
    }

    private static bool EndsWithPath(string keyPath, string settingPath)
    {
        if (keyPath.Length == settingPath.Length)
        {
            return keyPath == settingPath;
        }

        if (keyPath.Length < settingPath.Length + 1)
        {
            return false;
        }

        return keyPath.EndsWith(settingPath, StringComparison.Ordinal)
            && keyPath[keyPath.Length - settingPath.Length - 1] == '.';
    }

    private static bool HasPart(string path, string part)
    {
        int at = 0;
        while (at <= path.Length - part.Length)
        {
            int found = path.IndexOf(part, at, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            int end = found + part.Length;
            bool left = found == 0 || path[found - 1] == '.';
            bool right = end == path.Length || path[end] == '.';
            if (left && right)
            {
                return true;
            }

            at = found + 1;
        }

        return false;
    }

    private static bool StartsBanned(string lowerKey)
    {
        for (int i = 0; i < BannedPrefixes.Length; i++)
        {
            if (lowerKey.StartsWith(BannedPrefixes[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSettingsPart(string part)
    {
        if (part is "midnightconfig" or "cloth" or "yacl" or "autoconfig")
        {
            return true;
        }

        return part.Contains("config", StringComparison.Ordinal)
            || part.Contains("option", StringComparison.Ordinal)
            || part.Contains("setting", StringComparison.Ordinal)
            || part.Contains("gui", StringComparison.Ordinal)
            || part.Contains("screen", StringComparison.Ordinal)
            || part.Contains("menu", StringComparison.Ordinal);
    }

    private static bool IsHidden(string part)
    {
        return part.EndsWith("tooltip", StringComparison.Ordinal)
            || part.EndsWith("description", StringComparison.Ordinal)
            || part.EndsWith("desc", StringComparison.Ordinal)
            || part.EndsWith("hint", StringComparison.Ordinal)
            || part.EndsWith("info", StringComparison.Ordinal)
            || part.EndsWith("comment", StringComparison.Ordinal)
            || part.EndsWith("warning", StringComparison.Ordinal)
            || part.EndsWith("error", StringComparison.Ordinal);
    }

    private static bool IsLabel(string part)
    {
        return part is "name" or "title" or "label" or "text";
    }

    private static bool IsGeneral(string part)
    {
        return part is "enabled" or "enable" or "value" or "mode" or "type" or "size"
            or "color" or "x" or "y" or "scale" or "speed" or "name" or "id" or "version";
    }

    private sealed class LanguageIndex
    {
        public LanguageIndex(Dictionary<string, List<Hit>> byLast)
        {
            ByLast = byLast;
        }

        public Dictionary<string, List<Hit>> ByLast { get; }
    }

    private readonly struct Hit
    {
        public Hit(string path, string value)
        {
            Path = path;
            Value = value;
        }

        public string Path { get; }

        public string Value { get; }
    }
}
