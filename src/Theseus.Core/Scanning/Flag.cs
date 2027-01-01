namespace Theseus.Core.Scanning;

/// <summary>The three Scan Methods. Every mod goes through all of them.</summary>
public enum ScanMethod { TheseusScanner, VirusTotal, ModrinthRecords }

/// <summary>
/// One reason to look twice at a mod. A serious flag is enough for Quarantine. A weak one never is.
/// </summary>
/// <param name="Method">Which Scan Method raised it.</param>
/// <param name="Serious">Enough to act on by itself.</param>
/// <param name="NeedsReview">Weak, but the mod is held if VirusTotal has never seen the file.</param>
/// <param name="Topic">What it's about. Two flags about the same thing count as one.</param>
/// <param name="Text">The reason in plain words, without a period.</param>
public sealed record Flag(ScanMethod Method, bool Serious, bool NeedsReview, string Topic, string Text)
{
    /// <summary>The scanning rules behind it. Only for what Theseus's own scanner found.</summary>
    public IReadOnlyList<string>? Rules { get; init; }
}
