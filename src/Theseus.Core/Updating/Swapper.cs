using Theseus.Core.Backups;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Windows;

namespace Theseus.Core.Updating;

/// <summary>Why a swap can't happen. Nothing was changed.</summary>
public sealed class SwapStoppedException(string why) : IOException(why);

/// <summary>
/// Swaps mods for another version. At every moment there's at most one version that Minecraft can load, and after a power cut
/// it goes on where it was. Based on the tested update prototype.
/// </summary>
public sealed class Swapper(SealedTable<UpdateList> table, string oldFolder, Action<string> log)
{
    private UpdateList Data => table.Data;

    public string SavedMod(OldVersion old) => Path.Combine(oldFolder, old.Id + ".jar");
    public string SavedSettings(OldVersion old) => Path.Combine(oldFolder, old.Id + ".settings");

    /// <summary>
    /// Does the job that's written down, from wherever it got to. Returns whether the mods were swapped. When a file is in
    /// use, or the user isn't logged in, it fails with that exception and the next try goes on.
    /// </summary>
    /// <param name="giveUp">The mods folder is gone for good, so there's nothing left to finish.</param>
    public bool Finish(bool keepOld, bool giveUp = false)
    {
        var job = Data.Job!;
        if (job.Step == SwapStep.Preparing)
        {
            try
            {
                Prepare(job);
            }
            catch (Exception ex) when (ex is not (NobodyLoggedInException or FileInUseException))
            {
                Undo(job);
                throw ex as SwapStoppedException ?? new SwapStoppedException(ex.Message);
            }

            Set(job, SwapStep.Swapping);
            StopPoint.Pass("u-prepared");
        }

        // A folder that isn't there, maybe on a USB drive, says nothing about the files in it. Nothing gets decided until it's back.
        if (!giveUp && job.Mods.Exists(m => !ModFile.HasFolder(m.New)))
        {
            throw new IOException("the mods folder isn't there right now");
        }

        if (job.Step == SwapStep.Swapping)
        {
            try
            {
                foreach (var mod in job.Mods)
                {
                    SwapOne(mod);
                }
            }
            catch (Exception ex) when (ex is not NobodyLoggedInException and (IOException or UnauthorizedAccessException))
            {
                log("couldn't finish an update, so everything goes back: " + ex.Message);
                Set(job, SwapStep.GoingBack);
            }

            if (job.Step == SwapStep.Swapping)
            {
                foreach (var mod in job.Mods.Where(m => m.Settings.Length > 0 && File.Exists(m.Settings)))
                {
                    PutSettings(mod);
                }

                Set(job, SwapStep.Cleaning);
            }
        }

        if (job.Step == SwapStep.GoingBack)
        {
            foreach (var mod in job.Mods)
            {
                if (Is(mod.New, mod.NewSha256) && (mod.Old.Length == 0 || Is(mod.Going, mod.OldSha256)))
                {
                    Rename(mod.New, mod.Coming, mod.NewSha256);
                }

                if (mod.Old.Length > 0 && Is(mod.Going, mod.OldSha256) && !ModFile.Exists(mod.Old))
                {
                    Rename(mod.Going, mod.Old, mod.OldSha256);
                }
            }

            Undo(job);
            throw new IOException("a file couldn't be changed"); // it can work the next time
        }

        foreach (var mod in job.Mods)
        {
            if (mod.Old.Length > 0)
            {
                Remove(mod.Going, mod.OldSha256);
            }

            Remove(mod.Coming, mod.NewSha256);
        }

        StopPoint.Pass("u-cleaned");
        foreach (var mod in job.Mods)
        {
            Drop(Data.Old.Where(o => o != mod.Save && SameMod(o, mod.Save)));
            if (keepOld && !job.IsGoingBack)
            {
                Data.Old.RemoveAll(o => o.Id == mod.Save.Id);
                Data.Old.Add(mod.Save);
            }
        }

        Data.Job = null;
        table.Save();
        CleanUp();
        return true;
    }

    /// <summary>The folder of the game that a mod belongs to.</summary>
    public static string GameOf(string mod)
    {
        for (var folder = Path.GetDirectoryName(mod); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetFileName(folder).Equals("mods", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(folder) is { } game)
            {
                return game;
            }
        }

        return Path.GetDirectoryName(Path.GetDirectoryName(mod)) ?? "";
    }

    public static bool SameMod(OldVersion a, OldVersion b) =>
        HeldMods.Same(Path.GetDirectoryName(a.Path)!, Path.GetDirectoryName(b.Path)!) && (a.ModIds.Intersect(b.ModIds).Any() || HeldMods.Same(a.Path, b.Path));

    public void Drop(IEnumerable<OldVersion> old)
    {
        foreach (var gone in old.ToList())
        {
            Data.Old.Remove(gone);
        }

        table.Save();
        CleanUp();
    }

