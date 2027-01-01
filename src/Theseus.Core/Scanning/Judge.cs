namespace Theseus.Core.Scanning;

public enum Outcome
{
    /// <summary>Some answers are still missing.</summary>
    Waiting,

    /// <summary>All three passed. It goes in, with no notification.</summary>
    Clean,

    /// <summary>All passed, but VirusTotal has never seen the file. It goes in, with a mild notification.</summary>
    CleanButNew,

    /// <summary>One Scan Method has a weak flag. It goes in, marked Suspicious.</summary>
    Suspicious,

    /// <summary>It stays out until the user chooses.</summary>
    Hold,

    /// <summary>One serious flag.</summary>
    Quarantine
}

public enum HoldReason { None, FakeSite, CannotRead, NeedsReview, TwoMethods, NewAbility }

/// <param name="Outcome">What happens to the mod.</param>
/// <param name="Why">Why it's held, when it is.</param>
/// <param name="Flags">Every flag that counts, the serious ones first, with one for each topic.</param>
/// <param name="Methods">How many of the three Scan Methods flagged it.</param>
/// <param name="WaitingFor">The methods that haven't answered.</param>
public sealed record Decision(Outcome Outcome, HoldReason Why, IReadOnlyList<Flag> Flags, int Methods, IReadOnlyList<ScanMethod> WaitingFor);

/// <summary>
/// Decides what happens to a mod after its scans. One serious flag from any method is enough, and a pass never cancels a flag.
/// Adapted from the tested prototype, with the table under "What happens after a scan" in the blueprint.
/// </summary>
public static class Judge
{
    /// <param name="onTrial">Rules that flagged a mod that was fine before. Until the user has looked at that, they can only warn.</param>
    public static Decision Decide(ScanRecord record, ScanSettings settings, IReadOnlySet<string>? onTrial = null)
    {
        var flags = Flags(record, settings, onTrial);
        int methods = flags.Select(f => f.Method).Distinct().Count();
        var waiting = WaitingFor(record, settings);
        Decision Is(Outcome outcome, HoldReason why = HoldReason.None) => new(outcome, why, flags, methods, waiting);

        if (flags.Any(f => f.Serious))
        {
            return Is(Outcome.Quarantine); // no need to wait for the others
        }

        bool trusted = record.Trusted is not null;
        if (record.Site == SiteStanding.Imitates && !trusted)
        {
            return Is(Outcome.Hold, HoldReason.FakeSite); // even if every scan passes
        }

        if (settings.UseTheseusScanner && record.Read == ReadState.CannotRead && !trusted)
        {
            return Is(Outcome.Hold, HoldReason.CannotRead);
        }

        if (settings.UseTheseusScanner && record.New is not null && !trusted)
        {
            return Is(Outcome.Hold, HoldReason.NewAbility); // the user decides, whatever the scans say
        }

        if (waiting.Count > 0)
        {
            return Is(Outcome.Waiting);
        }

        if (methods >= 2)
        {
            return Is(Outcome.Hold, HoldReason.TwoMethods);
        }

        bool neverSeen = settings.UseVirusTotal && record.VirusTotal == Answer.NeverSeen;
        if (neverSeen && flags.Any(f => f.NeedsReview))
        {
            return Is(Outcome.Hold, HoldReason.NeedsReview);
        }

        return methods == 1 ? Is(Outcome.Suspicious) : neverSeen && !trusted ? Is(Outcome.CleanButNew) : Is(Outcome.Clean);
    }

    /// <summary>Trusting a mod accepts the flags it has right now, and nothing that comes later.</summary>
    public static Trust TrustNow(ScanRecord record, ScanSettings settings, DateTime when) =>
        new(when, AllFlags(record, settings).GroupBy(Key).ToDictionary(g => g.Key, g => g.Max(Heaviness)), record.EnginesFlagged);

    private static List<ScanMethod> WaitingFor(ScanRecord record, ScanSettings settings)
    {
        var waiting = new List<ScanMethod>();
        if (settings.UseTheseusScanner && record.Read is ReadState.NotYet or ReadState.FailedOnce)
        {
            waiting.Add(ScanMethod.TheseusScanner);
        }

        if (settings.UseVirusTotal && record.VirusTotal is not (Answer.Known or Answer.NeverSeen))
        {
            waiting.Add(ScanMethod.VirusTotal);
        }

        if (settings.UseModrinth && record.Modrinth is not (Answer.Known or Answer.NeverSeen))
        {
            waiting.Add(ScanMethod.ModrinthRecords);
        }

        return waiting;
    }

    private static List<Flag> Flags(ScanRecord record, ScanSettings settings, IReadOnlySet<string>? onTrial)
    {
        var flags = AllFlags(record, settings);
        if (record.Trusted is { } trust)
        {
            // Something new is a flag it didn't have that day, a flag that got more serious, or more VirusTotal engines.
            flags.RemoveAll(f => f.Method == ScanMethod.VirusTotal
                ? record.EnginesFlagged <= trust.EnginesFlagged
                : trust.Accepted.TryGetValue(Key(f), out int then) && Heaviness(f) <= then);
        }

        if (onTrial is { Count: > 0 })
        {
            flags = [.. flags.Select(f => f is { Serious: true, Rules.Count: > 0 } && f.Rules.All(onTrial.Contains) ? f with { Serious = false, NeedsReview = true } : f)];
        }

        return [.. flags.GroupBy(f => (f.Method, f.Topic)).Select(g => g.OrderByDescending(Heaviness).First()).OrderByDescending(Heaviness).ThenBy(f => f.Method)];
    }

    private static int Heaviness(Flag flag) => flag.Serious ? 2 : flag.NeedsReview ? 1 : 0;

    private static string Key(Flag flag) => flag.Method + ":" + flag.Topic;

    private static List<Flag> AllFlags(ScanRecord record, ScanSettings settings)
    {
        var flags = new List<Flag>();
        if (settings.UseTheseusScanner)
        {
            flags.AddRange(record.OwnFlags);
            if (record.LooksLike.Length > 0)
            {
                flags.Add(new Flag(ScanMethod.TheseusScanner, false, false, "dna", $"Its code looks like {record.LooksLike}, which was quarantined"));
            }
        }

        if (settings.UseVirusTotal && record.EnginesFlagged > 0)
        {
            bool enough = record.EnginesFlagged >= settings.Strictness;
            flags.Add(new Flag(ScanMethod.VirusTotal, enough, false, "engines", $"{record.EnginesFlagged} of {record.Engines} engines flagged it"));
        }

        if (settings.UseModrinth)
        {
            // Anything about Modrinth is one weak flag, never more.
            if (record.Modrinth == Answer.Known && record.ModrinthNote.Length > 0)
            {
                flags.Add(new Flag(ScanMethod.ModrinthRecords, false, false, "record", record.ModrinthNote));
            }
            else if (record.Modrinth == Answer.NeverSeen && !record.CameFromCurseForge)
            {
                flags.Add(new Flag(ScanMethod.ModrinthRecords, false, false, "record",
                    record.Imposter ? "It says it's a Modrinth mod, but it isn't one of its official files" : "No record of it"));
            }
        }

        return flags;
    }
}
