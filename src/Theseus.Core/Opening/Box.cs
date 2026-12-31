namespace Theseus.Core.Opening;

/// <summary>One program to run in the locked box.</summary>
public sealed record BoxJob(string Program, IReadOnlyList<string> Arguments, string Folder)
{
    public int MemoryMB { get; init; } = 3072;

    /// <summary>
    /// How much processor time it may use. Scans run at the lowest priority, so on a busy PC the clock on the wall says
    /// nothing about how much work was done.
    /// </summary>
    public TimeSpan ProcessorTime { get; init; } = TimeSpan.FromSeconds(180);

    /// <summary>The end of it, however busy the PC is.</summary>
    public TimeSpan Deadline { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>The only settings the program gets to see.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();
}

/// <param name="Output">What it printed, up to 1 MB.</param>
/// <param name="Problem">Why there's no good answer, in plain words. Null when it ended by itself.</param>
public sealed record BoxAnswer(int ExitCode, string Output, string? Problem);

/// <summary>Runs a program that has to read something dangerous.</summary>
public interface IBox
{
    BoxAnswer Run(BoxJob job, CancellationToken stop);
}
