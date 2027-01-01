using System.Globalization;
using Theseus.Core.Guarding;
using Theseus.Core.Storage;

namespace Theseus.Core.Backups;

public enum IfSettingsChanged
{
    Off, AskMeFirst, Automatic
}

/// <summary>One saved copy of a game's settings.</summary>
public sealed class SettingsCopy
{
    public string Id { get; set; } = "";

    /// <summary>The game's folder.</summary>
    public string Game { get; set; } = "";
    public DateTime When { get; set; }

    /// <summary>The fingerprint of the saved file.</summary>
    public string Sha256 { get; set; } = "";
    public int Files { get; set; }

    /// <summary>Saved right before another copy was put back.</summary>
    public bool BeforeRestore { get; set; }
}

public sealed class SettingsCopies
{
    /// <summary>The oldest first.</summary>
    public List<SettingsCopy> Copies { get; set; } = [];

    /// <summary>The copy that's being put back right now.</summary>
    public string Restoring { get; set; } = "";

}

/// <summary>One setting that isn't the same in two copies.</summary>
/// <param name="Name">In plain words.</param>
/// <param name="Of">The mod, or Minecraft.</param>
/// <param name="Before">Empty when it wasn't there.</param>
/// <param name="Now">Empty when it isn't there any more.</param>
public sealed record ChangedSetting(string File, string Setting, string Name, string Of, string Before, string Now);

/// <summary>A mod, for showing its settings with its own words.</summary>
public sealed record SettingsOwner(string Id, string Name, Func<IReadOnlyDictionary<string, string>> Language);

/// <summary>Saves the settings of games, compares them, and puts them back.</summary>
public sealed class SettingsKeeper
{
    public const int Keep = 5;

    // Minecraft writes these by itself. They aren't choices of the user.
    private static readonly HashSet<string> NotChoices = new(StringComparer.OrdinalIgnoreCase) { "version", "lastServer", "tutorialStep", "joinedFirstServer", "onboardAccessibility", "skipMultiplayerWarning" };

    private readonly string _folder;
    private readonly SealedTable<SettingsCopies> _table;
    private readonly Func<string, string, SettingsOwner?> _owner;
    private readonly Action<string> _log;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    /// <param name="folder">Where the copies are kept.</param>
    /// <param name="key">Seals the list of them.</param>
    /// <param name="owner">The mod in this game folder that a settings file belongs to, by the name in the file's path.</param>
    public SettingsKeeper(string folder, MasterKey key, Func<string, string, SettingsOwner?> owner, Action<string> log, TimeProvider? clock = null)
    {
        _folder = folder;
        _owner = owner;
        _log = log;
        _clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(folder);
        _table = new SealedTable<SettingsCopies>(Path.Combine(folder, "copies.txt"), key.For("settings copies"));
        if (_table.Problem is { } problem)
        {
            log(problem);
        }

        CleanUp();
    }

    public bool Repair() => _table.Repair();

    /// <summary>The copies of one game, the newest first.</summary>
    public IReadOnlyList<SettingsCopy> Of(string game)
    {
        lock (_gate)
        {
            return [.. _table.Data.Copies.Where(c => HeldMods.Same(c.Game, game)).Reverse()];
        }
    }

    /// <summary>Saves the settings as they are now, and lets the oldest copy go. Null when there are none yet.</summary>
    public SettingsCopy? Save(string game, bool beforeRestore = false)
    {
        lock (_gate)
        {
            var files = SettingsFiles.Of(game);
            if (files.Count == 0)
            {
                return null;
            }

            string id = Guid.NewGuid().ToString("N"), path = PathOf(id);
            SettingsFiles.Save(game, files, path);
            StopPoint.Pass("b-saved");
            string sha256 = Scanning.Fingerprint.Sha256Of(path);
            var copy = new SettingsCopy { Id = id, Game = game, When = _clock.GetUtcNow().UtcDateTime, Sha256 = sha256, Files = files.Count, BeforeRestore = beforeRestore };
            _table.Data.Copies.Add(copy);
            var mine = _table.Data.Copies.Where(c => HeldMods.Same(c.Game, game) && c.Id != _table.Data.Restoring).ToList();
            foreach (var old in mine.Take(mine.Count - Keep))
            {
                _table.Data.Copies.Remove(old);
            }

            _table.Save();
            CleanUp();
            _log($"saved {files.Count} settings files");
            return copy;
        }
    }

    /// <summary>
    /// Puts a copy back. The settings as they are now get saved first, so that can be undone. Minecraft has to be closed, which
    /// is up to the one who calls.
    /// </summary>
    public void Restore(string id)
    {
        lock (_gate)
        {
            var copy = Good(id);
            _table.Data.Restoring = id; // first, so it's never the one that has to go
            _table.Save();
            try
            {
                Save(copy.Game, beforeRestore: true);
            }
            catch
            {
                _table.Data.Restoring = "";
                _table.Save();
                throw;
            }

            StopPoint.Pass("b-ready");
            FinishRestore();
        }
    }

