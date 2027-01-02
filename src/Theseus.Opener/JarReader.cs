using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Theseus.Opener;

/// <summary>
/// Reads the list of files in a .jar, and the files themselves. A .jar can be built with two lists, one for a scanner and one
/// for Java, which looks for its list in another way. So this only accepts the one layout that every reader understands the
/// same way, and says so when a file has another one.
/// </summary>
internal sealed class JarReader
{
    /// <param name="Packed">How many bytes it takes in the .jar.</param>
    /// <param name="Size">What the list says it unpacks to. It can be a lie.</param>
    public sealed record Entry(string Name, int Method, bool Locked, long Packed, long Size, long At);

    public const string TwoWays = "its list of files can be read in more than one way";

    private const int EndSize = 22, LocatorSize = 20, End64Size = 56, MostComment = 65535;
    private const uint ListMark = 0x02014b50, FileMark = 0x04034b50, LocatorMark = 0x07064b50, End64Mark = 0x06064b50;

    private readonly Stream _file;

    private JarReader(Stream file) => _file = file;

    public List<Entry> Entries { get; } = [];

    /// <summary>Why this file can't be trusted, although its list could be read.</summary>
    public string? Problem { get; private set; }

    /// <exception cref="InvalidDataException">It isn't a .jar, or a damaged one.</exception>
    public static JarReader Open(Stream file, int mostEntries)
    {
        var jar = new JarReader(file);
        jar.ReadList(mostEntries);
        return jar;
    }

    private static InvalidDataException Damaged() => new("it's damaged");

    private byte[] Read(long at, long size)
    {
        if (at < 0 || size < 0 || size > 256 << 20 || at > _file.Length - size)
        {
            throw Damaged();
        }

        var data = new byte[size];
        _file.Position = at;
        _file.ReadExactly(data);
        return data;
    }

