using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

public enum QuarantineStage
{
    /// <summary>Written down. The locked copy may not be finished, and the mod is still where it was.</summary>
    Noted,

    /// <summary>The locked copy was opened again and matches. Now the original may go.</summary>
    Proved,

    /// <summary>Done. Only the locked copy is left.</summary>
    Kept,

    /// <summary>The user is getting it back. If the power fails now, it's finished later.</summary>
    Restoring
}

/// <summary>One mod in Quarantine.</summary>
public sealed class QuarantinedMod
{
    public string Id { get; set; } = "";
    public string Sha256 { get; set; } = "";

    /// <summary>Its own name and place, where Restore puts it back.</summary>
    public string Original { get; set; } = "";

    /// <summary>Where the file really was. Different when it was held.</summary>
    public string From { get; set; } = "";

    public string Reason { get; set; } = "";
    public DateTime When { get; set; }
    public DateTime Changed { get; set; }
    public long Size { get; set; }
    public QuarantineStage Stage { get; set; }

    /// <summary>What was known about it that day.</summary>
    public ScanRecord? Record { get; set; }

    /// <summary>Minecraft had it open, so it may have done something.</summary>
    public bool Ran { get; set; }

    /// <summary>The user was told that it's here.</summary>
    public bool Told { get; set; }

    /// <summary>What it was, in a few words: "Password stealer".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Threat => Record is null ? Threats.Other.Name : Threats.Of(Record, Reason).Name;

    /// <summary>Nothing flags it any more. It stays here until the user decides.</summary>
    public bool NoLongerFlagged { get; set; }

    public string Name => Path.GetFileName(Original);
}

public sealed class QuarantineList
{
    public List<QuarantinedMod> Mods { get; set; } = [];
}

/// <summary>
/// Locks dangerous mods away. It writes down what's about to happen, makes the locked copy, opens it again and compares, and
/// only then removes the original. A power cut at any point leaves the mod either fully in Quarantine or still in place.
/// Based on the tested prototype and on Rempart's QuarantineManager.
/// </summary>
public sealed class Quarantine
{
    private readonly string _folder;
    private readonly SealedTable<QuarantineList> _table;
    private readonly LockedBox _box;
    private readonly Action<string> _log;

    public Quarantine(string folder, MasterKey key, Action<string> log)
    {
        _folder = folder;
        _log = log;
        _box = new LockedBox(key);
        Directory.CreateDirectory(folder);
        _table = new SealedTable<QuarantineList>(Path.Combine(folder, "list.txt"), key.For("quarantine list"));
        if (_table.Problem is { } problem)
        {
            log("Quarantine: " + problem);
        }
    }

    /// <summary>Every mod that's secured, or that will be when Minecraft closes.</summary>
    public IReadOnlyList<QuarantinedMod> All => _table.Data.Mods;

    public QuarantinedMod? Find(string id) => _table.Data.Mods.Find(m => m.Id == id);

    public bool Has(string sha256) => _table.Data.Mods.Exists(m => m.Sha256 == sha256 && m.Stage is QuarantineStage.Kept or QuarantineStage.Proved);

