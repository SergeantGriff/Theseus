using System.Text.RegularExpressions;

namespace Theseus.Opener.Rules;

/// <summary>
/// Three things the mod checker misses: browser folders on Linux, Mac and old Edge, searches for saved passwords inside
/// browser databases, and FileZilla logins. Each weighs the same as the checker's own rule for Chrome on Windows.
/// </summary>
internal static partial class TheftRules
{
    [GeneratedRegex(@"(?:\.config|Application Support)[/\\]+(?:google-chrome|chromium|BraveSoftware|Microsoft[/\\ ]Edge|microsoft-edge|opera|vivaldi|Google[/\\]+Chrome|Firefox)|\.mozilla[/\\]+firefox|Packages[/\\]+Microsoft\.MicrosoftEdge_|Microsoft[/\\]+Edge[/\\]+User Data",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BrowserFolder();

    [GeneratedRegex(@"Login Data|logins\.json|key[34]\.db|Network[/\\]+Cookies|cookies\.sqlite", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SavedLogins();

    [GeneratedRegex(@"\bselect\b.{0,200}\b(?:password_value|encrypted_value|card_number_encrypted|credit_cards|encryptedPassword)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PasswordSearch();

    [GeneratedRegex(@"\bselect\b.{0,200}\b(?:origin_url|username_value|autofill|moz_cookies|moz_logins)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex BrowserSearch();

    [GeneratedRegex(@"\b(?:recentservers|sitemanager)\.xml\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileZillaLogins();

    public static void Check(ClassFile code, string where, Findings findings)
    {
        foreach (string text in code.Texts)
        {
            if (text.Length is >= 6 and <= 20000)
            {
                Check(text, where, findings);
            }
        }
    }

    public static void Check(string text, string where, Findings findings)
    {
        if (BrowserFolder().IsMatch(text))
        {
            bool logins = SavedLogins().IsMatch(text);
            findings.Add("browser-folder", logins ? Weight.Serious : Weight.Review, "browser",
                logins ? "It opens your browser's saved logins" : "It looks inside your browser's private folder", where);
        }

        if (text.Contains("select", StringComparison.OrdinalIgnoreCase))
        {
            if (PasswordSearch().IsMatch(text))
            {
                findings.Add("browser-search", Weight.Serious, "browser", "It searches your browser for saved passwords, cookies or cards", where);
            }
            else if (BrowserSearch().IsMatch(text))
            {
                findings.Add("browser-search", Weight.Review, "browser", "It searches your browser's saved data", where);
            }
        }

        if (FileZillaLogins().IsMatch(text))
        {
            findings.Add("filezilla", Weight.Serious, "filezilla", "It opens your saved FileZilla logins", where);
        }
    }
}
