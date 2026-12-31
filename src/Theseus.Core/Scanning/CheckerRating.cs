namespace Theseus.Core.Scanning;

public enum Rating { Pass, Weak, NeedsReview, Serious, Unreadable }

/// <summary>
/// Turns the mod checker's own words into what Theseus does. Its colors can't be used alone: "Needs review" is orange, the
/// same as "Likely malicious", but only the second one is serious.
/// </summary>
public static class CheckerRating
{
    /// <summary>Every rating the checker can give. A test compares this list with the checker itself.</summary>
    public static readonly IReadOnlyDictionary<(string Level, string Label), Rating> Table = new Dictionary<(string, string), Rating>
    {
        [("red", "Malicious")] = Rating.Serious,
        [("red", "Remote access trojan")] = Rating.Serious,
        [("orange", "Likely malicious")] = Rating.Serious,
        [("orange", "Highly suspicious")] = Rating.Serious,
        [("orange", "Needs review")] = Rating.NeedsReview,
        [("orange", "Suspicious")] = Rating.NeedsReview, // mild findings with a high score: the color goes up, the words stay
        [("orange", "Worth a look")] = Rating.NeedsReview,
        [("amber", "Suspicious")] = Rating.Weak,
        [("amber", "Worth a look")] = Rating.Weak,
        [("amber", "Scan incomplete")] = Rating.Unreadable,
        [("green", "Looks clean")] = Rating.Pass,
        [("green", "No known indicators")] = Rating.Pass
    };

    /// <param name="level">red, orange, amber or green.</param>
    /// <param name="label">The words next to it. A red one can also be the name of the malware.</param>
    /// <param name="incomplete">The checker says it couldn't read everything.</param>
    /// <param name="surprise">True when this rating isn't in the table, so it has to be written to the log.</param>
    public static Rating Read(string level, string label, bool incomplete, out bool surprise)
    {
        surprise = false;
        if (level == "red")
        {
            return Rating.Serious; // whatever it's called, and even if part of the file couldn't be read
        }

        bool known = Table.TryGetValue((level, label), out var rating);
        if (rating == Rating.Serious)
        {
            return rating;
        }

        if (incomplete || label == "Scan incomplete")
        {
            return Rating.Unreadable;
        }

        if (known)
        {
            return rating;
        }

        surprise = true;
        return Rating.Weak;
    }
}