    /// <summary>
    /// Takes one file in. Returns null, and changes nothing, when it isn't the same file that was scanned. While Minecraft is
    /// using it, only the locked copy gets made: the mod stays at <see cref="QuarantineStage.Proved"/> until
    /// <see cref="RemoveOriginal"/> can finish.
    /// </summary>
    public QuarantinedMod? Take(string path, string original, ScanRecord record, string reason, bool ran, DateTime now)
    {
        string sha256 = record.Sha256;
        if (_table.Data.Mods.Find(m => m.Stage == QuarantineStage.Proved && m.Sha256 == sha256 && HeldMods.Same(m.From, path)) is { } waiting)
        {
            RemoveOriginal(waiting);
            return waiting;
        }

        using var file = ModFile.Open(path, toMove: false);
        if (file.Sha256() != sha256)
        {
            return null;
        }

        var (changed, size) = UserRights.Run(() => new FileInfo(path) is var about ? (about.LastWriteTimeUtc, about.Length) : default);
        var mod = new QuarantinedMod
        {
            Id = Guid.NewGuid().ToString("N"), Sha256 = sha256, Original = original, From = path, Reason = reason, When = now,
            Changed = changed, Size = size, Ran = ran, Record = record.Copy()
        };
        try
        {
            _table.Data.Mods.Add(mod);
            _table.Save();
            StopPoint.Pass("q-noted");
            string copied = _box.Lock(file, mod, Locked(mod));
            StopPoint.Pass("q-copied");
            if (copied != sha256 || _box.Open<QuarantinedMod>(Locked(mod), null, out _) != sha256)
            {
                throw new IOException("the locked copy didn't match the original");
            }
        }
        catch
        {
            Drop(mod);
            throw;
        }

        mod.Stage = QuarantineStage.Proved;
        _table.Save();
        file.Dispose();
        StopPoint.Pass("q-proved");
        RemoveOriginal(mod);
        return mod;
    }

