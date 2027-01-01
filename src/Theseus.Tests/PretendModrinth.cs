using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Theseus.Tests;

/// <summary>One version of a mod on the pretend Modrinth. A mod is a plain text file here.</summary>
internal sealed record PretendVersion(string Project, string Number, string Content, string File)
{
    public string Id => Project + new string([.. Number.Where(char.IsLetterOrDigit)]);
    public DateTime Published { get; init; } = new(2026, 6, 1);
    public string Type { get; init; } = "release";
    public string[] Games { get; init; } = ["1.21.1"];
    public string[] Loaders { get; init; } = ["fabric"];
    public string[] Needs { get; init; } = [];

    /// <summary>What really comes when it's downloaded, and the size and place that Modrinth says.</summary>
    public string? Sends { get; init; }
    public long? Size { get; init; }
    public string? Address { get; init; }

    public string Sha512 => Convert.ToHexStringLower(SHA512.HashData(Encoding.UTF8.GetBytes(Content)));
    public string Url => Address ?? $"https://cdn.modrinth.com/data/{Project}/versions/{Id}/{Uri.EscapeDataString(File)}";

    public object Json => new
    {
        id = Id, project_id = Project, version_number = Number, version_type = Type, date_published = Published.ToString("o") + "Z", game_versions = Games, loaders = Loaders,
        dependencies = Needs.Select(n => new { project_id = n, version_id = (string?)null, file_name = (string?)null, dependency_type = "required" }),
        files = new[] { new { primary = true, url = Url, filename = File, size = Size ?? Encoding.UTF8.GetByteCount(Content), hashes = new { sha512 = Sha512, sha1 = "x" } } }
    };
}

internal sealed class PretendModrinth
{
    public List<PretendVersion> Versions { get; } = [];
    public int Code { get; set; } = 200;
    public int Downloads { get; private set; }

    /// <summary>It answers with its newest version, whatever was asked. The real one shouldn't, and Theseus checks anyway.</summary>
    public bool Careless { get; set; }

    public (int, string)? Answer(HttpRequestMessage question)
    {
        var address = question.RequestUri!;
        if (address.Host == "cdn.modrinth.com")
        {
            Downloads++;
            return Versions.Find(v => v.Url == address.AbsoluteUri) is { } file && Code == 200 ? (200, file.Sends ?? file.Content) : (404, "");
        }

        if (!address.AbsolutePath.StartsWith("/v2/version_files", StringComparison.Ordinal))
        {
            return null;
        }

        if (Code != 200)
        {
            return (Code, "");
        }

        using var asked = JsonDocument.Parse(question.Content!.ReadAsStringAsync().Result);
        string[] Words(string name) => [.. asked.RootElement.GetProperty(name).EnumerateArray().Select(w => w.GetString()!)];
        var found = new Dictionary<string, object>();
        foreach (string print in Words("hashes"))
        {
            if (Versions.Find(v => v.Sha512 == print) is not { } now)
            {
                continue;
            }

            if (address.AbsolutePath.EndsWith("/update", StringComparison.Ordinal))
            {
                var fits = Versions.Where(v => v.Project == now.Project && (Careless || (Words("version_types").Contains(v.Type) && v.Games.Intersect(Words("game_versions")).Any() && v.Loaders.Intersect(Words("loaders")).Any())));
                if (fits.MaxBy(v => v.Published) is { } newest)
                {
                    found[print] = newest.Json;
                }
            }
            else
            {
                found[print] = now.Json;
            }
        }

        return (200, JsonSerializer.Serialize(found));
    }
}
