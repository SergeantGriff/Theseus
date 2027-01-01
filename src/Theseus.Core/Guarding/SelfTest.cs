using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Core.Guarding;

/// <param name="Text">What was tried, in plain words.</param>
public sealed record TestStep(string Text, bool Worked);

/// <summary>
/// "Run test": a harmless fake mod goes through the scanner and into a locked copy, the same way a real bad one would. It only
/// has a text that names a browser's saved logins. It has no code that does anything, and it never comes near Minecraft.
/// </summary>
public static class SelfTest
{
    private const string Bait = @"\Microsoft\Edge\User Data\Default\Login Data";

    public static IReadOnlyList<TestStep> Run(string work, MasterKey key, IModReader reader, Action<string> log, CancellationToken stop)
    {
        var steps = new List<TestStep>();
        string folder = Path.Combine(work, "test-" + Guid.NewGuid().ToString("N")), mod = Path.Combine(folder, "Fake mod.jar");
        bool Step(string text, Func<bool> work)
        {
            bool worked;
            try
            {
                worked = work();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                worked = false;
                log($"the test stopped at “{text}”: {ex.Message}");
            }

            steps.Add(new TestStep(text, worked));
            return worked;
        }

        try
        {
            var record = new ScanRecord { Sha256 = "", Name = "Fake mod" };
            Directory.CreateDirectory(folder);
            _ = Step("Made a harmless fake mod", () =>
                {
                    File.WriteAllBytes(mod, Make());
                    return true;
                })
                && Step("The Theseus scanner read it", () =>
                {
                    using var copy = PrivateCopy.Take(mod, work, own: true);
                    record = new ScanRecord { Sha256 = copy.Print.Sha256, Name = "Fake mod" };
                    reader.Read(copy, record, stop);
                    return record.Read == ReadState.Read;
                })
                && Step("It was recognized as dangerous", () => Judge.Decide(record, new ScanSettings { UseVirusTotal = false, UseModrinth = false }).Outcome == Outcome.Quarantine)
                && Step("It was secured, and the secured copy can't run", () =>
                {
                    var box = new LockedBox(key);
                    string locked = Path.Combine(folder, "locked");
                    using (var file = ModFile.OpenOwn(mod))
                    {
                        box.Lock(file, new TestStep("", true), locked);
                    }

                    byte[] inside = File.ReadAllBytes(locked);
                    return box.Open<TestStep>(locked, null, out _) == record.Sha256 && inside.AsSpan().IndexOf("PK\u0003\u0004"u8) != 0;
                })
                && Step("The fake mod was deleted", () =>
                {
                    Directory.Delete(folder, true);
                    return !File.Exists(mod);
                });
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The work folder is emptied every time Theseus starts.
            }
        }

        return steps;
    }

    internal static byte[] Make()
    {
        var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] content)
            {
                using var to = zip.CreateEntry(name).Open();
                to.Write(content);
            }

            Add("fabric.mod.json", Encoding.UTF8.GetBytes("""{"schemaVersion":1,"id":"theseus_test","version":"1.0","name":"Theseus test, a harmless fake mod"}"""));
            Add("theseus/test/Fake.class", FakeClass());
        }

        return data.ToArray();
    }

    // A Java class without any method, and with one text.
    private static byte[] FakeClass()
    {
        var all = new MemoryStream();
        void Two(int n)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)n);
            all.Write(b);
        }

        void Text(string text)
        {
            byte[] utf = Encoding.UTF8.GetBytes(text);
            all.WriteByte(1);
            Two(utf.Length);
            all.Write(utf);
        }

        all.Write([0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 61]);
        Two(7); // six things follow
        Text("theseus/test/Fake");
        all.Write([7, 0, 1]);
        Text("java/lang/Object");
        all.Write([7, 0, 3]);
        Text(Bait);
        all.Write([8, 0, 5]);
        Two(0x21);
        Two(2);
        Two(4);
        Two(0);
        Two(0);
        Two(0);
        Two(0);
        return all.ToArray();
    }
}
