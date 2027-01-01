using System.Diagnostics;
using System.Text;
using Theseus.Core.Backups;

namespace Theseus.Tests;

/// <summary>Checks that settings files of every supported kind are read safely.</summary>
internal static class SettingsReaderTests
{
    /// <summary>Runs the settings reader checks.</summary>
    public static void Run()
    {
        Checks.Section("Json");
        string minecraft = """
            {
              "weather": { "rainVolume": 0.8, "thunderVolume": 0 },
              "difficulty": "normal",
              "rules": [
                { "name": "keepInventory", "value": true },
                { "name": "doDaylightCycle", "value": false }
              ]
            }
            """;
        var game = SettingsReader.Read("options.JSON", Bytes(minecraft));
        Checks.That(
            "a Minecraft json file keeps nested settings",
            Has(game, "weather.rainVolume", "0.8")
                && Has(game, "weather.thunderVolume", "0")
                && Has(game, "difficulty", "normal")
                && Has(game, "rules.0.name", "keepInventory")
                && Has(game, "rules.1.value", "false")
                && game is not null
                && game.Count == 7);

        string json5 = """
            {
              // rain
              weather: {
                rainVolume: .8,
                note: 'hello',
              },
              hex: 0x10,
              # end
            }
            """;
        var loose = SettingsReader.Read("client.json5", Bytes(json5));
        Checks.That(
            "json5 comments, single quotes, and missing key quotes",
            Has(loose, "weather.rainVolume", "0.8")
                && Has(loose, "weather.note", "hello")
                && Has(loose, "hex", "16")
                && loose is not null
                && loose.Count == 3);

        string neat = """
            {
              "b": 1,
              "a": "hello",
              "weather": { "rainVolume": 0.8 }
            }
            """;
        string messy = """
            /* head */
            {
              weather: { rainVolume: 0.80 }, // side
              a: 'hello',
              b: 1.00,
              # tail
            }
            """;
        Checks.That(
            "order, spaces, and comments do not matter",
            Same(SettingsReader.Read("a.json", Bytes(neat)), SettingsReader.Read("b.jsonc", Bytes(messy))));

        string forms = """
            { "a": 1, "b": 1.0, "c": 1.00, "d": +1, "e": .5, "f": 0x10, "g": 1.50, "h": 1e2, "i": Infinity }
            """;
        var numbers = SettingsReader.Read("nums.json", Bytes(forms));
        Checks.That(
            "number forms that mean the same thing",
            Has(numbers, "a", "1")
                && Has(numbers, "b", "1")
                && Has(numbers, "c", "1")
                && Has(numbers, "d", "1")
                && Has(numbers, "e", "0.5")
                && Has(numbers, "f", "16")
                && Has(numbers, "g", "1.5")
                && Has(numbers, "h", "1e2")
                && Has(numbers, "i", "Infinity"));

        string digits = new string('9', 41);
        var longNumber = SettingsReader.Read("long.json", Bytes("{\"n\":" + digits + ",\"z\":1.00}"));
        Checks.That(
            "a very long number stays as written",
            Has(longNumber, "n", digits) && Has(longNumber, "z", "1"));

        var listed = SettingsReader.Read("mods.json", Bytes("{\"mods\":[\"sodium\",\"lithium\"]}"));
        Checks.That("a list of text becomes one value", Has(listed, "mods", "[sodium, lithium]"));

        var rules = SettingsReader.Read("rules.json", Bytes("{\"rules\":[{\"name\":\"keep\"},{\"name\":\"drop\"}]}"));
        Checks.That(
            "a list of objects uses numbered keys",
            Has(rules, "rules.0.name", "keep") && Has(rules, "rules.1.name", "drop") && rules is not null && rules.Count == 2);

        var empty = SettingsReader.Read("empty.json", Bytes("{\"bag\":{},\"items\":[]}"));
        Checks.That("empty objects and lists", Has(empty, "bag", "{}") && Has(empty, "items", "[]"));

        Checks.That("sixty nested objects", Deep(60, true));
        Checks.That("seventy nested objects are not understood", Deep(70, false));

        string escaped = "{\"say\":\"A\\u0041\",\"nl\":\"a\\nb\"}";
        string continued = "{\"join\":\"foo\\\nbar\"}";
        byte[] bom = Bytes("{\"ok\":true}");
        var withBom = new byte[bom.Length + 3];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        bom.CopyTo(withBom, 3);
        Checks.That(
            "escapes and a byte order mark",
            Has(SettingsReader.Read("e.json", Bytes(escaped)), "say", "AA")
                && Has(SettingsReader.Read("e.json", Bytes(escaped)), "nl", "a\nb")
                && Has(SettingsReader.Read("e.json", Bytes(continued)), "join", "foobar")
                && Has(SettingsReader.Read("e.json", withBom), "ok", "true"));

        Checks.Section("Toml");
        string toml = """"
            # server
            title = "Server"
            port = 25565
            online = true
            motd = """hello"""
            label = 'plain'
            opened = 2020-01-02
            point = { x = 1, y = 2.0 }
            colors = [
              "red",
              "blue",
            ]

            [world]
            name = "earth"
            seed = 1.0

            [[mods]]
            id = "sodium"

            [[mods]]
            id = "lithium"
            """";
        var server = SettingsReader.Read("server.toml", Bytes(toml));
        Checks.That(
            "toml sections, inline tables, and dates",
            Has(server, "title", "Server")
                && Has(server, "port", "25565")
                && Has(server, "online", "true")
                && Has(server, "motd", "hello")
                && Has(server, "label", "plain")
                && Has(server, "opened", "2020-01-02")
                && Has(server, "point.x", "1")
                && Has(server, "point.y", "2")
                && Has(server, "colors", "[red, blue]")
                && Has(server, "world.name", "earth")
                && Has(server, "world.seed", "1")
                && Has(server, "mods.0.id", "sodium")
                && Has(server, "mods.1.id", "lithium"));

        Checks.Section("Properties");
        string options = """
            # Minecraft options
            renderDistance:12
            autoJump:false
            gamma:1.0
            lang:en_us
            """;
        var opts = SettingsReader.Read("options.txt", Bytes(options));
        Checks.That(
            "options.txt colon pairs",
            Has(opts, "renderDistance", "12")
                && Has(opts, "autoJump", "false")
                && Has(opts, "gamma", "1")
                && Has(opts, "lang", "en_us"));

        string ini = """
            ! note
            [video]
            width = 1920
            height = 1080

            ; sound
            [sound]
            rain = 0.80
            """;
        var iniMap = SettingsReader.Read("game.ini", Bytes(ini));
        Checks.That(
            "ini sections",
            Has(iniMap, "video.width", "1920")
                && Has(iniMap, "video.height", "1080")
                && Has(iniMap, "sound.rain", "0.8"));

        string note = """
            This is a note
            about the world
            seed is secret
            only one:pair
            and more words
            """;
        Checks.That(
            "a text file with too few separators is not understood",
            SettingsReader.Read("readme.txt", Bytes(note)) is null);

        string left = """
            # c
            b = 1
            a = 2.00
            """;
        string right = """
            a=2
            b=1.0
            """;
        Checks.That(
            "property order and spacing do not matter",
            Same(SettingsReader.Read("a.properties", Bytes(left)), SettingsReader.Read("b.properties", Bytes(right))));

        Checks.Section("Yaml");
        string yaml = """
            # client
            video:
              width: 1920
              fullscreen: true
            volume:
              rain: 0.8
            mods:
              - sodium
              - lithium
            rules:
              - name: keep
                value: 1
              - name: drop
                value: 0
            """;
        var yml = SettingsReader.Read("client.yml", Bytes(yaml));
        Checks.That(
            "yaml block settings and lists",
            Has(yml, "video.width", "1920")
                && Has(yml, "video.fullscreen", "true")
                && Has(yml, "volume.rain", "0.8")
                && Has(yml, "mods", "[sodium, lithium]")
                && Has(yml, "rules.0.name", "keep")
                && Has(yml, "rules.0.value", "1")
                && Has(yml, "rules.1.name", "drop")
                && Has(yml, "rules.1.value", "0"));

        Checks.That(
            "yaml anchors are not understood",
            SettingsReader.Read("bad.yaml", Bytes("item: &a sodium\nother: *a\n")) is null);

        Checks.Section("Cfg");
        string cfg = """
            # forge
            video {
                S:"Some name"=fast
                B:flag=true
                I:distance=12
                S:list <
                    a
                    b
                >
            }
            """;
        var forge = SettingsReader.Read("forge.cfg", Bytes(cfg));
        Checks.That(
            "forge cfg blocks",
            Has(forge, "video.Some name", "fast")
                && Has(forge, "video.flag", "true")
                && Has(forge, "video.distance", "12")
                && Has(forge, "video.list", "[a, b]"));

        var plainCfg = SettingsReader.Read("simple.cfg", Bytes("# plain\nwidth=1920\nheight=1.0\n"));
        Checks.That(
            "a cfg file without blocks is read like properties",
            Has(plainCfg, "width", "1920") && Has(plainCfg, "height", "1"));

        Checks.Section("Rejected files");
        Checks.That("an unclosed brace is not understood", SettingsReader.Read("bad.json", Bytes("{\"a\":1")) is null);
        Checks.That("garbage after the end is not understood", SettingsReader.Read("bad.json", Bytes("{\"a\":1} junk")) is null);
        Checks.That("an unknown ending is not understood", SettingsReader.Read("world.dat", Bytes("{\"a\":1}")) is null);
        Checks.That("a zero byte is not understood", SettingsReader.Read("a.json", new byte[] { 0x7B, 0x00, 0x7D }) is null);

        Checks.Section("Safety");
        bool prefixes = Prefixes("nest.json", minecraft)
            && Prefixes("server.toml", toml)
            && Prefixes("options.txt", options)
            && Prefixes("game.ini", ini)
            && Prefixes("client.yaml", yaml)
            && Prefixes("forge.cfg", cfg);
        Checks.That("every prefix of each format does not throw", prefixes);
        Checks.That("five thousand random byte changes do not throw", RandomChanges("opts.json", neat) && RandomChanges("s.toml", toml) && RandomChanges("c.yml", yaml) && RandomChanges("f.cfg", cfg) && RandomChanges("g.ini", ini));
        Checks.That("a five megabyte file of brackets finishes quickly", BracketsFinish());
    }

