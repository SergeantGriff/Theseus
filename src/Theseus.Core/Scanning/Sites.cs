using System.Globalization;
using System.Text;

namespace Theseus.Core.Scanning;

public enum SiteStanding
{
    /// <summary>Windows kept no note about where the file came from.</summary>
    Unknown,
    Trusted,

    /// <summary>A warning, not a flag. It never counts against the mod.</summary>
    Unfamiliar,

    /// <summary>Its name is almost the same as a real one. The mod is held until the user chooses.</summary>
    Imitates
}

/// <summary>Tells trusted sites, unfamiliar sites, and sites that pretend to be a real one apart.</summary>
public static class Sites
{
    private static readonly string[] CurseForge = ["curseforge.com", "forgecdn.net"];
    private static readonly (string Site, string Real)[] BuiltIn = [("modrinth.com", "modrinth.com"), ("curseforge.com", "curseforge.com"), ("forgecdn.net", "curseforge.com")];

    // Letters that look alike, turned into one of them.
    private static readonly Dictionary<char, char> LookAlikes = new()
    {
        ['0'] = 'o', ['1'] = 'l', ['i'] = 'l', ['|'] = 'l', ['3'] = 'e', ['5'] = 's', ['а'] = 'a', ['с'] = 'c', ['е'] = 'e', ['о'] = 'o',
        ['р'] = 'p', ['х'] = 'x', ['у'] = 'y', ['і'] = 'l', ['ԁ'] = 'd', ['һ'] = 'h', ['ո'] = 'n', ['ı'] = 'l', ['ɡ'] = 'g', ['ο'] = 'o', ['ν'] = 'v'
    };

    public static bool IsCurseForge(string site) => CurseForge.Any(s => Belongs(site, s));

    /// <param name="site">The site's name, such as cdn.modrinth.com.</param>
    /// <param name="alsoTrusted">Sites the user added.</param>
    /// <param name="imitated">The real site, when this one pretends to be it.</param>
    public static SiteStanding Look(string site, IEnumerable<string> alsoTrusted, out string imitated, IReadOnlyCollection<string>? removed = null)
    {
        imitated = "";
        site = Clean(site);
        if (site.Length == 0)
        {
            return SiteStanding.Unknown;
        }

        if (removed is { Count: > 0 } && BuiltIn.Any(b => Belongs(site, b.Site) && removed.Contains(b.Real)))
        {
            return SiteStanding.Unfamiliar; // the real one, and the user doesn't trust it
        }

        if (BuiltIn.Any(b => Belongs(site, b.Site)) || alsoTrusted.Any(t => Belongs(site, Clean(t))))
        {
            return SiteStanding.Trusted;
        }

        string[] parts = Readable(site).Split('.');
        foreach (var (real, name) in BuiltIn)
        {
            string brand = Skeleton(real.Split('.')[0]);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = Skeleton(parts[i]);
                bool ending = i == parts.Length - 1 && parts.Length > 1;
                if (!ending && (part.Contains(brand, StringComparison.Ordinal) || Distance(part, brand) <= (brand.Length >= 9 ? 2 : 1)))
                {
                    imitated = name;
                    return SiteStanding.Imitates;
                }
            }
        }

        return SiteStanding.Unfamiliar;
    }

    /// <summary>A site's name as the user typed it, or null when it isn't one.</summary>
    public static string? FromUser(string text)
    {
        text = text.Trim();
        text = Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var address) ? Clean(address.IdnHost) : "";
        return text.Length is > 3 and <= 253 && text.Contains('.') && !text.EndsWith('.') && Uri.CheckHostName(text) == UriHostNameType.Dns ? text : null;
    }

    private static bool Belongs(string site, string to) => to.Length > 0 && (site == to || site.EndsWith("." + to, StringComparison.Ordinal));

    private static string Clean(string site)
    {
        site = site.Trim().TrimEnd('.').ToLowerInvariant();
        return site.StartsWith("www.", StringComparison.Ordinal) ? site[4..] : site;
    }

    // Names with foreign letters travel as xn--something. This brings the real letters back.
    private static string Readable(string site)
    {
        try
        {
            return new IdnMapping { AllowUnassigned = true }.GetUnicode(site);
        }
        catch (ArgumentException)
        {
            return site;
        }
    }

    private static string Skeleton(string name)
    {
        var plain = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c != '-')
            {
                plain.Append(LookAlikes.GetValueOrDefault(c, c));
            }
        }

        return plain.Replace("rn", "m").Replace("vv", "w").ToString();
    }

    /// <summary>How many letters have to be added, removed, changed or swapped to turn one name into the other.</summary>
    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }
}
