using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

/// <summary>
/// Tells right away when something changes in a scanned folder. Windows does the watching, so it costs nothing while nothing
/// happens. Whatever it misses is found by the quick look every few minutes.
/// </summary>
public sealed class FolderWatch(Action changed) : IDisposable
{
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>Starts and stops watching, so these are exactly the folders that are watched. Call it again when one comes back.</summary>
    public void Watch(IEnumerable<string> modsFolders, IEnumerable<string> downloadFolders)
    {
        lock (_gate)
        {
            var wanted = modsFolders.Select(f => (Folder: f, Inside: true)).Concat(downloadFolders.Select(f => (Folder: f, Inside: false))).DistinctBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string old in _watchers.Keys.Where(k => !wanted.Exists(w => HeldMods.Same(w.Folder, k))).ToList())
            {
                Stop(old);
            }

            foreach (var (folder, inside) in wanted.Where(w => !_watchers.ContainsKey(w.Folder) && UserRights.Available && ModFile.Exists(w.Folder)))
            {
                try
                {
                    var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = inside, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite };
                    watcher.Created += (_, _) => changed();
                    watcher.Changed += (_, _) => changed();
                    watcher.Deleted += (_, _) => changed();
                    watcher.Renamed += (_, _) => changed();
                    watcher.Error += (_, _) =>
                    {
                        lock (_gate)
                        {
                            Stop(folder); // the folder went away, or too much happened at once
                        }

                        changed();
                    };
                    UserRights.Run(() =>
                    {
                        using (ExecutionContext.SuppressFlow()) // only the watching starts with the user's rights, not what comes of it
                        {
                            watcher.EnableRaisingEvents = true;
                        }
                    });

                    _watchers[folder] = watcher;
                    changed(); // for whatever came in just before the watching started
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // It isn't there right now. The next call tries again.
                }
            }
        }
    }

    private void Stop(string folder)
    {
        if (_watchers.Remove(folder, out var watcher))
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (string folder in _watchers.Keys.ToList())
            {
                Stop(folder);
            }
        }
    }
}
