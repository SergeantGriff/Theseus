using System.IO.Compression;
using System.Security.Cryptography;
using Theseus.Core;
using Theseus.Setup.Engine;

namespace Theseus.Tests;

/// <summary>Stage 1: the package inside the installer.</summary>
internal static class InstallerTests
{
    public static void Run()
    {
        Checks.Section("The installer's package");
        string work = Directory.CreateTempSubdirectory("theseus-tests-").FullName;
        try
        {
            Checks.That("the version is a real one", Version.TryParse(Product.Version, out var v) && v > new Version(0, 0));

            // ---- the package inside the installer
            var files = new Dictionary<string, byte[]> { ["Theseus.exe"] = new byte[70000], ["sub/deep/data.txt"] = "hello"u8.ToArray(), ["empty.txt"] = [] };
            new Random(1).NextBytes(files["Theseus.exe"]);
            string Zip(string name, IEnumerable<KeyValuePair<string, byte[]>> content)
            {
                string path = Path.Combine(work, name);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var (entry, bytes) in content)
                {
                    using var to = zip.CreateEntry(entry).Open();
                    to.Write(bytes);
                }

                return path;
            }

            string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

            string good = Zip("good.zip", files);
            Checks.That("a good package is accepted", Payload.FromFile(good, Sha(good)).Verify());
            Checks.That("a package with no built-in fingerprint is refused", !Payload.FromFile(good, "").Verify());

            byte[] raw = File.ReadAllBytes(good);
            int missed = 0;
            for (int i = 0; i < 40; i++)
            {
                byte[] bad = (byte[])raw.Clone();
                bad[i * (raw.Length - 1) / 39] ^= 1;
                string path = Path.Combine(work, "bad.zip");
                File.WriteAllBytes(path, bad);
                missed += Payload.FromFile(path, Sha(good)).Verify() ? 1 : 0;
            }

            Checks.That("one changed bit is noticed, wherever it is (40 places)", missed == 0);

            string target = Path.Combine(work, "installed");
            long size = Payload.FromFile(good, Sha(good)).ExtractTo(target);
            Checks.That("every file is copied exactly, and nothing extra",
                size == files.Values.Sum(b => (long)b.Length)
                && Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length == files.Count
                && files.All(f => File.ReadAllBytes(Path.Combine(target, f.Key)).SequenceEqual(f.Value)));

            bool same = Payload.FromFile(good, Sha(good)).FirstWrong(target) is null;
            byte[] changed = File.ReadAllBytes(Path.Combine(target, "Theseus.exe"));
            changed[35000] ^= 1;
            File.WriteAllBytes(Path.Combine(target, "Theseus.exe"), changed);
            bool noticed = Payload.FromFile(good, Sha(good)).FirstWrong(target) == "Theseus.exe";
            File.Delete(Path.Combine(target, "Theseus.exe"));
            Checks.That("after copying, a changed or missing file is noticed", same && noticed && Payload.FromFile(good, Sha(good)).FirstWrong(target) == "Theseus.exe");

            string[] escapes = ["../evil.txt", "..\\evil.txt", "a/../../evil.txt", "/evil.txt", "\\evil.txt", "C:\\evil.txt", "C:evil.txt", "a.txt:hidden", "a/.."];
            foreach (string name in escapes)
            {
                string to = Path.Combine(work, "escape", "Theseus");
                string zip = Zip(Guid.NewGuid() + ".zip", new Dictionary<string, byte[]> { ["first.txt"] = [1], [name] = [1] });
                bool refused = Refused(() => Payload.FromFile(zip, Sha(zip)).ExtractTo(to));
                Checks.That($"a file named {name} can't leave the Theseus folder, and stops the copy before it starts",
                    refused && !Directory.Exists(Path.Combine(work, "escape")));
            }
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    private static bool Refused(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }
}
