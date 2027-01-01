using System.Text.Json;

namespace Theseus.Core.Guarding;

/// <param name="App">The launcher's name.</param>
/// <param name="Name">The modpack's name.</param>
/// <param name="Mods">Its mods folder.</param>
public sealed record FoundPack(string App, string Name, string Mods);

/// <summary>Finds the mods folders of modpacks that Minecraft launchers keep in places of their own.</summary>
public static class OtherApps
{
    private const int Most = 200, LongestName = 100;

    /// <param name="user">The user's own folder.</param>
    /// <param name="appData">Their AppData\Roaming.</param>
    /// <param name="local">Their AppData\Local.</param>
    public static IReadOnlyList<FoundPack> Find(string user, string appData, string local)
    {
        var found = new List<FoundPack>();

        // Each modpack is a folder in "packs", and its mods folder is somewhere below that.
        void Look(string app, string packs, string[] inside, Func<DirectoryInfo, string?>? name = null)
        {
            foreach (var pack in Folders(packs))
            {
                foreach (string below in inside)
                {
                    string mods = Path.Combine([pack.FullName, .. below.Split('/')]);
                    if (found.Count < Most && HasMods(mods) && !found.Exists(f => HeldMods.Same(f.Mods, mods)))
                    {
                        found.Add(new FoundPack(app, Plain(name?.Invoke(pack)) ?? Plain(pack.Name) ?? "Modpack", mods));
                        break;
                    }
                }
            }
        }

        Look("CurseForge", Path.Combine(user, "curseforge", "minecraft", "Instances"), ["mods"]);
        Look("CurseForge", Path.Combine(user, "Documents", "Curse", "Minecraft", "Instances"), ["mods"]);
        Look("Modrinth App", Path.Combine(appData, "ModrinthApp", "profiles"), ["mods"]);
        Look("Modrinth App", Path.Combine(appData, "com.modrinth.theseus", "profiles"), ["mods"]);
        string prism = Path.Combine(appData, "PrismLauncher"), instances = Setting(Path.Combine(prism, "prismlauncher.cfg"), "InstanceDir") ?? "instances";
        Look("Prism Launcher", Path.Combine(prism, instances.Trim('"')), [".minecraft/mods", "minecraft/mods"], pack => Setting(Path.Combine(pack.FullName, "instance.cfg"), "name"));
        Look("ATLauncher", Path.Combine(appData, "ATLauncher", "instances"), ["mods"]);
        Look("GDLauncher", Path.Combine(appData, "gdlauncher_carbon", "data", "instances"), ["instance/mods"]);
        Look("GDLauncher", Path.Combine(appData, "gdlauncher_next", "instances"), ["mods"]);
        Look("FTB App", Path.Combine(local, ".ftba", "instances"), ["mods"], pack => NameIn(Path.Combine(pack.FullName, "instance.json")));
        Look("FTB App", Path.Combine(user, ".ftba", "instances"), ["mods"], pack => NameIn(Path.Combine(pack.FullName, "instance.json")));
        Look("Technic", Path.Combine(appData, ".technic", "modpacks"), ["mods"]);
        return [.. found.OrderBy(f => f.App, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
    }

    // Links are never followed, because they can lead anywhere.
    private static List<DirectoryInfo> Folders(string path)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            return folder.Exists ? [.. folder.EnumerateDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).Take(Most)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private static bool HasMods(string path)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            return folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint) && folder.EnumerateFiles("*.jar").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? Read(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true, Length: < 1 << 20 } file ? File.ReadAllText(file.FullName) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Setting(string file, string name) =>
        Read(file)?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.Ordinal)) is { } line && line[(name.Length + 1)..].Trim() is { Length: > 0 } value ? value : null;

    private static string? NameIn(string file)
    {
        try
        {
            using var json = JsonDocument.Parse(Read(file) ?? "{}");
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Plain(string? name)
    {
        name = name is null ? "" : new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return name.Length == 0 ? null : name.Length <= LongestName ? name : name[..LongestName];
    }
}
