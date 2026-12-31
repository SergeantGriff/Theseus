using Theseus.Core.Windows;

namespace Theseus.Core.Scanning;

/// <summary>Reads the note that Windows attaches to a downloaded file. It says which site the file came from.</summary>
public static class DownloadNote
{
    /// <summary>The site's name, or an empty text when there's no note.</summary>
    public static string SiteOf(string path)
    {
        try
        {
            return Read(UserRights.Run(() => File.ReadAllText(path + ":Zone.Identifier")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return "";
        }
    }

    public static string Read(string note)
    {
        string? file = null, page = null;
        foreach (string line in note.Split('\n').Take(50))
        {
            file ??= After(line, "HostUrl=");
            page ??= After(line, "ReferrerUrl=");
        }

        // The file's own address says more than the page it was clicked on. "about:internet" says nothing.
        return Site(file) ?? Site(page) ?? "";
    }

    private static string? After(string line, string start) =>
        line.StartsWith(start, StringComparison.OrdinalIgnoreCase) ? line[start.Length..].Trim() : null;

    private static string? Site(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? uri.Host.ToLowerInvariant() : null;
}