    /// <summary>
    /// The last step. False while something is still using the file. It reads the file's fingerprint again right before it's
    /// deleted, so another file that took its name stays.
    /// </summary>
    public bool RemoveOriginal(QuarantinedMod mod)
    {
        if (mod.Stage != QuarantineStage.Proved)
        {
            return mod.Stage == QuarantineStage.Kept;
        }

        try
        {
            using var file = ModFile.Open(mod.From, toMove: true);
            if (file.Sha256() == mod.Sha256)
            {
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Something else already took it away. The locked copy is all that's left of it.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"{mod.Name} is locked up, but the original can't be removed yet: {ex.Message}");
            return false;
        }

        StopPoint.Pass("q-removed");
        mod.Stage = QuarantineStage.Kept;
        _table.Save();
        _log($"{mod.Name} is in Quarantine");
        return true;
    }

    /// <summary>
    /// Puts a mod back and returns where. The caller has the user's approval, and trusts the file before calling this: a mod
    /// that isn't trusted would be caught again. If the name is taken it gets another one, and nothing is ever replaced.
    /// </summary>
    public string Restore(QuarantinedMod mod)
    {
        if (mod.Stage is not (QuarantineStage.Kept or QuarantineStage.Restoring))
        {
            throw new InvalidOperationException(mod.Name + " isn't fully in Quarantine yet");
        }

        string folder = Path.GetDirectoryName(mod.Original)!;
        UserRights.Run(() => Directory.CreateDirectory(folder));
        mod.Stage = QuarantineStage.Restoring;
        _table.Save();
        string half = Path.Combine(folder, mod.Id + ".restoring");
        try
        {
            using (var file = UserRights.Run(() =>
            {
                File.Delete(half); // from a restore that the power cut off
                return new FileStream(half, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }))
            {
                if (_box.Open<QuarantinedMod>(Locked(mod), part => file.Write(part), out _) != mod.Sha256)
                {
                    throw new InvalidDataException("the locked copy doesn't match");
                }

                file.Flush(flushToDisk: true);
            }

            UserRights.Run(() => File.SetLastWriteTimeUtc(half, mod.Changed));
            StopPoint.Pass("r-written");
            string to = UserRights.Run(() => Place(half, mod));
            StopPoint.Pass("r-placed");
            Drop(mod);
            _log($"restored {mod.Name} as {Path.GetFileName(to)}");
            return to;
        }
        catch
        {
            UserRights.Run(() => TryDelete(half));
            mod.Stage = QuarantineStage.Kept;
            _table.Save();
            throw;
        }
    }

    private static string Place(string half, QuarantinedMod mod)
    {
        string folder = Path.GetDirectoryName(mod.Original)!, name = Path.GetFileNameWithoutExtension(mod.Original), ending = Path.GetExtension(mod.Original);
        for (int n = 0; ; n++)
        {
            string to = n == 0 ? mod.Original : Path.Combine(folder, $"{name} (restored{(n == 1 ? "" : " " + n)}){ending}");
            if (Path.Exists(to))
            {
                if (IsSame(to, mod.Sha256))
                {
                    File.Delete(half); // it's there already
                    return to;
                }

                continue;
            }

            try
            {
                using var file = ModFile.Open(half, toMove: true);
                file.Rename(to);
                return to;
            }
            catch (NameTakenException)
            {
                // Something took the name just now, so try the next one.
            }
        }
    }

    /// <summary>
    /// The user wants to keep a mod that's still in use, so its original is still in place. Only the locked copy goes. False
    /// when the original isn't there any more.
    /// </summary>
    public bool CallOff(QuarantinedMod mod)
    {
        if (mod.Stage != QuarantineStage.Proved || !IsSame(mod.From, mod.Sha256))
        {
            return false;
        }

        Drop(mod);
        _log($"{mod.Name} stays where it is");
        return true;
    }

    /// <summary>Deletes a mod for good. The user was asked first, because this can't be undone.</summary>
    public void Delete(QuarantinedMod mod)
    {
        if (mod.Stage != QuarantineStage.Kept)
        {
            throw new InvalidOperationException(mod.Name + " isn't fully in Quarantine yet");
        }

        Drop(mod);
        _log("deleted " + mod.Name + " from Quarantine");
    }

    public void Save() => _table.Save();

    public bool Repair() => _table.Repair();

    /// <summary>
    /// After a crash or a power cut: finishes what was proved, drops what wasn't, and finishes a restore that had started.
    /// When the list itself was lost, it's made again from the notes in the locked copies.
    /// </summary>
    public void Recover()
    {
        foreach (var mod in _table.Data.Mods.ToList())
        {
            if (mod.Stage == QuarantineStage.Kept && File.Exists(Locked(mod)))
            {
                continue;
            }

            if (mod.Stage == QuarantineStage.Noted || !Opens(mod))
            {
                // Without a good locked copy the original is never touched. If it's still there, it gets scanned again.
                Drop(mod);
                _log($"after a restart: dropped {mod.Name}, because it has no finished locked copy");
            }
            else if (mod.Stage == QuarantineStage.Proved)
            {
                _log($"after a restart: finishing with {mod.Name}");
                RemoveOriginal(mod);
            }
            else
            {
                try
                {
                    Restore(mod);
                }
                catch (Exception ex) when (IsBroken(ex))
                {
                    _log($"after a restart: couldn't finish restoring {mod.Name}: {ex.Message}");
                }
            }
        }

        foreach (string locked in Directory.GetFiles(_folder, "*.locked").Where(f => Find(Path.GetFileNameWithoutExtension(f)) is null))
        {
            if (_table.Problem is null)
            {
                TryDelete(locked); // deleted or restored already, and only the copy was left
                continue;
            }

            try
            {
                string sha256 = _box.Open<QuarantinedMod>(locked, null, out var mod);
                if (sha256 == mod.Sha256 && mod.Id == Path.GetFileNameWithoutExtension(locked))
                {
                    mod.Stage = QuarantineStage.Proved;
                    _table.Data.Mods.Add(mod);
                    _table.Save();
                    _log($"after a restart: found {mod.Name} again in Quarantine");
                    RemoveOriginal(mod);
                }
            }
            catch (Exception ex) when (IsBroken(ex))
            {
                _log($"after a restart: {Path.GetFileName(locked)} can't be opened: {ex.Message}");
            }
        }
    }

    private bool Opens(QuarantinedMod mod)
    {
        try
        {
            return _box.Open<QuarantinedMod>(Locked(mod), null, out _) == mod.Sha256;
        }
        catch (Exception ex) when (IsBroken(ex))
        {
            return false;
        }
    }

    private static bool IsBroken(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException;

    private string Locked(QuarantinedMod mod) => Path.Combine(_folder, mod.Id + ".locked");

    private void Drop(QuarantinedMod mod)
    {
        _table.Data.Mods.Remove(mod);
        _table.Save();
        TryDelete(Locked(mod));
    }

    private static bool IsSame(string path, string sha256)
    {
        try
        {
            return ModFile.Sha256Of(path) == sha256;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It's removed at the next start.
        }
    }
}
