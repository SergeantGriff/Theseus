using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Theseus.Core.Scanning;

namespace Theseus.Core.Online;

/// <summary>
/// Asks Modrinth whether this exact file is an official one, and whether the mod is brand new. When Modrinth has no record,
/// it asks CurseForge too if there's a key. This can only ever raise one weak flag.
/// </summary>
public sealed partial class ModRecords(Web web, Func<string?> curseForgeKey, TimeProvider? clock = null)
{
    public const int YoungDays = 14, FewDownloads = 500;
    private const int Minecraft = 432;

    [GeneratedRegex("^[a-z0-9_-]{3,64}$")]
    private static partial Regex Plain();

    public async Task Ask(ScanRecord record, CancellationToken stop = default)
    {
        var version = await web.Ask(new Uri($"https://api.modrinth.com/v2/version_file/{record.Sha512}?algorithm=sha512"), null, null, stop).ConfigureAwait(false);
        if (version.Code == 404)
        {
            if (!await AskCurseForge(record, stop).ConfigureAwait(false) || !await LookForImposter(record, stop).ConfigureAwait(false))
            {
                record.Modrinth = Missing(record);
                return;
            }

            record.ModrinthNote = "";
            record.Modrinth = Answer.NeverSeen;
            return;
        }

        if (version.Code != 200 || Text(version.Body, "project_id") is not { Length: > 0 } project || !project.All(char.IsAsciiLetterOrDigit))
        {
            record.Modrinth = Missing(record);
            return;
        }

        var about = await web.Ask(new Uri("https://api.modrinth.com/v2/project/" + project), null, null, stop).ConfigureAwait(false);
        if (about.Code != 200 || Text(about.Body, "published") is not { } day
            || !DateTime.TryParse(day, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var published)
            || !int.TryParse(Text(about.Body, "downloads"), out int downloads))
        {
            record.Modrinth = Missing(record);
            return;
        }

        int days = (int)((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime - published).TotalDays;
        record.Imposter = false;
        record.ModrinthNote = days < YoungDays && downloads < FewDownloads
            ? $"The mod is only {Count(Math.Max(days, 0), "day")} old, with {Count(downloads, "download")}"
            : "";
        record.Modrinth = Answer.Known;
    }

    /// <summary>False when CurseForge should have answered and didn't.</summary>
    private async Task<bool> AskCurseForge(ScanRecord record, CancellationToken stop)
    {
        if (curseForgeKey() is not { Length: > 0 } key)
        {
            return true; // then the note that Windows attached to the download has to do
        }

        var answer = await web.Ask(new Uri($"https://api.curseforge.com/v1/fingerprints/{Minecraft}"), ("x-api-key", key),
            $"{{\"fingerprints\":[{record.CurseForgePrint}]}}", stop).ConfigureAwait(false);
        if (answer.Code is 401 or 403)
        {
            record.CurseForge = Answer.BadKey;
            return true; // a bad key is the same as none
        }

        try
        {
            using var json = JsonDocument.Parse(answer.Code == 200 ? answer.Body : "");
            record.CurseForge = json.RootElement.GetProperty("data").GetProperty("exactMatches").GetArrayLength() > 0 ? Answer.Known : Answer.NeverSeen;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            record.CurseForge = Answer.Down;
            return false;
        }
    }

    // A mod whose ID belongs to a Modrinth project, but whose file isn't one of that project's.
    private async Task<bool> LookForImposter(ScanRecord record, CancellationToken stop)
    {
        record.Imposter = false;
        if (record.CameFromCurseForge || record.ModIds.FirstOrDefault(id => Plain().IsMatch(id)) is not { } mod)
        {
            return true;
        }

        var answer = await web.Ask(new Uri("https://api.modrinth.com/v2/project/" + mod), null, null, stop).ConfigureAwait(false);
        record.Imposter = answer.Code == 200;
        return answer.Code is 200 or 404;
    }

    private static Answer Missing(ScanRecord record) => record.Modrinth is Answer.Known or Answer.NeverSeen ? record.Modrinth : Answer.Down;

    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    private static string? Text(string body, string name)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty(name, out var value) ? value.ToString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