    static bool Deep(int depth, bool expectValue)
    {
        var sb = new StringBuilder();
        var key = new StringBuilder();
        for (int n = 0; n < depth; n++)
        {
            sb.Append("{\"a\":");
            if (n > 0)
            {
                key.Append('.');
            }
            key.Append('a');
        }
        sb.Append('1');
        for (int n = 0; n < depth; n++)
        {
            sb.Append('}');
        }
        var map = SettingsReader.Read("deep.json", Bytes(sb.ToString()));
        if (!expectValue)
        {
            return map is null;
        }
        return Has(map, key.ToString(), "1");
    }

    static bool Prefixes(string name, string text)
    {
        byte[] data = Bytes(text);
        for (int n = 0; n <= data.Length; n++)
        {
            var slice = new byte[n];
            if (n > 0)
            {
                Array.Copy(data, slice, n);
            }
            try
            {
                SettingsReader.Read(name, slice);
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    static bool RandomChanges(string name, string text)
    {
        byte[] data = Bytes(text);
        var rng = new Random(7);
        for (int n = 0; n < 5000; n++)
        {
            byte[] copy = (byte[])data.Clone();
            copy[rng.Next(copy.Length)] = (byte)rng.Next(256);
            try
            {
                SettingsReader.Read(name, copy);
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    static bool BracketsFinish()
    {
        var big = new byte[5 * 1024 * 1024];
        Array.Fill(big, (byte)'[');
        var watch = Stopwatch.StartNew();
        IReadOnlyDictionary<string, string>? timed;
        try
        {
            timed = SettingsReader.Read("huge.json", big);
        }
        catch
        {
            return false;
        }
        watch.Stop();
        return timed is null && watch.Elapsed.TotalSeconds < 2;
    }

    static bool Has(IReadOnlyDictionary<string, string>? map, string key, string value)
    {
        return map is not null && map.TryGetValue(key, out string? got) && got == value;
    }

    static bool Same(IReadOnlyDictionary<string, string>? left, IReadOnlyDictionary<string, string>? right)
    {
        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }
        foreach (KeyValuePair<string, string> pair in left)
        {
            if (!right.TryGetValue(pair.Key, out string? value) || value != pair.Value)
            {
                return false;
            }
        }
        return true;
    }

    static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