    private static ushort U2(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    private static uint U4(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    private static long U8(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt64LittleEndian(data[at..]);

    private void ReadList(int mostEntries)
    {
        long length = _file.Length;
        int room = (int)Math.Min(length, EndSize + MostComment);
        byte[] tail = Read(length - room, room);
        int at = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (at < 0 || at + EndSize > tail.Length)
        {
            throw Damaged();
        }

        // The end has to be the very end, and nothing in its comment may look like another one.
        long end = length - room + at;
        bool same = at + EndSize + U2(tail, at + 20) == tail.Length;
        long count = U2(tail, at + 10), size = U4(tail, at + 12), start = U4(tail, at + 16);
        same &= U4(tail, at + 4) == 0 && U2(tail, at + 8) == count; // it's all in one file

        // A second end, for very big files. Java always looks for it, others only when the first one asks for it.
        if (end >= LocatorSize && Read(end - LocatorSize, LocatorSize) is var locator && U4(locator, 0) == LocatorMark)
        {
            long there = end - LocatorSize - End64Size;
            if (there < 0 || U8(locator, 8) != there || Read(there, End64Size) is not { } big || U4(big, 0) != End64Mark || U8(big, 4) != End64Size - 12)
            {
                Problem = TwoWays;
                return;
            }

            same &= (count is 0xFFFF || count == U8(big, 32)) && (size is 0xFFFFFFFF || size == U8(big, 40)) && (start is 0xFFFFFFFF || start == U8(big, 48)) && U8(big, 24) == U8(big, 32);
            (count, size, start, end) = (U8(big, 32), U8(big, 40), U8(big, 48), there);
        }

        // Java counts back from the end, others go to the place that's written down.
        if (!same || size < 0 || start < 0 || start != end - size)
        {
            Problem = TwoWays;
            if (size < 0 || start < 0 || start > end || size > end - start)
            {
                return;
            }
        }

        byte[] list = Read(start, Math.Min(size, end - start));
        int place = 0;
        while (place < list.Length)
        {
            if (Entries.Count >= mostEntries)
            {
                Problem ??= "it holds too many files";
                return;
            }

            if (place + 46 > list.Length || U4(list, place) != ListMark)
            {
                Problem ??= TwoWays;
                return;
            }

            int name = U2(list, place + 28), extra = U2(list, place + 30), comment = U2(list, place + 32), flags = U2(list, place + 8);
            if (place + 46 + name + extra + comment > list.Length)
            {
                Problem ??= TwoWays;
                return;
            }

            long packed = U4(list, place + 20), unpacked = U4(list, place + 24), file = U4(list, place + 42);
            if (!Big(list.AsSpan(place + 46 + name, extra), ref unpacked, ref packed, ref file))
            {
                Problem ??= "part of it is damaged or locked";
            }

            Entries.Add(new Entry(Encoding.UTF8.GetString(list, place + 46, name), U2(list, place + 10), (flags & 1) != 0, packed, unpacked, file));
            place += 46 + name + extra + comment;
        }

        // With something in front of the first file, Java still finds its way, but not every reader sees a .jar.
        if (Entries.Count != count || (Entries.Count > 0 && U4(Read(0, 4), 0) != FileMark))
        {
            Problem ??= TwoWays;
        }
    }

    /// <summary>
    /// Whether Java could open this as a .jar, whatever it starts with. Java only looks at the end, so a picture or a text can
    /// be a .jar too.
    /// </summary>
    public static bool IsHidden(ReadOnlySpan<byte> data)
    {
        int first = Math.Max(0, data.Length - EndSize - MostComment);
        for (int at = data.Length - EndSize; at >= first; at--)
        {
            at = data[first..(at + 4)].LastIndexOf("PK\u0005\u0006"u8) is >= 0 and int found ? first + found : -1;
            if (at < 0)
            {
                return false;
            }

            uint size = U4(data, at + 12);
            if (at + EndSize + U2(data, at + 20) == data.Length || (size > 0 && size <= at && U4(data, at - (int)size) == ListMark))
            {
                return true;
            }
        }

        return false;
    }

    // Numbers that don't fit are in a field of their own, always in this order.
    private static bool Big(ReadOnlySpan<byte> extra, ref long size, ref long packed, ref long at)
    {
        if (size != uint.MaxValue && packed != uint.MaxValue && at != uint.MaxValue)
        {
            return true;
        }

        while (extra.Length >= 4)
        {
            int kind = U2(extra, 0), length = U2(extra, 2);
            if (length > extra.Length - 4)
            {
                return false;
            }

            if (kind == 1)
            {
                var numbers = extra.Slice(4, length);
                return Next(ref numbers, ref size) && Next(ref numbers, ref packed) && Next(ref numbers, ref at);
            }

            extra = extra[(4 + length)..];
        }

        return false;

        static bool Next(ref ReadOnlySpan<byte> numbers, ref long value)
        {
            if (value != uint.MaxValue)
            {
                return true;
            }

            if (numbers.Length < 8)
            {
                return false;
            }

            value = U8(numbers, 0);
            numbers = numbers[8..];
            return value >= 0;
        }
    }

    /// <summary>What really comes out of a file, whatever size the list promises.</summary>
    /// <exception cref="InvalidDataException">It's damaged, or Java couldn't read it either.</exception>
    public Stream Open(Entry entry)
    {
        byte[] head = Read(entry.At, 30);
        if (entry.Locked || U4(head, 0) != FileMark)
        {
            throw Damaged();
        }

        long start = entry.At + 30 + U2(head, 26) + U2(head, 28);
        if (entry.Packed < 0 || start > _file.Length - entry.Packed)
        {
            throw Damaged();
        }

        var packed = new Slice(_file, start, entry.Packed);
        return entry.Method switch { 0 => packed, 8 => new DeflateStream(packed, CompressionMode.Decompress), _ => throw Damaged() };
    }

    /// <summary>A part of the .jar.</summary>
    private sealed class Slice(Stream file, long start, long size) : Stream
    {
        private long _done;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => size;
        public override long Position { get => _done; set => throw new NotSupportedException(); }

        public override int Read(Span<byte> to)
        {
            int most = (int)Math.Min(to.Length, size - _done);
            if (most <= 0)
            {
                return 0;
            }

            file.Position = start + _done; // several parts take turns with one file
            int got = file.Read(to[..most]);
            _done += got;
            return got;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
