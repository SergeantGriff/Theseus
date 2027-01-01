using System.Text.RegularExpressions;
using Theseus.Core.Windows;

namespace Theseus.Core.Updating;

/// <summary>Which Minecraft a mods folder is for.</summary>
/// <param name="Minecraft">Such as 1.21.1.</param>
/// <param name="Loader">fabric, quilt, forge or neoforge, the way Modrinth writes them.</param>
public sealed partial record GameInfo(string Minecraft, string Loader)
{
    private const int MostRead = 1 << 20;

    [GeneratedRegex(@"Loading Minecraft ([0-9A-Za-z][0-9A-Za-z.+_\-]{0,40}) with (Fabric|Quilt) Loader")]
    private static partial Regex FabricLine();

    [GeneratedRegex(@"--fml\.mcVersion,\s*([0-9A-Za-z][0-9A-Za-z.+_\-]{0,40})")]
    private static partial Regex ForgeLine();

    /// <summary>The loaders whose mods it can use.</summary>
    public IReadOnlyList<string> Loaders => Loader == "quilt" ? ["quilt", "fabric"] : [Loader];

    /// <summary>A version number without the parts that only say which Minecraft it's for: "mc1.21.1-0.6.5-fabric" is 0.6.5.</summary>
    public string Short(string number)
    {
        var parts = number.Split(['-', '+', '_', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.ToLowerInvariant() is var w && w is not ("fabric" or "quilt" or "forge" or "neoforge" or "mc" or "minecraft") && w != Minecraft && w != "mc" + Minecraft).ToList();
        return parts.Count == 0 || !parts.Exists(p => p.Any(char.IsDigit)) ? number : string.Join("-", parts);
    }

    /// <summary>What the game wrote in its own log the last time it started. Null when there's nothing to go by.</summary>
    public static GameInfo? FromLog(string gameFolder)
    {
        try
        {
            string text = UserRights.Run(() =>
            {
                using var file = new FileStream(Path.Combine(gameFolder, "logs", "latest.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var start = new byte[MostRead];
                return System.Text.Encoding.UTF8.GetString(start, 0, file.ReadAtLeast(start, start.Length, false));
            });
            return Read(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static GameInfo? Read(string log)
    {
        if (FabricLine().Match(log) is { Success: true } fabric)
        {
            return new GameInfo(fabric.Groups[1].Value, fabric.Groups[2].Value.ToLowerInvariant());
        }

        return ForgeLine().Match(log) is { Success: true } forge ? new GameInfo(forge.Groups[1].Value, log.Contains("--fml.neoForgeVersion", StringComparison.Ordinal) ? "neoforge" : "forge") : null;
    }
}
