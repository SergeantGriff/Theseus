using System.Text;
using Theseus.Core.Online;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>Stage 2: VirusTotal, Modrinth, CurseForge and where a file came from, with a pretend internet.</summary>
internal static class OnlineTests
{
    private static readonly DateTimeOffset Day = new(2027, 1, 15, 12, 0, 0, TimeSpan.Zero);

    private static ScanRecord New(string id = "") => new() { Sha256 = new string('b', 64), Sha512 = new string('c', 128), CurseForgePrint = 12345, ModIds = id.Length == 0 ? [] : [id] };

    private static string Stats(int malicious, int suspicious) =>
        $"{{\"data\":{{\"attributes\":{{\"last_analysis_stats\":{{\"malicious\":{malicious},\"suspicious\":{suspicious},\"undetected\":60,\"harmless\":5,\"timeout\":2}}}}}}}}";

    public static async Task Run(string work)
    {
        Checks.Section("Going online");
        var web = new Web(new PretendInternet(_ => (200, "")));
        foreach (string bad in new[] { "http://api.modrinth.com/v2/", "https://example.com/", "https://api.modrinth.com.example.com/", "https://api.modrinth.com:8443/", "https://user" + "@api.modrinth.com/", "https://virustotal.com/" })
        {
            bool refused = false;
            try
            {
                await web.Ask(new Uri(bad));
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }

            Checks.That("refuses to talk to " + bad, refused);
        }

        Checks.Section("VirusTotal");
        byte[] key = new byte[32];
        int code = 200;
        string body = Stats(3, 1);
        var internet = new PretendInternet(_ => (code, body));
        var clock = new PretendClock(Day);
        string path = Path.Combine(work, "vt.txt");
        VirusTotal Make() => new(new Web(internet), new SealedTable<VirusTotalUse>(path, key), () => "test-key", clock);
        var vt = Make();
        async Task<ScanRecord> Ask(ScanRecord? r = null)
        {
            r ??= New();
            clock.Now += TimeSpan.FromMinutes(2);
            await vt.Ask(r);
            return r;
        }

        var record = await Ask();
        Checks.That("malicious and suspicious are counted together", record is { VirusTotal: Answer.Known, EnginesFlagged: 4, Engines: 69 }, $"{record.EnginesFlagged} of {record.Engines}");
        Checks.That("only the fingerprint is sent", internet.Asked is [{ Body: "" }] && internet.Asked[0].Address == "https://www.virustotal.com/api/v3/files/" + record.Sha256);
        foreach (var (status, answer) in new[] { (404, Answer.NeverSeen), (429, Answer.LimitReached), (401, Answer.BadKey), (403, Answer.BadKey), (503, Answer.Down), (0, Answer.Down), (302, Answer.Down) })
        {
            code = status;
            Checks.That($"answer {status} means {answer}", (await Ask()).VirusTotal == answer);
        }

        code = 200;
        body = "not what was expected";
        Checks.That("an answer that makes no sense counts as no answer", (await Ask()).VirusTotal == Answer.Down);
        body = Stats(2, 0);
        record = await Ask();
        code = 503;
        Checks.That("when it's down during a re-check, the earlier answer still counts", (await Ask(record)) is { VirusTotal: Answer.Known, EnginesFlagged: 2 });

        code = 200;
        clock.Now += TimeSpan.FromMinutes(5);
        int before = internet.Asked.Count;
        for (int i = 0; i < 10; i++)
        {
            await vt.Ask(New());
        }

        Checks.That("never more than 4 questions in a minute", internet.Asked.Count - before == 4, (internet.Asked.Count - before).ToString());
        vt = Make();
        await vt.Ask(New());
        Checks.That("and a restart doesn't reset that", internet.Asked.Count - before == 4 && vt.Wait() > TimeSpan.Zero);

        before = internet.Asked.Count;
        clock.Now = Day.AddDays(1).Date;
        int most = 0;
        for (int i = 0; i < 600; i++)
        {
            var one = New();
            clock.Now += TimeSpan.FromSeconds(16);
            await vt.Ask(one);
            most += one.VirusTotal == Answer.Known ? 1 : 0;
        }

        Checks.That("never more than 500 in a day", internet.Asked.Count - before == 500 && most == 500 && vt.UsedUpToday, (internet.Asked.Count - before).ToString());
        clock.Now += TimeSpan.FromDays(1);
        Checks.That("the next day it can ask again", (await Ask()).VirusTotal == Answer.Known);

        Checks.Section("Modrinth and CurseForge");
        var pages = new Dictionary<string, (int, string)>();
        internet = new PretendInternet(r => pages.TryGetValue(r.RequestUri!.AbsolutePath, out var page) ? page : (404, ""));
        string? forgeKey = null;
        var records = new ModRecords(new Web(internet), () => forgeKey, new PretendClock(Day));
        string file = "/v2/version_file/" + New().Sha512;
        async Task<ScanRecord> Look(ScanRecord r)
        {
            await records.Ask(r);
            return r;
        }

        pages[file] = (200, "{\"project_id\":\"AbC123\"}");
        pages["/v2/project/AbC123"] = (200, "{\"published\":\"2026-01-01T00:00:00Z\",\"downloads\":90000}");
        Checks.That("an official file passes", (await Look(New())) is { Modrinth: Answer.Known, ModrinthNote: "" });
        pages["/v2/project/AbC123"] = (200, "{\"published\":\"2027-01-12T00:00:00.123456Z\",\"downloads\":12}");
        Checks.That("a mod that's 3 days old with 12 downloads gets a note", (await Look(New())).ModrinthNote == "The mod is only 3 days old, with 12 downloads", (await Look(New())).ModrinthNote);
        pages["/v2/project/AbC123"] = (200, "{\"published\":\"2027-01-12T00:00:00Z\",\"downloads\":500}");
        Checks.That("a new mod with 500 downloads doesn't", (await Look(New())).ModrinthNote == "");
        pages["/v2/project/AbC123"] = (200, "{\"published\":\"2027-01-01T00:00:00Z\",\"downloads\":3}");
        Checks.That("a mod that's 14 days old doesn't either", (await Look(New())).ModrinthNote == "");
        pages[file] = (503, "");
        Checks.That("when Modrinth is down, it waits", (await Look(New())).Modrinth == Answer.Down);
        pages[file] = (200, "{\"project_id\":\"../../evil\"}");
        Checks.That("a strange project name isn't followed", (await Look(New())).Modrinth == Answer.Down);

        pages.Remove(file);
        Checks.That("no record of it", (await Look(New("somemod"))) is { Modrinth: Answer.NeverSeen, Imposter: false, CurseForge: Answer.None });
        pages["/v2/project/somemod"] = (200, "{}");
        Checks.That("it uses the ID of a Modrinth mod, but isn't one of its files: imposter", (await Look(New("somemod"))).Imposter);
        var fromForge = New("somemod");
        fromForge.SiteName = "edge.forgecdn.net";
        Checks.That("a file from CurseForge is never called an imposter", !(await Look(fromForge)).Imposter);

        forgeKey = "forge-key";
        pages["/v1/fingerprints/432"] = (200, "{\"data\":{\"exactMatches\":[{\"id\":1}]}}");
        Checks.That("with a key, CurseForge is asked and knows the file", (await Look(New("somemod"))) is { CurseForge: Answer.Known, Imposter: false, Modrinth: Answer.NeverSeen });
        Checks.That("CurseForge only gets the fingerprint", internet.Asked.Last(a => a.Address.Contains("curseforge")).Body == "{\"fingerprints\":[12345]}");
        pages["/v1/fingerprints/432"] = (200, "{\"data\":{\"exactMatches\":[]}}");
        Checks.That("CurseForge doesn't know the file either", (await Look(New())) is { CurseForge: Answer.NeverSeen, CameFromCurseForge: false });
        pages["/v1/fingerprints/432"] = (500, "");
        Checks.That("when CurseForge should answer and doesn't, it waits", (await Look(New())).Modrinth == Answer.Down);
        pages["/v1/fingerprints/432"] = (403, "");
        Checks.That("a CurseForge key that's refused is the same as none", (await Look(New())) is { Modrinth: Answer.NeverSeen, CurseForge: Answer.BadKey });

        Checks.Section("Where a file came from");
        foreach (var (site, standing, real) in new[]
        {
            ("cdn.modrinth.com", SiteStanding.Trusted, ""), ("www.curseforge.com", SiteStanding.Trusted, ""), ("mediafilez.forgecdn.net", SiteStanding.Trusted, ""),
            ("my-own-site.org", SiteStanding.Trusted, ""), ("files.my-own-site.org", SiteStanding.Trusted, ""),
            ("example.com", SiteStanding.Unfamiliar, ""), ("github.com", SiteStanding.Unfamiliar, ""), ("files.minecraftforge.net", SiteStanding.Unfamiliar, ""),
            ("www.planetminecraft.com", SiteStanding.Unfamiliar, ""), ("optifine.net", SiteStanding.Unfamiliar, ""), ("modding.example", SiteStanding.Unfamiliar, ""), ("", SiteStanding.Unknown, ""),
            ("modrlnth.example", SiteStanding.Imitates, "modrinth.com"), ("modrinth.net", SiteStanding.Imitates, "modrinth.com"), ("modrinht.com", SiteStanding.Imitates, "modrinth.com"),
            ("modrinth.com.example.ru", SiteStanding.Imitates, "modrinth.com"), ("m0drinth.com", SiteStanding.Imitates, "modrinth.com"), ("modrinth-downloads.com", SiteStanding.Imitates, "modrinth.com"),
            ("curseforqe.com", SiteStanding.Imitates, "curseforge.com"), ("curse-forge.com", SiteStanding.Imitates, "curseforge.com"), ("cursforge.com", SiteStanding.Imitates, "curseforge.com"),
            ("mоdrinth.com", SiteStanding.Imitates, "modrinth.com"), ("xn--mdrinth-9ig.com", SiteStanding.Imitates, "modrinth.com"), ("edge.forgecdm.net", SiteStanding.Imitates, "curseforge.com")
        })
        {
            var got = Sites.Look(site, ["my-own-site.org"], out string imitated);
            Checks.That($"{(site.Length == 0 ? "no note" : site)}: {standing}{(real.Length > 0 ? " " + real : "")}", got == standing && imitated == real, $"{got} {imitated}");
        }

        Checks.That("Windows' note gives the site", DownloadNote.Read("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://modrinth.com/mod/x\r\nHostUrl=https://cdn.modrinth.com/data/x.jar\r\n") == "cdn.modrinth.com");
        Checks.That("a note without the file's address falls back to the page", DownloadNote.Read("[ZoneTransfer]\nZoneId=3\nReferrerUrl=https://www.curseforge.com/x\nHostUrl=about:internet\n") == "www.curseforge.com");
        Checks.That("a note that says nothing gives nothing", DownloadNote.Read("[ZoneTransfer]\nZoneId=3\n") == "" && DownloadNote.Read("") == "");

        Checks.Section("Saving and fingerprints");
        string table = Path.Combine(work, "table.txt");
        var saved = new SealedTable<VirusTotalUse>(table, key);
        saved.Data.Today = 1;
        saved.Save();
        saved.Data.Today = 2;
        saved.Save();
        Checks.That("a saved table comes back", new SealedTable<VirusTotalUse>(table, key) is { Data.Today: 2, Problem: null });
        string all = File.ReadAllText(table);
        File.WriteAllText(table, all.Replace("\"Today\":2", "\"Today\":0"));
        Checks.That("a change from outside is noticed, and the last good copy is used", new SealedTable<VirusTotalUse>(table, key) is { Data.Today: 1, Problem: not null });
        File.WriteAllText(table, all[..(all.Length / 2)]);
        File.Delete(table + ".bak");
        Checks.That("with no good copy left it starts fresh and says so", new SealedTable<VirusTotalUse>(table, key) is { Data.Today: 0, Problem: not null });

        string sample = Path.Combine(work, "sample.bin"), copied = Path.Combine(work, "sample.copy");
        File.WriteAllBytes(sample, Encoding.ASCII.GetBytes("Theseus and the\r\n\tMinotaur, 12 ships of Athens"));
        var print = Fingerprint.CopyAndTake(sample, copied);
        Checks.That("the fingerprints match ones made by other tools",
            print.Sha256 == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(sample))) && print.CurseForge == ExpectedPrint && print.Size == 46,
            $"{print.CurseForge} {print.Size}");
    }

    /// <summary>
    /// Asks the real websites, without any key. A site that doesn't answer at all is only mentioned, because that says
    /// nothing about Theseus.
    /// </summary>
    public static async Task Live(string work)
    {
        Checks.Section("The real websites");
        using var web = new Web();
        void Expect(string what, Answer got, Answer want, string note = "")
        {
            if (got == Answer.Down)
            {
                Console.WriteLine($"NOTE  {what}: no answer today, so this wasn't tested");
            }
            else
            {
                Checks.That(what, got == want, $"{got} {note}");
            }
        }

        var records = new ModRecords(web, () => null);
        var versions = await web.Ask(new Uri("https://api.modrinth.com/v2/project/fabric-api/version"));
        var known = New();
        known.Modrinth = Answer.Down;
        if (versions.Code == 200)
        {
            using var json = System.Text.Json.JsonDocument.Parse(versions.Body);
            known.Sha512 = json.RootElement[0].GetProperty("files")[0].GetProperty("hashes").GetProperty("sha512").GetString()!;
            await records.Ask(known);
        }

        Expect("Modrinth knows an official file of Fabric API", known.Modrinth, Answer.Known, $"{versions.Code}");
        var stranger = New("fabric-api");
        stranger.Sha512 = Convert.ToHexStringLower(System.Security.Cryptography.SHA512.HashData(Guid.NewGuid().ToByteArray()));
        await records.Ask(stranger);
        Expect("Modrinth has no record of a made-up file, and it's called an imposter", stranger.Modrinth, Answer.NeverSeen);
        Checks.That("the imposter is recognized", stranger.Modrinth == Answer.Down || stranger.Imposter);

        var vt = new VirusTotal(web, new SealedTable<VirusTotalUse>(Path.Combine(work, "live.txt"), new byte[32]), () => "not-a-real-key");
        var one = New();
        await vt.Ask(one);
        Expect("VirusTotal answers, and refuses a made-up key", one.VirusTotal, Answer.BadKey);
        var forge = New();
        await new ModRecords(web, () => "not-a-real-key").Ask(forge);
        Expect("CurseForge answers, and refuses a made-up key", forge.CurseForge == Answer.None ? Answer.Down : forge.CurseForge, Answer.BadKey);
    }

    // Worked out separately, with a plain MurmurHash2 in Python.
    private const uint ExpectedPrint = 3301337913;
}
