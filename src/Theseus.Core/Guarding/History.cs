namespace Theseus.Core.Guarding;

/// <summary>Green is fine, gold is a choice of the user, orange needs or had a choice, red was dangerous.</summary>
public enum HistoryColor
{
    Green, Gold, Orange, Red
}

/// <summary>One line on the History page.</summary>
/// <param name="Mod">The mod's fingerprint, or empty for a whole scan.</param>
public sealed record HistoryLine(DateTime When, string Mod, string Name, HistoryColor Color, string Text);

public sealed class HistoryList
{
    /// <summary>The oldest first.</summary>
    public List<HistoryLine> Lines { get; set; } = [];
}
