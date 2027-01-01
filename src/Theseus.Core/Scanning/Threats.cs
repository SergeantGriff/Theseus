using System.Text.RegularExpressions;

namespace Theseus.Core.Scanning;

/// <param name="Name">A few words, such as "Password stealer".</param>
/// <param name="Does">One sentence about what it tries.</param>
/// <param name="MayHaveDone">One sentence for when it already ran.</param>
public sealed record Threat(string Name, string Does, string MayHaveDone);

/// <summary>Says in plain words what kind of threat a flag is about.</summary>
public static partial class Threats
{
    public static readonly Threat Other = new("Dangerous code", "It has code that can harm your PC.", "It may have harmed your PC or taken information.");

    private static readonly Threat Stealer = new("Password stealer", "It tries to steal your saved passwords and logins.", "It may have stolen your passwords or other information."),
        Known = new("Known malware", "It matches malware that's already known.", "It may have stolen your passwords or other information."),
        Loader = new("Downloads hidden files", "It downloads other code and runs it.", "It may have put other malware on your PC."),
        Remote = new("Remote control", "It lets someone else control your PC.", "Someone may have controlled your PC."),
        Fake = new("Fake copy of another mod", "It pretends to be another mod.", "It may have stolen your passwords or other information."),
        Flagged = new("Flagged by antivirus programs", "Several antivirus programs call it malware.", "It may have stolen your passwords or other information.");

    [GeneratedRegex("password|login|cookie|token|session|wallet|account|credential|steal", RegexOptions.IgnoreCase)]
    private static partial Regex Steals();

    [GeneratedRegex("download|from outside the mod|loads code|payload|dropper", RegexOptions.IgnoreCase)]
    private static partial Regex Loads();

    [GeneratedRegex("remote access|remote control|backdoor|trojan|reverse shell", RegexOptions.IgnoreCase)]
    private static partial Regex Controls();

    /// <param name="reason">The text of the flag that counted most.</param>
    public static Threat Of(ScanRecord record, string reason)
    {
        string all = reason + " " + string.Join(" ", record.OwnFlags.Where(f => f.Serious).Select(f => f.Text)) + " " + string.Join(" ", record.CheckerFound);
        return Controls().IsMatch(reason) ? Remote : Steals().IsMatch(all) ? Stealer : Loads().IsMatch(all) ? Loader : record.KnownMalware ? Known : record.Imposter ? Fake : record.OwnFlags.Exists(f => f.Serious) ? Other : Flagged;
    }
}
