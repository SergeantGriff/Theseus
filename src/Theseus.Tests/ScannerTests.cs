using System.Text;
using System.Text.Json;
using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Opener;
using Theseus.Opener.Rules;

namespace Theseus.Tests;

/// <summary>Stage 2: the rules themselves, the fake bad mods, and the same results as the tested version.</summary>
internal static class ScannerTests
{
    public static void Rules()
    {
        Checks.Section("The extra patterns");
        Checks.That("there are 296 markers, all different", Markers.All.Count == 296 && Markers.All.Select(m => m.Text).Distinct().Count() == 296, Markers.All.Count.ToString());
        Weight? Marker(string text)
        {
            var findings = new Findings();
            Markers.Check(new ClassFile { Name = "x/Y", Texts = [text], UsedClasses = [], Calls = [], Uses = [] }, "x", findings);
            return findings.All.Count == 0 ? null : findings.All[0].Weight;
        }

        int missed = Markers.All.Count(m => Marker(m.Text) != (m.Level switch { "known" => Weight.Serious, "target" => Weight.Review, _ => Weight.Mild }));
        Checks.That("every one of them is found, at its own weight", missed == 0, missed + " missed");
        Checks.That("a known server is found inside a longer text", Marker("https://connect.skyrage.de:8080/x") == Weight.Serious);
        Checks.That("a vague marker only counts when it's the whole text", Marker("C:\\Users\\") == Weight.Mild && Marker("C:\\Users\\You\\Desktop") is null && Marker("wireshark is a program") is null);

        Weight? Theft(string text)
        {
            var findings = new Findings();
            TheftRules.Check(text, "x", findings);
            return findings.All.Count == 0 ? null : findings.All[0].Weight;
        }

        foreach (var (text, weight) in new (string, Weight?)[]
        {
            ("/.config/google-chrome/Default/Login Data", Weight.Serious), ("/Library/Application Support/Google/Chrome/Default/Network/Cookies", Weight.Serious),
            ("\\Microsoft\\Edge\\User Data\\Default\\Login Data", Weight.Serious), (".mozilla/firefox/x/logins.json", Weight.Serious), ("/.config/opera/Default/Web Data", Weight.Review),
            ("/Library/Application Support/Firefox/Profiles/", Weight.Review), ("select password_value from logins", Weight.Serious), ("SELECT origin_url FROM logins", Weight.Review),
            ("SELECT host_key, encrypted_value FROM cookies", Weight.Serious), ("AppData/Roaming/FileZilla/sitemanager.xml", Weight.Serious),
            ("Select a block to continue", null), ("/Library/Application Support/minecraft", null), ("SELECT * FROM blocks WHERE x = ?", null), (".config/mymod/settings.json", null), ("Login Data", null)
        })
        {
            Checks.That($"\"{text}\": {weight?.ToString() ?? "nothing"}", Theft(text) == weight, Theft(text)?.ToString() ?? "nothing");
        }

        Checks.Section("What a mod says about itself");
        string? Id(string file, string text) => ModIds.Read(file, Encoding.UTF8.GetBytes(text)) is { } id ? $"{id.Loader} {id.Id} {id.Version}" : null;
        Checks.That("Fabric", Id("fabric.mod.json", "{\"id\":\"a\",\"version\":\"1.0\"}") == "Fabric a 1.0");
        Checks.That("Fabric, with a line break in a text", Id("fabric.mod.json", "{\"id\":\"a\",\"description\":\"one\ntwo\",\"version\":\"1.0\"}") == "Fabric a 1.0");
        Checks.That("Quilt", Id("quilt.mod.json", "{\"quilt_loader\":{\"id\":\"b\",\"version\":\"2\"}}") == "Quilt b 2");
        Checks.That("NeoForge", Id("META-INF/neoforge.mods.toml", "modLoader=\"javafml\"\n[[mods]]\nmodId=\"c\"\nversion='3'\n[[dependencies.c]]\nmodId=\"minecraft\"") == "NeoForge c 3");
        Checks.That("old Forge, both ways", Id("mcmod.info", "[{\"modid\":\"d\",\"version\":\"4\"}]") == "Forge d 4" && Id("mcmod.info", "{\"modList\":[{\"modid\":\"d\",\"version\":\"4\"}]}") == "Forge d 4");
        Checks.That("nonsense gives nothing", Id("fabric.mod.json", "[1,2") is null && Id("mcmod.info", "[]") is null && Id("META-INF/mods.toml", "") is null);

        Checks.Section("Files made to choke a scanner");
        string Problem(Limits limits, params (string Name, byte[] Data)[] content)
        {
            var file = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                foreach (var (name, data) in content)
                {
                    using var to = zip.CreateEntry(name).Open();
                    to.Write(data);
                }
            }

            file.Position = 0;
            return Look.At(file, "x.jar", limits).Problem ?? "";
        }

        byte[] zeros = new byte[2 << 20];
        Checks.That("one huge file", Problem(new Limits { OneFile = 1 << 20 }, ("a.json", zeros)).Contains("far more"));
        Checks.That("many large files together", Problem(new Limits { Everything = 5 << 20 }, ("a.json", zeros), ("b.json", zeros), ("c.json", zeros)).Contains("far more"));
        Checks.That("too many files", Problem(new Limits { Entries = 3 }, ("a", []), ("b", []), ("c", []), ("d", [])).Contains("too many files"));
        byte[] deep = [];
        for (int i = 0; i < 12; i++)
        {
            var file = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using var to = zip.CreateEntry("x.jar").Open();
                to.Write(deep);
            }