    /// <summary>Deletes saved versions that aren't on the list any more.</summary>
    public void CleanUp()
    {
        if (Data.Job is not null)
        {
            return;
        }

        foreach (string file in Directory.GetFiles(oldFolder).Where(f => !Data.Old.Exists(o => o.Id == Path.GetFileNameWithoutExtension(f) && !f.EndsWith(".half", StringComparison.Ordinal))))
        {
            File.Delete(file);
        }
    }

    private void Set(SwapJob job, SwapStep step)
    {
        job.Step = step;
        table.Save();
    }

    private void Prepare(SwapJob job)
    {
        foreach (var mod in job.Mods)
        {
            bool replaces = mod.Old.Length > 0;
            if (replaces && !Is(mod.Old, mod.OldSha256))
            {
                throw new SwapStoppedException("the mod was changed or moved meanwhile");
            }

            if (!HeldMods.Same(mod.Old, mod.New) && ModFile.Exists(mod.New) && !(!replaces && Is(mod.New, mod.NewSha256)))
            {
                throw new SwapStoppedException($"there's already a file called {Path.GetFileName(mod.New)}");
            }

            foreach (string left in replaces ? new[] { mod.Coming, mod.Going } : [mod.Coming])
            {
                if (ModFile.Exists(left) && !(left == mod.Coming && Is(left, mod.NewSha256)))
                {
                    UserRights.Run(() => File.Delete(left)); // only Theseus gives files this name
                }
            }

            if (replaces)
            {
                using (ModFile.Open(mod.Old, toMove: true))
                {
                    // Something else has it open when this fails, and then nothing is started.
                }

                Save(mod);
            }

            StopPoint.Pass("u-backed-up");
            if (!Is(mod.Coming, mod.NewSha256))
            {
                using (var from = new FileStream(mod.From, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var to = UserRights.Run(() => new FileStream(mod.Coming, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                {
                    from.CopyTo(to);
                    to.Flush(flushToDisk: true);
                }

                if (!Is(mod.Coming, mod.NewSha256))
                {
                    throw new SwapStoppedException("the copy of the new version was damaged");
                }
            }

            StopPoint.Pass("u-new-copied");
        }
    }

    private void Save(Swap mod)
    {
        string to = SavedMod(mod.Save);
        if (!File.Exists(to) || Fingerprint.Sha256Of(to) != mod.OldSha256)
        {
            string half = to + ".half";
            File.Delete(half);
            string got = Fingerprint.CopyAndTake(mod.Old, half).Sha256;
            StopPoint.Pass("u-backup-half");
            if (got != mod.OldSha256)
            {
                throw new SwapStoppedException("the mod changed while it was being saved");
            }

            using (var file = new FileStream(half, FileMode.Open, FileAccess.ReadWrite))
            {
                file.Flush(flushToDisk: true);
            }

            File.Move(half, to, overwrite: true);
        }

        string game = GameOf(mod.Old);
        SettingsFiles.Save(game, SettingsFiles.Of(game, mod.Save.ModIds), SavedSettings(mod.Save));
    }

    private static void SwapOne(Swap mod)
    {
        if (mod.Old.Length > 0)
        {
            if (Is(mod.Old, mod.OldSha256))
            {
                Rename(mod.Old, mod.Going, mod.OldSha256);
            }
            else if (!HeldMods.Same(mod.Old, mod.New) && ModFile.Exists(mod.Old))
            {
                throw new IOException(Path.GetFileName(mod.Old) + " was changed meanwhile"); // never two versions at once
            }
        }

        StopPoint.Pass("u-old-off");
        if (!Is(mod.New, mod.NewSha256))
        {
            Rename(mod.Coming, mod.New, mod.NewSha256);
        }

        StopPoint.Pass("u-new-on");
    }

    private void PutSettings(Swap mod)
    {
        try
        {
            SettingsFiles.Put(GameOf(mod.New), mod.Settings);
        }
        catch (Exception ex) when (ex is not NobodyLoggedInException and (IOException or UnauthorizedAccessException or InvalidDataException))
        {
            log($"couldn't put the settings of {mod.Save.Name} back: {ex.Message}");
        }
    }

    private void Undo(SwapJob job)
    {
        foreach (var mod in job.Mods)
        {
            Remove(mod.Coming, null);
        }

        Data.Job = null;
        table.Save();
        CleanUp();
    }

    private static bool Is(string path, string sha256)
    {
        try
        {
            return ModFile.Exists(path) && ModFile.Sha256Of(path) == sha256;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static void Rename(string from, string to, string sha256)
    {
        using var file = ModFile.Open(from, toMove: true);
        if (file.Sha256() != sha256)
        {
            throw new SwapStoppedException(Path.GetFileName(from) + " was changed meanwhile");
        }

        file.Rename(to);
    }

    // Without a fingerprint it's a half copy of Theseus's own.
    private static void Remove(string path, string? sha256)
    {
        try
        {
            if (ModFile.Exists(path))
            {
                using var file = ModFile.Open(path, toMove: true);
                if (sha256 is null || file.Sha256() == sha256)
                {
                    file.Delete();
                }
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // It's gone already.
        }
    }
}
