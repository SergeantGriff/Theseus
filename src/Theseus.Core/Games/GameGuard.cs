using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Core.Games;

/// <summary>A game that Theseus paused. It's written down, so it can never stay frozen if Theseus gets stopped.</summary>
public sealed record PausedGame(int Id, DateTime Started);

public sealed class PausedList
{
    public List<PausedGame> Games { get; set; } = [];
}

/// <summary>
/// Blocks Minecraft while a new mod is still being scanned, and closes it when a mod that's running turns out to be malware.
/// It pauses the game first, then decides, then lets it go on or ends it. Any other Java program goes right on.
/// </summary>
public sealed class GameGuard : IDisposable
{
    /// <summary>How long Minecraft gets to save the world and close by itself.</summary>
    public static readonly TimeSpan TimeToClose = TimeSpan.FromSeconds(20);

    /// <summary>The longest the game is paused. On a very slow disk it goes on, and Theseus decides a little later.</summary>
    public static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);

    private sealed record Game(IProgram Program, string Folder, IReadOnlyList<string> Loaded, HashSet<string> KnownAtStart)
    {
        public Task? Closing { get; set; }
    }

    private readonly ModKeeper _keeper;
    private readonly IPrograms _programs;
    private readonly Func<GuardSettings> _settings;
    private readonly SealedTable<PausedList> _paused;
    private readonly Action<string> _log;
    private readonly TimeSpan _timeToClose;
    private readonly Lock _gate = new();
    private readonly List<Game> _games = [];
    private volatile bool _ended;

    /// <param name="timeToClose">Only tests change it.</param>
    public GameGuard(ModKeeper keeper, IPrograms programs, Func<GuardSettings> settings, string dataFolder, MasterKey key, Action<string> log, TimeSpan? timeToClose = null)
    {
        _keeper = keeper;
        _programs = programs;
        _settings = settings;
        _log = log;
        _timeToClose = timeToClose ?? TimeToClose;
        _paused = new SealedTable<PausedList>(Path.Combine(dataFolder, "paused.txt"), key.For("paused"));
        LetGo();
        FindRunning();
        keeper.Playing = () => Playing;
        keeper.Stepped += Check;
    }

    /// <summary>Minecraft is running with mods from a folder that Theseus scans.</summary>
    public bool Playing
    {
        get
        {
            lock (_gate)
            {
                return _games.Count > 0;
            }
        }
    }

    /// <summary>A Java program just started. It's paused right here, and everything else happens after that.</summary>
    public Task JavaStarted(int id)
    {
        if (_ended || _keeper.Paused || _programs.Open(id) is not { } program)
        {
            return Task.CompletedTask;
        }

        if (!program.Pause())
        {
            program.Dispose();
            return Task.CompletedTask;
        }

        return Task.Run(() => Consider(program));
    }

    private void Consider(IProgram program)
    {
        bool paused = true, keep = false, noted = false;
        try
        {
            if (FolderOf(program) is not { } folder)
            {
                return; // another program, or a game in a folder that Theseus doesn't scan
            }

            Note(program, true);
            noted = true;
            var deciding = Task.Run(() => _keeper.MayStart(folder));
            if (!deciding.Wait(LongestPause))
            {
                program.Resume();
                paused = false;
                _log("Minecraft goes on while its mods are still being checked, because that takes long");
            }

            var answer = deciding.GetAwaiter().GetResult();
            if (answer.Allowed)
            {
                Add(new Game(program, folder, answer.Loaded, [.. _keeper.Dangerous(answer.Loaded).Select(d => d.Mod.Record.Sha256)]));
                keep = true;
                _log($"Minecraft started with {answer.Loaded.Count} mods");
            }
            else
            {
                program.End();
                paused = false;
                _log($"Minecraft was stopped: {answer.StillScanning.Count} new mods are still being scanned");
            }
        }
        catch (Exception ex)
        {
            _log("couldn't decide about a game that started: " + ex.Message);
        }
        finally
        {
            if (paused)
            {
                program.Resume(); // whatever went wrong, it never stays frozen
            }

            if (noted)
            {
                Note(program, false);
            }

            if (!keep)
            {
                program.Dispose();
            }
        }
    }

    private string? FolderOf(IProgram program) =>
        GameCommand.GameFolder(program.CommandLine, program.Folder) is { } game ? _keeper.ModsFolderOf(game) : null;

    private void Add(Game game)
    {
        lock (_gate)
        {
            _games.Add(game);
        }

        _ = game.Program.Ended.ContinueWith(_ => Closed(game), TaskScheduler.Default);
    }

    private void Closed(Game game)
    {
        lock (_gate)
        {
            if (!_games.Remove(game))
            {
                return;
            }
        }

        _log("Minecraft closed");
        _keeper.GameClosed();
        if (game.Closing is null)
        {
            game.Program.Dispose();
        }
    }

    // Did a mod that's running turn out to be dangerous? What was known when the game started doesn't count: the user chose
    // to play with that.
    private void Check()
    {
        List<Game> games;
        lock (_gate)
        {
            games = [.. _games.Where(g => g.Closing is null)];
        }

        var settings = _settings();
        foreach (var game in games)
        {
            var found = _keeper.Dangerous(game.Loaded).Where(d => !game.KnownAtStart.Contains(d.Mod.Record.Sha256)).ToList();
            if (settings.WhenDangerous != WhenDangerous.JustTellMe && found.Exists(d => ClosesTheGame(d.Mod.Record, settings)))
            {
                Close(game);
            }
        }
    }

    /// <summary>
    /// Enough engines close the game without asking. The number is never lower than the one that quarantines, and an exact
    /// match with known malware always counts. When only the Theseus scanner calls it dangerous, the user decides.
    /// </summary>
    internal static bool ClosesTheGame(ScanRecord record, GuardSettings settings) =>
        settings.CloseAt is { } flags
        && (record.KnownMalware || (settings.Scan.UseVirusTotal && record.EnginesFlagged >= Math.Max(flags, settings.Scan.Strictness)));

    /// <summary>The user clicked "Close Minecraft" on a notification.</summary>
    public Task CloseNow()
    {
        List<Game> games;
        lock (_gate)
        {
            games = [.. _games];
        }

        return Task.WhenAll(games.Select(Close));
    }

    private Task Close(Game game)
    {
        lock (_gate)
        {
            if (!_games.Contains(game))
            {
                return Task.CompletedTask; // it closed by itself just now
            }

            return game.Closing ??= Task.Run(async () =>
            {
                bool asked = game.Program.AskToClose();
                _log(asked ? "asked Minecraft to save and close" : "Minecraft has no window to close");
                if (asked)
                {
                    await Task.WhenAny(game.Program.Ended, Task.Delay(_timeToClose)).ConfigureAwait(false);
                }

                if (!game.Program.HasEnded)
                {
                    game.Program.End();
                    _log("Minecraft was forced to close");
                }

                await Task.WhenAny(game.Program.Ended, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
                Closed(game);
                game.Program.Dispose();
            });
        }
    }

    // ---- after a restart

    private void Note(IProgram program, bool paused)
    {
        lock (_gate)
        {
            _paused.Data.Games.RemoveAll(g => g.Id == program.Id);
            if (paused)
            {
                _paused.Data.Games.Add(new PausedGame(program.Id, program.Started));
            }

            _paused.Save();
        }
    }

    // Theseus was stopped while it had a game paused. The game goes on.
    private void LetGo()
    {
        if (_paused.Data.Games.Count == 0)
        {
            return;
        }

        foreach (var game in _paused.Data.Games)
        {
            using var program = _programs.Open(game.Id);
            if (program is not null && program.Started == game.Started)
            {
                program.Resume();
                _log("after a restart: let a paused game go on");
            }
        }

        _paused.Data.Games.Clear();
        _paused.Save();
    }

    // Games that were started before Theseus.
    private void FindRunning()
    {
        foreach (int id in _programs.RunningJava())
        {
            if (_programs.Open(id) is not { } program)
            {
                continue;
            }

            try
            {
                if (!program.HasEnded && FolderOf(program) is { } folder)
                {
                    Add(new Game(program, folder, _keeper.AlreadyPlaying(folder, program.Started), []));
                    _log("Minecraft was already running");
                    continue;
                }
            }
            catch (IOException ex)
            {
                _log("couldn't look at a Java program that was already running: " + ex.Message);
            }

            program.Dispose();
        }
    }

    public void Dispose()
    {
        _ended = true;
        _keeper.Stepped -= Check;
        lock (_gate)
        {
            foreach (var game in _games)
            {
                game.Program.Dispose();
            }

            _games.Clear();
        }
    }
}