    /// <summary>Goes on with a restore that a power cut stopped. True when there was one.</summary>
    public bool FinishRestore()
    {
        lock (_gate)
        {
            if (_table.Data.Restoring.Length == 0)
            {
                return false;
            }

            if (_table.Data.Copies.Find(c => c.Id == _table.Data.Restoring) is { } copy)
            {
                SettingsFiles.Put(copy.Game, PathOf(copy.Id));
                _log($"put {copy.Files} settings files back");
            }

            _table.Data.Restoring = "";
            _table.Save();
            return true;
        }
    }

    private SettingsCopy Good(string id)
    {
        var copy = _table.Data.Copies.Find(c => c.Id == id) ?? throw new FileNotFoundException("That copy isn't there any more.");
        return File.Exists(PathOf(id)) && Scanning.Fingerprint.Sha256Of(PathOf(id)) == copy.Sha256 ? copy : throw new InvalidDataException("That copy is damaged, so it can't be used.");
    }

    /// <summary>Which settings are different now from how they are in a copy.</summary>
    /// <param name="named">False only counts them, which is faster.</param>
    public IReadOnlyList<ChangedSetting> Changes(string id, bool named = true)
    {
        SettingsCopy copy;
        Dictionary<string, byte[]> before;
        lock (_gate)
        {
            copy = Good(id);
            before = SettingsFiles.Open(PathOf(id));
        }

        var all = new List<ChangedSetting>();
        foreach (string file in before.Keys.Union(SettingsFiles.Of(copy.Game), StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            byte[]? then = before.GetValueOrDefault(file), now = SettingsFiles.Read(copy.Game, file);
            if (then is not null && now is not null && then.AsSpan().SequenceEqual(now))
            {
                continue;
            }

            Compare(copy.Game, file, then, now, named, all);
        }

        return all;
    }

    private void Compare(string game, string file, byte[]? then, byte[]? now, bool named, List<ChangedSetting> all)
    {
        if (file.Equals(SettingsFiles.Servers, StringComparison.OrdinalIgnoreCase))
        {
            all.Add(new ChangedSetting(file, "", "Server list", "Minecraft", "", ""));
            return;
        }

        var (owner, title) = named ? OwnerOf(game, file) : (null, "");
        IReadOnlyDictionary<string, string>? a = then is null ? Nothing : SettingsReader.Read(file, then), b = now is null ? Nothing : SettingsReader.Read(file, now);
        if (then is null || now is null || a is null || b is null)
        {
            // A file that came, went, or that only its mod understands counts as one thing. Settings that were reset because the
            // file got damaged are still shown one by one, as long as the saved ones can be read.
            string name = Path.GetFileName(file);
            all.Add(new ChangedSetting(file, "", named ? $"The file {name}" : "", title, then is null ? "" : "saved", now is null ? "gone" : then is null ? "new" : "different"));
            return;
        }

        bool minecraft = !file.Contains('/');
        IReadOnlyDictionary<string, string>? words = null;
        foreach (string setting in a.Keys.Union(b.Keys))
        {
            string? was = a.GetValueOrDefault(setting), value = b.GetValueOrDefault(setting);
            if (was == value || (minecraft && NotChoices.Contains(setting)))
            {
                continue;
            }

            string shown = "";
            if (named)
            {
                words ??= owner?.Language() ?? Nothing;
                shown = SettingNames.Find(minecraft ? "minecraft" : owner?.Id ?? "", setting, words);
            }

            all.Add(new ChangedSetting(file, setting, shown, title, Short(was), Short(value)));
        }
    }

    private static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();

    private (SettingsOwner? Mod, string Title) OwnerOf(string game, string file)
    {
        if (!file.Contains('/'))
        {
            return (null, "Minecraft");
        }

        if (file.StartsWith("shaderpacks/", StringComparison.OrdinalIgnoreCase))
        {
            return (null, Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file)));
        }

        string word = SettingsFiles.OwnerName(file);
        var owner = word.Length == 0 ? null : _owner(game, word);
        return (owner, owner?.Name ?? SettingNames.Tidy(file.Split('/')[1].Split('.')[0]));
    }

    private static string Short(string? value) => value is null ? "" : value.Length <= 200 ? value : value[..200] + "…";

    /// <summary>How a list of changes is shown in a notification: "Render distance, Minecraft, 24 to 12".</summary>
    public static string InWords(ChangedSetting c) =>
        c.Setting.Length == 0 ? $"{c.Name}, {c.Of}" : string.Create(CultureInfo.InvariantCulture, $"{c.Name}, {c.Of}, {(c.Before.Length == 0 ? "not set" : c.Before)} to {(c.Now.Length == 0 ? "not set" : c.Now)}");

    private string PathOf(string id) => Path.Combine(_folder, id + ".zip");

    private void CleanUp()
    {
        foreach (string file in Directory.GetFiles(_folder).Where(f => !Path.GetFileName(f).StartsWith("copies.txt", StringComparison.Ordinal) && !_table.Data.Copies.Exists(c => c.Id + ".zip" == Path.GetFileName(f))))
        {
            File.Delete(file);
        }
    }
}
