using System.Text.Json;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Core.Online;

/// <summary>How many questions were asked. It's saved, so restarting Theseus never goes over the limit.</summary>
public sealed class VirusTotalUse
{
    public string Day { get; set; } = "";
    public int Today { get; set; }
    public List<DateTime> LastMinute { get; set; } = [];
}

/// <summary>
/// Compares a file's fingerprint with about 70 antivirus programs. It can only look a fingerprint up: there's no code here
/// that could upload a file. A free key allows 4 questions a minute and 500 a day.
/// </summary>
public sealed class VirusTotal(Web web, SealedTable<VirusTotalUse> use, Func<string> key, TimeProvider? clock = null)
{
    public const int PerMinute = 4, PerDay = 500;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    /// <summary>How long until the next question may be asked.</summary>
    public TimeSpan Wait()
    {
        var recent = use.Data.LastMinute;
        recent.RemoveAll(t => (Now - t).Duration() >= TimeSpan.FromMinutes(1));
        return recent.Count < PerMinute ? TimeSpan.Zero : TimeSpan.FromMinutes(1) - (Now - recent.Min());
    }

    public bool UsedUpToday
    {
        get
        {
            string day = Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (use.Data.Day != day)
            {
                use.Data.Day = day;
                use.Data.Today = 0;
            }

            return use.Data.Today >= PerDay;
        }
    }

    /// <summary>Asks about one file and writes the answer in its record. The caller waits for <see cref="Wait"/> first.</summary>
    public async Task Ask(ScanRecord record, CancellationToken stop = default)
    {
        if (UsedUpToday)
        {
            record.VirusTotal = Missing(record, Answer.LimitReached);
            return;
        }

        if (Wait() > TimeSpan.Zero)
        {
            return;
        }

        if (key().Length == 0)
        {
            record.VirusTotal = Missing(record, Answer.BadKey); // no need to ask
            return;
        }

        use.Data.LastMinute.Add(Now);
        use.Data.Today++;
        use.Save(); // before asking, so a crash can't lose count

        var answer = await web.Ask(new Uri("https://www.virustotal.com/api/v3/files/" + record.Sha256), ("x-apikey", key()), null, stop).ConfigureAwait(false);
        switch (answer.Code)
        {
            case 200 when Count(answer.Body) is { All: > 0 } count:
                (record.EnginesFlagged, record.Engines) = count;
                record.VirusTotal = Answer.Known;
                break;
            case 200 when Count(answer.Body) is not null: // it knows the name of the file, but no engine has looked at it
            case 404:
                record.VirusTotal = Answer.NeverSeen;
                record.EnginesFlagged = record.Engines = 0;
                break;
            case 429:
                record.VirusTotal = Missing(record, Answer.LimitReached);
                break;
            case 401 or 403:
                record.VirusTotal = Missing(record, Answer.BadKey);
                break;
            default:
                record.VirusTotal = Missing(record, Answer.Down);
                break;
        }
    }

    // When a mod that was scanned before is asked about again and nobody answers, the earlier answer still counts.
    private static Answer Missing(ScanRecord record, Answer why) => record.VirusTotal is Answer.Known or Answer.NeverSeen ? record.VirusTotal : why;

    private static (int Flagged, int All)? Count(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var stats = json.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("last_analysis_stats");
            int Number(string name) => stats.TryGetProperty(name, out var n) && n.TryGetInt32(out int i) ? i : 0;
            int flagged = Number("malicious") + Number("suspicious");
            return (flagged, flagged + Number("undetected") + Number("harmless"));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
