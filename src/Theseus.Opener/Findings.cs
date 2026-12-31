namespace Theseus.Opener;

/// <summary>How much one finding says. Serious is enough for Quarantine. Review and Mild never are.</summary>
internal enum Weight { Mild, Review, Serious }

/// <summary>
/// One thing a rule noticed. Two findings with the same Topic are two looks at the same thing, so they count as one clue.
/// </summary>
internal sealed record Finding(string Rule, Weight Weight, string Topic, string Text, string Where);

internal sealed class Findings
{
    private readonly Dictionary<string, Finding> _byTopic = new(StringComparer.Ordinal);

    /// <summary>One finding for each topic, the heaviest first.</summary>
    public IReadOnlyList<Finding> All => [.. _byTopic.Values.OrderByDescending(f => f.Weight).ThenBy(f => f.Rule, StringComparer.Ordinal)];

    public void Add(string rule, Weight weight, string topic, string text, string where)
    {
        if (!_byTopic.TryGetValue(topic, out var had) || had.Weight < weight)
        {
            _byTopic[topic] = new Finding(rule, weight, topic, text, where.Length > 300 ? where[..300] : where);
        }
    }
}
