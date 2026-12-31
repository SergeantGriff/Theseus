using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Theseus.Core.Storage;

namespace Theseus.Core.Guarding;

/// <summary>
/// The locked copies in Quarantine. AES-256 makes the mod unreadable, so it can't run and no antivirus reacts to it. A
/// separate seal over all of it shows any change. The note about the mod is locked up with it.
/// </summary>
/// <remarks>Layout: 8 letters, a random start of 16 bytes, the locked part, and the seal of 32 bytes.</remarks>
internal sealed class LockedBox(MasterKey key)
{
    private const int Start = 16, Seal = 32, Part = 1 << 20;
    private static readonly byte[] Mark = "THESEUSQ"u8.ToArray();

    private readonly byte[] _lock = key.For("quarantine lock"), _seal = key.For("quarantine seal");

    /// <summary>Locks a file up and returns the fingerprint of exactly what went in.</summary>
    public string Lock(ModFile from, object note, string path)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var seal = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _seal);
        using var aes = Aes.Create();
        aes.Key = _lock;
        aes.GenerateIV();
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        void Write(ReadOnlySpan<byte> data)
        {
            seal.AppendData(data);
            file.Write(data);
        }

        Write(Mark);
        Write(aes.IV);
        using (var sealing = new Tap(Write))
        using (var locking = new CryptoStream(sealing, aes.CreateEncryptor(), CryptoStreamMode.Write))
        {
            byte[] about = JsonSerializer.SerializeToUtf8Bytes(note);
            Span<byte> size = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(size, about.Length);
            locking.Write(size);
            locking.Write(about);
            from.ReadAll(part =>
            {
                hash.AppendData(part);
                locking.Write(part);
            });
        }

        file.Write(seal.GetHashAndReset());
        file.Flush(flushToDisk: true);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Opens a locked copy again. Returns the fingerprint of the mod inside.</summary>
    /// <param name="path">The locked copy.</param>
    /// <param name="to">Gets the mod, piece by piece. Null only checks it.</param>
    /// <param name="note">The note that was locked up with it.</param>
    public string Open<T>(string path, Action<ReadOnlySpan<byte>>? to, out T note)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Part);
        long inside = file.Length - Mark.Length - Start - Seal;
        if (inside < 16)
        {
            throw new InvalidDataException("the locked copy is too short");
        }

        // The seal first. Nothing is unlocked from a copy that was changed.
        var part = new byte[Part];
        using (var seal = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _seal))
        {
            for (long left = file.Length - Seal; left > 0;)
            {
                int n = file.ReadAtLeast(part.AsSpan(0, (int)Math.Min(left, Part)), 1);
                seal.AppendData(part, 0, n);
                left -= n;
            }

            var saved = new byte[Seal];
            file.ReadExactly(saved);
            if (!CryptographicOperations.FixedTimeEquals(saved, seal.GetHashAndReset()))
            {
                throw new InvalidDataException("the locked copy was changed or damaged");
            }
        }

        file.Position = 0;
        var mark = new byte[Mark.Length];
        var start = new byte[Start];
        file.ReadExactly(mark);
        file.ReadExactly(start);
        if (!mark.AsSpan().SequenceEqual(Mark))
        {
            throw new InvalidDataException("it isn't a locked copy");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var aes = Aes.Create();
        aes.Key = _lock;
        aes.IV = start;
        using var opening = new CryptoStream(new Slice(file, inside), aes.CreateDecryptor(), CryptoStreamMode.Read);
        opening.ReadExactly(part.AsSpan(0, 4));
        int length = BinaryPrimitives.ReadInt32LittleEndian(part);
        if (length is < 0 or > Part)
        {
            throw new InvalidDataException("the locked copy makes no sense");
        }

        opening.ReadExactly(part.AsSpan(0, length));
        note = JsonSerializer.Deserialize<T>(part.AsSpan(0, length)) ?? throw new InvalidDataException("the locked copy has no note");
        int read;
        while ((read = opening.Read(part, 0, part.Length)) > 0)
        {
            hash.AppendData(part, 0, read);
            to?.Invoke(part.AsSpan(0, read));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private abstract class OneWay : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private delegate void Taker(ReadOnlySpan<byte> data);

    /// <summary>Hands on whatever is written to it.</summary>
    private sealed class Tap(Taker to) : OneWay
    {
        public override bool CanWrite => true;
        public override void Write(byte[] buffer, int offset, int count) => to(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer) => to(buffer);
    }

    /// <summary>The next so many bytes of a file.</summary>
    private sealed class Slice(Stream from, long left) : OneWay
    {
        private long _left = left;

        public override bool CanRead => true;

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = from.Read(buffer, offset, (int)Math.Min(count, _left));
            _left -= n;
            return n;
        }
    }
}
