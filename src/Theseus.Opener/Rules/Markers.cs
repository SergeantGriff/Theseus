using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Theseus.Opener.Rules;

/// <summary>
/// 296 texts taken from real malware by jSus (0BSD) and jNeedle (MIT), which includes nekodetector's patterns.
/// reference/research/make_markers.py explains how much each one counts.
/// </summary>
internal static class Markers
{
    internal sealed record Marker(
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("level")] string Level,
        [property: JsonPropertyName("family")] string? Family,
        [property: JsonPropertyName("within")] bool Within);

    public static IReadOnlyList<Marker> All { get; } = Load();

    private static readonly Dictionary<string, Marker> Whole = All.ToDictionary(m => m.Text, StringComparer.Ordinal);
    private static readonly Marker[] Inside = [.. All.Where(m => m.Within)];
    private static readonly SearchValues<string> AnyInside = SearchValues.Create([.. Inside.Select(m => m.Text)], StringComparison.Ordinal);

    public static void Check(ClassFile code, string where, Findings findings)
    {
        foreach (string text in code.Texts)
        {
            CheckText(text, where, findings);
        }

        foreach (string used in code.UsedClasses)
        {
            CheckText(used.Replace('/', '.'), where, findings);
        }
    }

    /// <summary>For settings files and scripts: only the markers that are special enough to count inside a longer text.</summary>
    public static void CheckInside(string text, string where, Findings findings)
    {
        if (text.AsSpan().ContainsAny(AnyInside))
        {
            foreach (var marker in Inside.Where(m => text.Contains(m.Text, StringComparison.Ordinal)))
            {
                Report(marker, where, findings);
            }
        }
    }

    private static void CheckText(string text, string where, Findings findings)
    {
        if (Whole.TryGetValue(text, out var marker))
        {
            Report(marker, where, findings);
        }
        else
        {
            CheckInside(text, where, findings);
        }
    }

    private static void Report(Marker marker, string where, Findings findings)
    {
        switch (marker.Level)
        {
            case "known":
                findings.Add("known-malware", Weight.Serious, "known-malware",
                    marker.Family is null ? "It contains text from known malware" : $"It contains text from known malware ({marker.Family})", where);
                break;
            case "target":
                findings.Add("theft-target", Weight.Review, "theft-target", "It names something that password and account stealers look for", where);
                break;
            default:
                findings.Add("malware-hint", Weight.Mild, "malware-hint", "It contains text that some malware also uses", where);
                break;
        }
    }

    private static List<Marker> Load()
    {
        using var stream = typeof(Markers).Assembly.GetManifestResourceStream("markers.json")!;
        return JsonSerializer.Deserialize<List<Marker>>(stream)!;
    }
}
