namespace Theseus.Opener;

internal enum PieceKind { Code, Text }

/// <summary>One file from inside a mod. Where shows the way to it, such as "lib.jar > evil/Main.class".</summary>
internal readonly record struct Piece(PieceKind Kind, string Name, string Where, Jar Jar, byte[] Data);

/// <summary>A mod, or a mod or library packed inside another one.</summary>
internal sealed class Jar(string name, string where, Jar? parent)
{
    public string Name { get; } = name;
    public string Where { get; } = where;
    public Jar? Parent { get; } = parent;
    public HashSet<string> Entries { get; } = new(StringComparer.Ordinal);
}

/// <summary>How much a mod may make Theseus read. Real mods stay far below this. Files built to choke a scanner don't.</summary>
internal sealed record Limits
{
    public int Entries { get; init; } = 200_000;
    public int Depth { get; init; } = 8;
    public long OneFile { get; init; } = 256L << 20;
    public long Everything { get; init; } = 1024L << 20;
}

/// <summary>
/// Goes through every file in a mod, and through every mod packed inside it. It trusts what a file starts with more than
/// what it's called, so code hidden under another name is still read.
/// </summary>
internal sealed class JarWalker(Limits limits, Action<Jar> onJar, Action<Piece> onPiece)
{
    private static readonly HashSet<string> TextEndings = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".toml", ".yml", ".yaml", ".properties", ".cfg", ".conf", ".ini", ".txt", ".mf", ".info", ".xml", ".html", ".md",
        ".js", ".py", ".lua", ".sh", ".bat", ".cmd", ".ps1", ".vbs", ".mcfunction"
    };

    private int _entries;
    private long _read, _skimmed;

    /// <summary>Set when part of the mod couldn't be read. Such a mod is never called clean.</summary>
    public string? Problem { get; private set; }

    public void Walk(Stream file, string name) => Walk(file, new Jar(name, "", null), 0);

    private void Walk(Stream file, Jar jar, int depth)
    {
        var zip = JarReader.Open(file, limits.Entries + 1);
        Problem ??= zip.Problem;
        var inside = new List<(string Name, string Where, byte[] Data)>();
        foreach (var entry in zip.Entries)
        {
            jar.Entries.Add(entry.Name);
        }

        onJar(jar);
        foreach (var entry in zip.Entries)
        {
            if (++_entries > limits.Entries)
            {
                Problem ??= "it holds too many files";
                return;
            }

            string where = jar.Where.Length == 0 ? entry.Name : jar.Where + " > " + entry.Name;
            try
            {
                using var stream = zip.Open(entry);
                var start = new byte[4];
                int got = stream.ReadAtLeast(start, 4, throwOnEndOfStream: false);
                _read += got;
                bool code = ClassFile.LooksLikeOne(start.AsSpan(0, got));
                bool packed = got == 4 && start[0] == 'P' && start[1] == 'K' && start[2] == 3 && start[3] == 4;
                bool text = TextEndings.Contains(Path.GetExtension(entry.Name));
                if (got == 0)
                {
                    continue;
                }

                if (entry.Name.EndsWith('/'))
                {
                    Problem ??= "a folder in it has content"; // Java reads that as a file, and other readers skip it
                }

                if (!code && !packed && !text)
                {
                    LookFor(stream, start.AsSpan(0, got)); // pictures, sounds and the like
                    continue;
                }

                byte[]? data = ReadRest(stream, start.AsSpan(0, got));
                if (data is not null && data.Length != entry.Size)
                {
                    Problem ??= "part of it isn't as big as it says"; // another reader could stop too early
                }

                if (data is null)
                {
                    Problem ??= "it unpacks to far more than a real mod";
                    if (_read > limits.Everything)
                    {
                        return;
                    }
                }
                else if (!packed && JarReader.IsHidden(data))
                {
                    Problem ??= Hidden;
                }

                if (data is null)
                {
                    continue;
                }

                if (packed)
                {
                    inside.Add((entry.Name, where, data));
                }
                else
                {
                    onPiece(new Piece(code ? PieceKind.Code : PieceKind.Text, entry.Name, where, jar, data));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
            {
                Problem ??= "part of it is damaged or locked";
            }
        }

        foreach (var (name, where, data) in inside)
        {
            if (depth + 1 >= limits.Depth)
            {
                Problem ??= "it has too many mods packed inside each other";
                return;
            }

            try
            {
                Walk(new MemoryStream(data, writable: false), new Jar(name, where, jar), depth + 1);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
            {
                // It starts like a mod but Java can't open it as one either, so it can't load. Code never runs from it.
                if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                {
                    Problem ??= "a mod packed inside it can't be opened";
                }
            }
        }
    }

    private const string Hidden = "a mod is hidden in one of its files";

    // A picture or a sound can also be a mod, when Java is told to open it as one. Of a very big one, only the end is kept.
    private void LookFor(Stream stream, ReadOnlySpan<byte> start)
    {
        const int most = 32 << 20, end = 1 << 17;
        var kept = new MemoryStream();
        kept.Write(start);
        var part = new byte[81920];
        bool whole = true;
        int n;
        while ((n = stream.Read(part, 0, part.Length)) > 0)
        {
            _skimmed += n;
            if (_skimmed > limits.Everything * 4)
            {
                Problem ??= "it unpacks to far more than a real mod";
                return;
            }

            kept.Write(part, 0, n);
            if (kept.Length > most)
            {
                byte[] last = kept.GetBuffer().AsSpan((int)kept.Length - end, end).ToArray();
                kept.SetLength(0);
                kept.Write(last);
                whole = false;
            }
        }

        var data = kept.GetBuffer().AsSpan(0, (int)kept.Length);
        if (JarReader.IsHidden(data) || (!whole && data.LastIndexOf("PK\u0005\u0006"u8) >= 0))
        {
            Problem ??= Hidden;
        }
    }

    // Counts what really comes out. The size a file claims to have can be a lie.
    private byte[]? ReadRest(Stream stream, ReadOnlySpan<byte> start)
    {
        var all = new MemoryStream();
        all.Write(start);
        var part = new byte[81920];
        int n;
        while ((n = stream.Read(part, 0, part.Length)) > 0)
        {
            _read += n;
            if (all.Length + n > limits.OneFile || _read > limits.Everything)
            {
                return null;
            }

            all.Write(part, 0, n);
        }

        return all.ToArray();
    }
}
