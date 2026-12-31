using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Theseus.Core.Storage;

/// <summary>
/// The one secret that seals every saved table and locks the Quarantine. It's made on this PC, Windows protects it for this
/// PC only, and it's never shown or sent anywhere. The Windows part is adapted from Rempart's Dpapi.
/// </summary>
public sealed class MasterKey
{
    private const int Size = 32;

    private readonly byte[] _key;

    private MasterKey(byte[] key, string? problem)
    {
        _key = key;
        Problem = problem;
    }

    /// <summary>What went wrong while opening it, for the log. Null when nothing did.</summary>
    public string? Problem { get; }

    /// <summary>Opens the key in this folder, or makes a new one the first time.</summary>
    public static MasterKey Open(string dataFolder)
    {
        string path = Path.Combine(dataFolder, "key.bin");
        if (Read(path) is { } key)
        {
            if (Read(path + ".bak") is null)
            {
                Save(path + ".bak", key);
            }

            return new MasterKey(key, null);
        }

        if (Read(path + ".bak") is { } saved)
        {
            Save(path, saved);
            return new MasterKey(saved, "used the saved copy of the key");
        }

        bool lost = File.Exists(path) || File.Exists(path + ".bak");
        if (lost)
        {
            // Never write over it: a locked copy in Quarantine might still need the old one.
            string old = path + ".unreadable-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            File.Move(File.Exists(path) ? path : path + ".bak", old);
        }

        key = RandomNumberGenerator.GetBytes(Size);
        Save(path, key);
        Save(path + ".bak", key);
        return new MasterKey(key, lost ? "the key couldn't be read, so there's a new one" : null);
    }

    /// <summary>A separate key for each use, so none of them can stand in for another.</summary>
    public byte[] For(string use) => HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes("Theseus " + use));

    private static void Save(string path, byte[] key)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        file.Write(OperatingSystem.IsWindows() ? Transform(key, true) : key);
        file.Flush(flushToDisk: true);
    }

    private static byte[]? Read(string path)
    {
        try
        {
            byte[] data = File.ReadAllBytes(path);
            byte[] key = OperatingSystem.IsWindows() ? Transform(data, false) : data;
            return key.Length == Size ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return null;
        }
    }

    private static byte[] Transform(byte[] data, bool protect)
    {
        const int noQuestions = 0x1, thisPc = 0x4;
        IntPtr given = Marshal.AllocHGlobal(Math.Max(data.Length, 1));
        try
        {
            Marshal.Copy(data, 0, given, data.Length);
            var input = new Blob { Size = data.Length, Data = given };
            Blob output;
            if (!(protect ? CryptProtectData(ref input, "Theseus", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, noQuestions | thisPc, out output)
                          : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, noQuestions, out output)))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(given);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? about, IntPtr extra, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr about, IntPtr extra, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
