using System.Security.Cryptography;
using Theseus.Core.Windows;

namespace Theseus.Core.Scanning;

/// <summary>The fingerprints of one file. None of them can be turned back into the file.</summary>
public sealed record Fingerprint(string Sha256, string Sha512, uint CurseForge, long Size)
{
    /// <summary>Copies a file and takes the fingerprints of exactly what was copied, in one go.</summary>
    /// <param name="own">It's in Theseus's own folder, which the user can't read.</param>
    public static Fingerprint CopyAndTake(string from, string to, bool own = false)
    {
        using var a = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var b = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        long size = 0, kept = 0;
        using (var input = own ? Open(from) : UserRights.Run(() => Open(from)))
        using (var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var part = new byte[1 << 20];
            int n;
            while ((n = input.Read(part, 0, part.Length)) > 0)
            {
                a.AppendData(part, 0, n);
                b.AppendData(part, 0, n);
                output.Write(part, 0, n);
                size += n;
                kept += CountKept(part.AsSpan(0, n));
            }
        }

        return new Fingerprint(Convert.ToHexStringLower(a.GetHashAndReset()), Convert.ToHexStringLower(b.GetHashAndReset()), Murmur(to, (uint)kept), size);
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);

    public static string Sha256Of(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    // CurseForge leaves out tabs, line ends and spaces, then uses MurmurHash2 with seed 1.
    private static bool Skipped(byte b) => b is 9 or 10 or 13 or 32;

    private static int CountKept(ReadOnlySpan<byte> data)
    {
        int n = 0;
        foreach (byte b in data)
        {
            if (!Skipped(b))
            {
                n++;
            }
        }

        return n;
    }

    internal static uint Murmur(string path, uint length)
    {
        const uint M = 0x5bd1e995;
        uint h = 1 ^ length, k = 0;
        int have = 0;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var part = new byte[1 << 20];
        int n;
        while ((n = file.Read(part, 0, part.Length)) > 0)
        {
            foreach (byte b in part.AsSpan(0, n))
            {
                if (Skipped(b))
                {
                    continue;
                }

                k |= (uint)b << (8 * have);
                if (++have == 4)
                {
                    k *= M;
                    k ^= k >> 24;
                    k *= M;
                    h = (h * M) ^ k;
                    k = 0;
                    have = 0;
                }
            }
        }

        if (have > 0)
        {
            h = (h ^ k) * M;
        }

        h ^= h >> 13;
        h *= M;
        return h ^ (h >> 15);
    }
}