            deep = file.ToArray();
        }

        Checks.That("mods packed inside each other too many times", Problem(new Limits(), ("x.jar", deep)).Contains("inside each other"));
        Checks.That("a picture is never opened, however big it is", Problem(new Limits { OneFile = 1 << 20 }, ("a.png", zeros)) == "");
    }

    /// <summary>Scans every fake with everything switched on, and a pretend internet where every file is known and clean.</summary>
    public static async Task Fakes(string folder, IBox box, OpenerFiles files, string oldHost, string work)
    {
        var scanner = Scanner(box, files, work, 200, out _);
        Checks.Section("The fake bad mods");
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(folder, "expected.json")))!;
        foreach (var (name, outcome) in expected)
        {
            var record = await scanner.Scan(Path.Combine(folder, name), new ScanSettings());
            var got = Judge.Decide(record, new ScanSettings());
            Checks.That($"{name}: {outcome}{(got.Flags.Count > 0 ? " (" + got.Flags[0].Text + ")" : record.ReadProblem.Length > 0 ? " (" + record.ReadProblem + ")" : "")}",
                got.Outcome.ToString() == outcome, $"{got.Outcome}; checker said {record.CheckerLevel} {record.CheckerLabel}; {record.ReadProblem}");
        }

        var unseen = Scanner(box, files, work, 404, out _);
        var library = await unseen.Scan(Path.Combine(folder, "fake-library.jar"), new ScanSettings());
        Checks.That("the fake library is held when VirusTotal has never seen the mod", Judge.Decide(library, new ScanSettings()) is { Outcome: Outcome.Hold, Why: HoldReason.NeedsReview });
        Checks.That("nothing is left in the work folder", Directory.GetFileSystemEntries(work).Length == 0, string.Join(", ", Directory.GetFileSystemEntries(work).Select(Path.GetFileName)));

        Checks.Section("The mod checker author's own test mods, next to the tested version");
        await Compare([.. Directory.GetFiles(Path.Combine(folder, "from-the-checker"), "*.jar").Order(StringComparer.Ordinal)], scanner, box, files, oldHost, showNames: true);
    }

    /// <summary>
    /// Scans the same mods with the tested version and the new one. The mod checker's rating has to be the same for each, and
    /// nothing the tested version called dangerous may get through, except "Needs review", which was a known mistake in it.
    /// </summary>
    public static async Task Compare(string[] mods, ModScanner scanner, IBox box, OpenerFiles files, string oldHost, bool showNames)
    {
        int same = 0, dangerous = 0, caught = 0, n = 0;
        var outcomes = new SortedDictionary<string, int>();
        foreach (string mod in mods)
        {
            string name = showNames ? Path.GetFileName(mod) : $"mod {++n}"; // the names of somebody's own mods never get printed
            var record = await scanner.Scan(mod, new ScanSettings());
            var got = Judge.Decide(record, new ScanSettings());
            outcomes[got.Outcome.ToString()] = outcomes.GetValueOrDefault(got.Outcome.ToString()) + 1;

            var answer = box.Run(new BoxJob(files.Node,
                ["--permission", "--max-old-space-size=2048", "--allow-fs-read=" + oldHost, "--allow-fs-read=" + files.Checker, "--allow-fs-read=" + mod, oldHost, files.Checker, mod], Path.GetDirectoryName(mod)!)
            { Environment = Environment.GetEnvironmentVariable("SystemRoot") is { } w ? new Dictionary<string, string> { ["SystemRoot"] = w } : [] }, default);
            using var old = JsonDocument.Parse(answer.Output.Split('\n').Last(l => l.StartsWith('{')));
            var o = old.RootElement;
            if (!o.GetProperty("ok").GetBoolean())
            {
                Checks.That($"{name}: neither version can read it", record.Read == ReadState.CannotRead);
                continue;
            }

            string level = o.GetProperty("level").GetString()!, label = o.GetProperty("label").GetString()!;
            if (level == record.CheckerLevel && label == record.CheckerLabel && o.GetProperty("score").GetInt32() == record.CheckerScore)
            {
                same++;
            }
            else
            {
                Checks.That($"{name}: the same rating as the tested version", false, $"{level} {label} before, {record.CheckerLevel} {record.CheckerLabel} now, {record.ReadProblem}");
            }

            if (CheckerRating.Read(level, label, false, out _) == Rating.Serious)
            {
                dangerous++;
                if (got.Outcome == Outcome.Quarantine)
                {
                    caught++;
                }
                else
                {
                    Checks.That($"{name}: still quarantined", false, got.Outcome.ToString());
                }
            }
        }

        Checks.That($"{same} of {mods.Length} got exactly the same rating as in the tested version", same == mods.Length);
        Checks.That($"all {dangerous} that the tested version called dangerous are quarantined", caught == dangerous);
        Console.WriteLine("      " + string.Join(", ", outcomes.Select(o => $"{o.Value} {o.Key}")));
    }

    public static ModScanner Scanner(IBox box, OpenerFiles files, string work, int virusTotalSays, out List<string> log)
    {
        var lines = log = [];
        var clock = new PretendClock(new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero));
        var web = new Web(new PretendInternet(r => r.RequestUri!.Host switch
        {
            "www.virustotal.com" => (virusTotalSays, "{\"data\":{\"attributes\":{\"last_analysis_stats\":{\"malicious\":0,\"suspicious\":0,\"undetected\":70,\"harmless\":0}}}}"),
            _ => (200, "{\"project_id\":\"Known1\",\"published\":\"2020-01-01T00:00:00Z\",\"downloads\":100000}")
        }));
        string saved = Path.Combine(Path.GetTempPath(), "theseus-vt-" + Guid.NewGuid().ToString("N"));
        return new ModScanner(new ModOpener(box, files, lines.Add), new VirusTotal(web, new SealedTable<VirusTotalUse>(saved, new byte[32]), () => "k", clock), new ModRecords(web, () => null, clock), work, clock);
    }
}
