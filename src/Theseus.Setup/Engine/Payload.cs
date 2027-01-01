// Adapted from Rempart (GPL v3), commit de787ed, src/Rempart.Setup/Engine/Payload.cs.
// Changed: English, Theseus names, every path is checked before the first file is written, and the path checks also
// work outside Windows so their tests can run anywhere.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace Theseus.Setup.Engine;

/// <summary>
/// The program files, packed inside the installer. Their fingerprint is built into the installer and is compared before
/// anything is copied, so a damaged installer changes nothing.
/// </summary>
internal sealed class Payload
{
    public const string ResourceName = "payload.zip";

    private readonly Func<Stream> _open;
    private readonly string _expectedSha256;

    private Payload(Func<Stream> open, string expectedSha256)
    {
        _open = open;
        _expectedSha256 = expectedSha256.Trim().ToLowerInvariant();
    }

    /// <summary>The package inside this installer, or null for the copy that only uninstalls.</summary>
    public static Payload? OpenEmbedded()
    {
        var assembly = Assembly.GetExecutingAssembly();
        if (assembly.GetManifestResourceInfo(ResourceName) is null)
        {
            return null;
        }

        string sha = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "PayloadSha256")?.Value ?? "";
        return new Payload(() => assembly.GetManifestResourceStream(ResourceName)!, sha);
    }

    public static Payload FromFile(string zipPath, string expectedSha256) =>
        new(() => File.OpenRead(zipPath), expectedSha256);

    /// <summary>True only when the package is exactly the one this installer was built with.</summary>
    public bool Verify()
    {
        if (_expectedSha256.Length != 64)
        {
            return false;
        }

        using var stream = _open();
        using var sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(stream).Select(b => b.ToString("x2"))) == _expectedSha256;
    }

    /// <summary>Copies every file into <paramref name="targetDir"/>, and never anywhere else. Returns the total size.</summary>
    public long ExtractTo(string targetDir)
    {
        string root = Path.GetFullPath(targetDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        using var stream = _open();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
        foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith("/", StringComparison.Ordinal)))
        {
            string destination = SafeCombine(root, entry.FullName)
                ?? throw new InvalidDataException("A file in the package points outside the Theseus folder: " + entry.FullName);
            plan.Add(new KeyValuePair<ZipArchiveEntry, string>(entry, destination));
        }

        long size = 0;
        Directory.CreateDirectory(root);
        foreach (var file in plan)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file.Value)!);
            using var input = file.Key.Open();
            using var output = new FileStream(file.Value, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            size += output.Length;
        }

        return size;
    }

    /// <summary>Reads every copied file back and compares it with the package. Returns the first one that isn't right.</summary>
    public string? FirstWrong(string targetDir)
    {
        string root = Path.GetFullPath(targetDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        using var stream = _open();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var sha = SHA256.Create();
        foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith("/", StringComparison.Ordinal)))
        {
            string? path = SafeCombine(root, entry.FullName);
            if (path is null || !File.Exists(path))
            {
                return entry.FullName;
            }

            byte[] want, have;
            using (var packed = entry.Open())
            {
                want = sha.ComputeHash(packed);
            }

            using (var copied = File.OpenRead(path))
            {
                have = sha.ComputeHash(copied);
            }

            if (!want.SequenceEqual(have))
            {
                return entry.FullName;
            }
        }

        return null;
    }

    /// <summary>The full path under <paramref name="root"/>, or null if it would end up anywhere else.</summary>
    internal static string? SafeCombine(string root, string name)
    {
        string relative = name.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (relative.Length == 0 || relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative))
        {
            return null;
        }

        string full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length ? full : null;
    }
}
