using System.IO.Compression;
using Theseus.Core.Windows;

namespace Theseus.Core.Backups;

/// <summary>
/// The files with the settings of a game: Minecraft's own, every mod's, those of shaders, and the server list. Never worlds.
/// A copy of them is one .zip file in Theseus's own folder.
/// </summary>
public static class SettingsFiles
{
    private const long MostInOne = 8 << 20, MostTogether = 256 << 20;
    private const int MostFiles = 20000, Deepest = 12;

    /// <summary>Minecraft's list of servers. It's never shown, because it has addresses in it.</summary>
    public const string Servers = "servers.dat";

    private const string HalfDone = ".theseus-new";

    // Things some mods keep between their settings that aren't settings.
    private static readonly HashSet<string> NotSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jar", ".zip", ".gz", ".7z", ".rar", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ogg", ".mp3", ".wav", ".log", ".exe", ".dll", ".so", ".dylib", ".class",
        ".tmp", ".lock", ".mca", ".schem", ".schematic", ".litematic", ".db", ".sqlite", ".obj", ".ttf", ".otf", HalfDone
    };

    /// <summary>The settings files that a game has now, as paths inside its folder, with / between the parts.</summary>
    public static List<string> Of(string game) => UserRights.Run(() =>
    {
        var found = new List<string>();
        long together = 0;
        void Add(FileInfo file)
        {
            if (file.LinkTarget is null && file.Length <= MostInOne && found.Count < MostFiles && together + file.Length <= MostTogether)
            {
                together += file.Length;
                found.Add(Path.GetRelativePath(game, file.FullName).Replace('\\', '/'));
            }
        }

        foreach (var file in In(new DirectoryInfo(game)).Where(f => f.Name.Equals(Servers, StringComparison.OrdinalIgnoreCase) || (f.Name.StartsWith("options", StringComparison.OrdinalIgnoreCase) && f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))))
        {
            Add(file);
        }

        foreach (var file in In(new DirectoryInfo(Path.Combine(game, "shaderpacks"))).Where(f => f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            Add(file);
        }

        foreach (var file in Inside(new DirectoryInfo(Path.Combine(game, "config")), 0).Where(f => !NotSettings.Contains(f.Extension)))
        {
            Add(file);
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    });

    private static IEnumerable<FileInfo> In(DirectoryInfo folder) => folder.Exists ? folder.EnumerateFiles() : [];

    private static IEnumerable<FileInfo> Inside(DirectoryInfo folder, int depth) => !folder.Exists || depth > Deepest || folder.LinkTarget is not null ? []
        : folder.EnumerateFiles().Concat(folder.EnumerateDirectories().SelectMany(d => Inside(d, depth + 1)));

    /// <summary>The settings files of one mod, by its name: config/sodium.json, config/sodium-options.json, config/sodium/…</summary>
    public static List<string> Of(string game, IReadOnlyCollection<string> modIds)
    {
        var ids = modIds.Select(Plain).Where(i => i.Length > 2).ToHashSet(StringComparer.Ordinal);
        return [.. Of(game).Where(f => ids.Contains(OwnerName(f)))];
    }

    /// <summary>The word in a settings file's path that should be its mod's ID, without the endings that many mods add.</summary>
    internal static string OwnerName(string file)
    {
        string[] parts = file.Split('/');
        if (parts.Length < 2 || !parts[0].Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        string name = parts.Length > 2 ? parts[1] : Path.GetFileNameWithoutExtension(parts[1]);
        foreach (string ending in new[] { "-options", "_options", "-config", "_config", "-client", "-common", "-server", "-settings", "-mixins" })
        {
            if (name.Length > ending.Length && name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^ending.Length];
                break;
            }
        }

        return Plain(name);
    }

    internal static string Plain(string name) => new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    /// <summary>Saves a copy of these files. The copy is either complete or not there at all.</summary>
    public static void Save(string game, IReadOnlyList<string> files, string to)
    {
        string half = to + ".half";
        using (var file = new FileStream(half, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string name in files)
                {
                    if (Read(game, name) is not { } data)
                    {
                        continue; // it left just now
                    }

                    using var inside = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                    inside.Write(data);
                }
            }

            file.Flush(flushToDisk: true);
        }

        File.Move(half, to, overwrite: true);
    }

    /// <summary>A settings file as it is now, or null when it isn't there.</summary>
    public static byte[]? Read(string game, string name)
    {
        try
        {
            return UserRights.Run(() =>
            {
                using var file = new FileStream(Path.Combine(game, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > MostInOne)
                {
                    return null;
                }

                var data = new byte[file.Length];
                return file.ReadAtLeast(data, data.Length, false) == data.Length ? data : throw new IOException(name + " is being written right now");
            });
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Every file in a copy.</summary>
    public static Dictionary<string, byte[]> Open(string copy)
    {
        var all = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(copy);
        foreach (var entry in zip.Entries)
        {
            using var inside = entry.Open();
            var data = new MemoryStream();
            inside.CopyTo(data);
            all[entry.FullName] = data.ToArray();
        }

        return all;
    }

    /// <summary>
    /// Puts every file of a copy back exactly as it was. Settings files that came later stay. Doing it twice is the same as
    /// once, so after a power cut it's simply done again.
    /// </summary>
    public static void Put(string game, string copy)
    {
        foreach (var (name, data) in Open(copy))
        {
            string to = Path.GetFullPath(Path.Combine(game, name));
            if (!to.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("a settings file with a strange name");
            }

            if (Read(game, name) is { } now && now.AsSpan().SequenceEqual(data))
            {
                continue;
            }

            UserRights.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                string half = to + HalfDone;
                try
                {
                    using (var file = new FileStream(half, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        file.Write(data);
                        file.Flush(flushToDisk: true);
                    }

                    if (new FileInfo(to) is { Exists: true, IsReadOnly: true } locked)
                    {
                        locked.IsReadOnly = false;
                    }

                    File.Move(half, to, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    File.Delete(half); // no mod should ever find it
                    throw;
                }
            });
            Storage.StopPoint.Pass("b-put-one");
        }
    }
}
