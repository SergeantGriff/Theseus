using System.Text.RegularExpressions;
using Theseus.Core.Scanning;

namespace Theseus.Tests;

/// <summary>Stage 2: every row of "What happens after a scan" in the blueprint, and the rules under it.</summary>
internal static class JudgeTests
{
    private static readonly ScanSettings Normal = new();

    private static ScanRecord Passed() => new()
    {
        Sha256 = new string('a', 64), Name = "mod.jar", Read = ReadState.Read, VirusTotal = Answer.Known, Engines = 70, Modrinth = Answer.Known
    };

    private static ScanRecord With(Action<ScanRecord> change)
    {
        var record = Passed();
        change(record);
        return record;
    }

    private static Flag Scanner(bool serious = false, bool review = false, string topic = "x") => new(ScanMethod.TheseusScanner, serious, review, topic, "a reason");

    private static void Row(string what, ScanRecord record, Outcome outcome, HoldReason why = HoldReason.None, ScanSettings? settings = null)
    {
        var got = Judge.Decide(record, settings ?? Normal);
        Checks.That(what, got.Outcome == outcome && got.Why == why, $"{got.Outcome}, {got.Why}");
    }

    public static void Run(string checker)
    {
        Checks.Section("What happens after a scan");
        Row("all three pass: it goes in", Passed(), Outcome.Clean);
        Row("all pass, but VirusTotal has never seen it: it goes in, with RatScanner recommended", With(r => r.VirusTotal = Answer.NeverSeen), Outcome.CleanButNew);
        Row("one weak flag from the Theseus scanner: Suspicious", With(r => r.OwnFlags = [Scanner()]), Outcome.Suspicious);
        Row("one weak flag from VirusTotal: Suspicious", With(r => r.EnginesFlagged = 3), Outcome.Suspicious);
        Row("one weak flag from Modrinth: Suspicious", With(r => r.Modrinth = Answer.NeverSeen), Outcome.Suspicious);
        Row("\"Needs review\" and VirusTotal has never seen it: held", With(r => { r.OwnFlags = [Scanner(review: true)]; r.VirusTotal = Answer.NeverSeen; }), Outcome.Hold, HoldReason.NeedsReview);
        Row("\"Needs review\" and VirusTotal knows it: Suspicious", With(r => r.OwnFlags = [Scanner(review: true)]), Outcome.Suspicious);
        Row("weak flags from two methods: held", With(r => { r.OwnFlags = [Scanner()]; r.Modrinth = Answer.NeverSeen; }), Outcome.Hold, HoldReason.TwoMethods);
        Row("two weak flags from one method aren't two methods", With(r => r.OwnFlags = [Scanner(topic: "a"), Scanner(topic: "b")]), Outcome.Suspicious);
        Row("one serious flag: Quarantine", With(r => r.OwnFlags = [Scanner(serious: true)]), Outcome.Quarantine);
        Row("a pass never cancels a flag: serious with two passes is still Quarantine", With(r => r.EnginesFlagged = 4), Outcome.Quarantine);
        Row("a serious flag doesn't wait for the other methods", With(r => { r.OwnFlags = [Scanner(serious: true)]; r.VirusTotal = Answer.Down; r.Modrinth = Answer.None; }), Outcome.Quarantine);
        Row("the file can't be read twice: held", With(r => r.Read = ReadState.CannotRead), Outcome.Hold, HoldReason.CannotRead);
        Row("the file can't be read once: it's tried again", With(r => r.Read = ReadState.FailedOnce), Outcome.Waiting);
        Row("VirusTotal is down: it waits", With(r => r.VirusTotal = Answer.Down), Outcome.Waiting);
        Row("the daily limit is used up: it waits", With(r => r.VirusTotal = Answer.LimitReached), Outcome.Waiting);
        Row("the key isn't accepted: it waits", With(r => r.VirusTotal = Answer.BadKey), Outcome.Waiting);
        Row("a site that imitates a real one: held, even though every scan passed", With(r => r.Site = SiteStanding.Imitates), Outcome.Hold, HoldReason.FakeSite);
        Row("an unfamiliar site is a warning, not a flag", With(r => r.Site = SiteStanding.Unfamiliar), Outcome.Clean);
        Row("an unfamiliar site and one weak flag are still one method", With(r => { r.Site = SiteStanding.Unfamiliar; r.OwnFlags = [Scanner()]; }), Outcome.Suspicious);
        Row("no Modrinth record, but it came from CurseForge: no flag", With(r => { r.Modrinth = Answer.NeverSeen; r.SiteName = "mediafilez.forgecdn.net"; }), Outcome.Clean);
        Row("no Modrinth record, but CurseForge knows the file: no flag", With(r => { r.Modrinth = Answer.NeverSeen; r.CurseForge = Answer.Known; }), Outcome.Clean);
        Row("an imposter is one weak flag, never more", With(r => { r.Modrinth = Answer.NeverSeen; r.Imposter = true; }), Outcome.Suspicious);

        Checks.That("two clues about the same thing count as one",
            Judge.Decide(With(r => r.OwnFlags = [Scanner(topic: "browser"), Scanner(review: true, topic: "browser")]), Normal).Flags is [{ NeedsReview: true }]);

        Checks.Section("Strictness, methods that are off, and trust");
        for (int n = 1; n <= 7; n++)
        {
            var settings = Normal with { Strictness = n };
            Checks.That($"strictness {n}: {n} engines quarantine, {n - 1} don't",
                Judge.Decide(With(r => r.EnginesFlagged = n), settings).Outcome == Outcome.Quarantine
                && Judge.Decide(With(r => r.EnginesFlagged = n - 1), settings).Outcome == (n == 1 ? Outcome.Clean : Outcome.Suspicious));
        }

        Checks.That("strictness can't be set outside 1 to 7", (Normal with { Strictness = 0 }).Strictness == 1 && (Normal with { Strictness = 99 }).Strictness == 7);
        Row("a method that's off is never waited for", With(r => { r.VirusTotal = Answer.None; r.Modrinth = Answer.None; r.Read = ReadState.NotYet; }), Outcome.Clean,
            settings: new ScanSettings { UseTheseusScanner = false, UseVirusTotal = false, UseModrinth = false });

        ScanRecord Trusted(Action<ScanRecord> before, Action<ScanRecord> after)
        {
            var record = With(before);
            record.Trusted = Judge.TrustNow(record, Normal, DateTime.UtcNow);
            after(record);
            return record;
        }

        Row("a trusted mod stays, whatever it was flagged for", Trusted(r => { r.EnginesFlagged = 5; r.OwnFlags = [Scanner(serious: true)]; }, _ => { }), Outcome.Clean);
        Row("a trusted mod with fewer engines than before stays", Trusted(r => r.EnginesFlagged = 5, r => r.EnginesFlagged = 4), Outcome.Clean);
        Row("a trusted mod that more engines flag gets a fresh decision", Trusted(r => r.EnginesFlagged = 5, r => r.EnginesFlagged = 9), Outcome.Quarantine);
        Row("a trusted mod with a new weak flag is only Suspicious", Trusted(r => r.OwnFlags = [Scanner(serious: true)], r => r.EnginesFlagged = 1), Outcome.Suspicious);
        Row("a flag that got more serious counts as new", Trusted(r => r.OwnFlags = [Scanner()], r => r.OwnFlags = [Scanner(serious: true)]), Outcome.Quarantine);
        Row("a flag that got milder doesn't", Trusted(r => r.OwnFlags = [Scanner(serious: true)], r => r.OwnFlags = [Scanner()]), Outcome.Clean);
        Row("trusting a mod from a fake site settles that too", Trusted(r => r.Site = SiteStanding.Imitates, _ => { }), Outcome.Clean);

        Checks.Section("The mod checker's words");
        foreach (var ((level, label), rating) in CheckerRating.Table)
        {
            Checks.That($"{level}, {label}: {rating}", CheckerRating.Read(level, label, false, out bool odd) == rating && !odd);
        }

        Checks.That("red is serious whatever it's called, such as Infostealer", CheckerRating.Read("red", "Infostealer", false, out _) == Rating.Serious);
        Checks.That("red stays serious when part of the file couldn't be read", CheckerRating.Read("red", "Malicious", true, out _) == Rating.Serious);
        Checks.That("a mild rating that's incomplete counts as unreadable", CheckerRating.Read("amber", "Worth a look", true, out _) == Rating.Unreadable);
        Checks.That("a rating nobody has seen before is weak, and gets logged", CheckerRating.Read("amber", "Something new", false, out bool surprise) == Rating.Weak && surprise);

        // If an update to the checker adds or renames a rating, this fails and somebody has to look at it.
        string page = File.ReadAllText(checker);
        int from = page.IndexOf("\nfunction score(findings", StringComparison.Ordinal), to = page.IndexOf("/* ================= UI", StringComparison.Ordinal);
        var labels = Regex.Matches(page[from..to], @"label\s*=\s*([^;]{1,120});").SelectMany(m => Regex.Matches(m.Groups[1].Value, "'([^']+)'")).Select(m => m.Groups[1].Value).ToHashSet();
        Checks.That("the checker's ratings are still exactly the ones in the table", labels.SetEquals(CheckerRating.Table.Keys.Select(k => k.Label)),
            string.Join(", ", labels.Except(CheckerRating.Table.Keys.Select(k => k.Label))));
    }
}
