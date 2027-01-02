using Theseus.Core.Storage;

namespace Theseus.Core.Guarding;

/// <summary>One mod that Theseus renamed so Minecraft can't load it.</summary>
public sealed class HeldMod
{
    public string Original { get; set; } = "";
    public string HeldAs { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public DateTime Since { get; set; }

    /// <summary>The user chose "Keep it out". It stays held and Theseus stops asking.</summary>
    public bool KeptOut { get; set; }
}

public sealed class HeldList
{
    public List<HeldMod> Mods { get; set; } = [];
}

public enum ReleaseResult
{
    /// <summary>It has its own name again.</summary>
    Back,

    /// <summary>Another file has its name now, so it stays disabled.</summary>
    NameTaken,

    /// <summary>The held file is gone, or something else changed it. Theseus only changes back what it renamed itself.</summary>
    NotOurs
}

/// <summary>
/// Holds mods by adding ".disabled" to their name. Everything is written down first, so after a power cut a mod is either
/// held or back, and never lost.
/// </summary>
public sealed class HeldMods(SealedTable<HeldList> table, Action<string> log)
{
    public const string Ending = ".disabled";

    public IReadOnlyList<HeldMod> All => table.Data.Mods;

    public HeldMod? Of(string path) => table.Data.Mods.Find(m => Same(m.Original, path) || Same(m.HeldAs, path));

    /// <summary>Renames a mod so it can't load. Fails with an exception, and changes nothing, when the file isn't what it was.</summary>
    public HeldMod? Hold(string path, string sha256, DateTime now)
    {
        using var file = ModFile.Open(path, toMove: true);
        if (file.Sha256() != sha256)
        {
            return null; // swapped at the last moment: it gets looked at again as a new file
        }

        string heldAs = path + Ending;
        for (int n = 1; ModFile.Exists(heldAs); n++)
        {
            heldAs = path + (n == 1 ? ".theseus" : ".theseus" + n) + Ending; // the user's own disabled file keeps its name
        }

        var held = new HeldMod { Original = path, HeldAs = heldAs, Sha256 = sha256, Since = now };
        table.Data.Mods.Add(held);
        table.Save();
        StopPoint.Pass("h-noted");
        try
        {
            file.Rename(heldAs);
        }
        catch
        {
            Forget(held);
            throw;
        }

        StopPoint.Pass("h-moved");
        log("holding " + Path.GetFileName(path));
        return held;
    }

    /// <summary>
    /// A newer file with the same name came in while this one was held. That's the one the user wants, so this one waits to
    /// see what happens to it.
    /// </summary>
    public bool WaitsForNewer(HeldMod held) =>
        table.Data.Mods.SkipWhile(m => m != held).Skip(1).Any(m => Same(m.Original, held.Original) && !m.KeptOut);

    /// <summary>Gives a mod its own name back.</summary>
    public ReleaseResult Release(HeldMod held)
    {
        var result = GiveBack(held);
        StopPoint.Pass("h-released");
        Forget(held);
        log(result switch
        {
            ReleaseResult.Back => "released " + Path.GetFileName(held.Original),
            ReleaseResult.NameTaken => $"another file is called {Path.GetFileName(held.Original)} now, so the held one stays disabled",
            _ => $"the held copy of {Path.GetFileName(held.Original)} was changed or removed by something else"
        });
        return result;
    }

    private static ReleaseResult GiveBack(HeldMod held)
    {
        try
        {
            using var file = ModFile.Open(held.HeldAs, toMove: true);
            if (file.Sha256() != held.Sha256)
            {
                return ReleaseResult.NotOurs;
            }

            if (ModFile.Exists(held.Original))
            {
                using var other = OpenIfSame(held.Original, held.Sha256);
                if (other is null)
                {
                    return ReleaseResult.NameTaken;
                }

                file.Delete(); // the same mod is already back under its own name
                return ReleaseResult.Back;
            }

            file.Rename(held.Original);
            return ReleaseResult.Back;
        }
        catch (NameTakenException)
        {
            return ReleaseResult.NameTaken;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (!ModFile.HasFolder(held.HeldAs))
            {
                throw new IOException("its folder isn't there right now", ex); // a USB drive or a network folder. It's tried again.
            }

            return ReleaseResult.NotOurs;
        }
    }

    /// <summary>
    /// A launcher put a held mod back. Removes that extra copy, as long as the held one is still there and both are the same.
    /// </summary>
    public bool RemoveExtraCopy(HeldMod held, string path)
    {
        using var kept = OpenIfSame(held.HeldAs, held.Sha256);
        if (kept is null)
        {
            return false;
        }

        using var extra = ModFile.Open(path, toMove: true);
        if (extra.Sha256() != held.Sha256)
        {
            return false;
        }

        extra.Delete();
        log($"{Path.GetFileName(path)} was put back while it's held, so the extra copy was removed");
        return true;
    }

    public bool Repair() => table.Repair();

    /// <summary>Takes a mod off the list without touching any file.</summary>
    public void Forget(HeldMod held)
    {
        table.Data.Mods.Remove(held);
        table.Save();
    }

    public void KeepOut(HeldMod held)
    {
        held.KeptOut = true;
        table.Save();
    }

    /// <summary>After a power cut: a note without a held file means the mod was never moved, or is already back.</summary>
    public void Recover()
    {
        foreach (var held in table.Data.Mods.Where(m => !ModFile.Exists(m.HeldAs)).ToList())
        {
            // The disk or the folder may just not be there yet. Only a folder that's there and lacks the file says anything.
            if (ModFile.HasFolder(held.HeldAs))
            {
                Forget(held);
                log($"after a restart: {Path.GetFileName(held.Original)} isn't held any more");
            }
        }
    }

    // Stays open while the other copy is deleted, so nothing can change it in between.
    private static ModFile? OpenIfSame(string path, string sha256)
    {
        ModFile? file = null;
        try
        {
            file = ModFile.Open(path, toMove: false);
            if (file.Sha256() == sha256)
            {
                return file;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Then nobody can say that it's the same.
        }

        file?.Dispose();
        return null;
    }

    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
