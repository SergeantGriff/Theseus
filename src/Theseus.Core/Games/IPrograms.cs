namespace Theseus.Core.Games;

/// <summary>One running program. It stays the same one, even if Windows gives its number to another program later.</summary>
public interface IProgram : IDisposable
{
    int Id { get; }
    DateTime Started { get; }

    /// <summary>How it was started, or an empty text when Windows won't say.</summary>
    string CommandLine { get; }

    /// <summary>The folder it was started in.</summary>
    string Folder { get; }

    bool HasEnded { get; }

    /// <summary>The number a program leaves behind when it ends: 0 when all went well. Null while it's running.</summary>
    int? ExitCode { get; }

    /// <summary>Done when the program has ended.</summary>
    Task Ended { get; }

    /// <summary>Freezes all of it, so it can't load anything. <see cref="Resume"/> lets it go on as if nothing happened.</summary>
    bool Pause();
    void Resume();

    /// <summary>The same as clicking its X, so Minecraft saves the world first. False when it has no window.</summary>
    bool AskToClose();

    /// <summary>Ends it right away.</summary>
    void End();
}

/// <summary>The programs on this PC. Tests use pretend ones.</summary>
public interface IPrograms
{
    IProgram? Open(int id);

    /// <summary>Every java.exe and javaw.exe that's running.</summary>
    IReadOnlyList<int> RunningJava();
}
