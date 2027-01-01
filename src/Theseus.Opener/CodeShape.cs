using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Theseus.Opener;

/// <summary>
/// The shape of Java code: which instructions it has in which order, without any names. Mod DNA compares these. Ported from the
/// project's own research script (dna.py) by Grok 4.7, and checked against that script on real mods.
/// </summary>
internal static class CodeShape
{
    /// <summary>Methods shorter than this say too little.</summary>
    public const int ShortestMethod = 25;

    /// <summary>Java itself refuses longer methods.</summary>
    private const int LongestMethod = 65535;

    /// <summary>Real names are far shorter. Longer ones are only there to use up memory.</summary>
    private const int LongestName = 400;

    private enum SlotKind : byte { Empty, Text, One, Two }

    private struct Slot
    {
        public SlotKind Kind;
        public ushort A, B;
        public string? Text;
    }

    private static readonly byte[] Lengths = BuildLengths();
    private static readonly string[] Api = ["java/", "javax/", "com/sun/", "sun/", "org/lwjgl"];

    /// <summary>
    /// One number for each method that's long enough. The same code gives the same numbers, whatever its names are. A damaged
    /// file gives what was found before the damage.
    /// </summary>
    public static IReadOnlyList<ulong> Of(ReadOnlySpan<byte> data)
    {
        var found = new List<ulong>();
        if (!ClassFile.LooksLikeOne(data) || !TryReadPool(data, out var pool, out long pos))
        {
            return found;
        }

        pos += 6; // its access, its own name and the class it's based on
        if (!TryU16(data, pos, out int interfaces) || !TryU16(data, pos += 2 + (2L * interfaces), out int fields))
        {
            return found;
        }

        pos += 2;
        for (int i = 0; i < fields; i++)
        {
            pos += 6;
            if (!TryAttributes(data, pool, ref pos, out _, out _))
            {
                return found;
            }
        }

        if (!TryU16(data, pos, out int methods))
        {
            return found;
        }

        pos += 2;
        for (int i = 0; i < methods; i++)
        {
            pos += 6;
            if (!TryAttributes(data, pool, ref pos, out long start, out long length))
            {
                return found;
            }

            if (start > 0)
            {
                if (!TryWalk(data, pool, start, length, out ulong? shape))
                {
                    return found;
                }

                if (shape is { } number)
                {
                    found.Add(number);
                }
            }
        }

        return found;
    }

    private static byte[] BuildLengths()
    {
        var length = new byte[256];
        Array.Fill(length, (byte)1);
        foreach (byte op in new byte[] { 0x10, 0x12, 0x15, 0x16, 0x17, 0x18, 0x19, 0x36, 0x37, 0x38, 0x39, 0x3A, 0xA9, 0xBC })
        {
            length[op] = 2;
        }

        foreach (byte op in new byte[] { 0x11, 0x13, 0x14, 0x84, 0xBB, 0xBD, 0xC0, 0xC1, 0xC6, 0xC7 })
        {
            length[op] = 3;
        }

        length.AsSpan(0x99..0xA9).Fill(3);
        length.AsSpan(0xB2..0xB9).Fill(3);
        length[0xC5] = 4;
        length[0xB9] = length[0xBA] = length[0xC8] = length[0xC9] = 5;
        return length;
    }

    private static bool TryReadPool(ReadOnlySpan<byte> data, out Slot[] pool, out long pos)
    {
        pool = [];
        pos = 10;
        if (!TryU16(data, 8, out int count))
        {
            return false;
        }

        pool = new Slot[count];
        for (int i = 1; i < count; i++)
        {
            if (pos >= data.Length)
            {
                return false;
            }

            switch (data[(int)pos])
            {
                case 1:
                    if (!TryU16(data, pos + 1, out int length) || pos + 3 + length > data.Length)
                    {
                        return false;
                    }

                    pool[i] = new Slot { Kind = SlotKind.Text, Text = length > LongestName ? "" : Encoding.UTF8.GetString(data.Slice((int)pos + 3, length)) };
                    pos += 3 + length;
                    break;
                case 3 or 4 or 9 or 10 or 11 or 12 or 17 or 18:
                    if (!TryU16(data, pos + 1, out int a) || !TryU16(data, pos + 3, out int b))
                    {
                        return false;
                    }

                    pool[i] = new Slot { Kind = SlotKind.Two, A = (ushort)a, B = (ushort)b };
                    pos += 5;
                    break;
                case 5 or 6: // these take two places in the list
                    pos += 9;
                    i++;
                    break;
                case 7 or 8 or 16 or 19 or 20:
                    if (!TryU16(data, pos + 1, out int to))
                    {
                        return false;
                    }

                    pool[i] = new Slot { Kind = SlotKind.One, A = (ushort)to };
                    pos += 3;
                    break;
                case 15:
                    pos += 4;
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    // Start is 0 when there's no code.
    private static bool TryAttributes(ReadOnlySpan<byte> data, Slot[] pool, ref long pos, out long start, out long length)
    {
        start = length = 0;
        if (!TryU16(data, pos, out int count))
        {
            return false;
        }

        pos += 2;
        for (int i = 0; i < count; i++)
        {
            if (!TryU16(data, pos, out int name) || name >= pool.Length || !TryU32(data, pos + 2, out uint size))
            {
                return false;
            }

            long inside = pos + 6;
            if (pool[name].Text == "Code")
            {
                if (!TryU32(data, inside + 4, out uint code) || code > LongestMethod || 8 + (long)code > size)
                {
                    return false; // code that runs past its own place could be read over and over
                }

                (start, length) = (inside + 8, code);
            }

            pos = inside + size;
        }

        return true;
    }

    // Null when the method is too short. False when it's damaged.
    private static bool TryWalk(ReadOnlySpan<byte> data, Slot[] pool, long start, long length, out ulong? shape)
    {
        shape = null;
        long end = start + length, x = start;
        var words = new StringBuilder();
        int count = 0;
        while (x < end)
        {
            if (x >= data.Length)
            {
                return false;
            }

            byte op = data[(int)x];
            long next, table = x + 1 + ((4 - ((x + 1 - start) % 4)) % 4); // where a switch has its numbers
            if (op == 0xAA)
            {
                if (!TryI32(data, table + 4, out int low) || !TryI32(data, table + 8, out int high))
                {
                    return false;
                }

                next = table + 12 + (4L * ((long)high - low + 1));
            }
            else if (op == 0xAB)
            {
                if (!TryI32(data, table + 4, out int pairs))
                {
                    return false;
                }

                next = table + 8 + (8L * pairs);
            }
            else if (op == 0xC4)
            {
                if (x + 1 >= data.Length)
                {
                    return false;
                }

                next = x + (data[(int)x + 1] == 0x84 ? 6 : 4);
            }
            else
            {
                next = x + Lengths[op];
            }

            if (next <= x)
            {
                return false; // it would go on forever
            }

            if (op is not (>= 0x15 and <= 0x2D or >= 0x36 and <= 0x4E)) // moving local variables around changes too easily
            {
                words.Append(count++ == 0 ? "" : " ").Append(CultureInfo.InvariantCulture, $"{op}");
                if (op is >= 0xB2 and <= 0xB9)
                {
                    if (!TryU16(data, x + 1, out int used) || used >= pool.Length)
                    {
                        return false;
                    }

                    words.Append(Name(pool, used));
                }
            }

            x = next;
        }

        if (count >= ShortestMethod)
        {
#pragma warning disable CA5351 // only a short name for a shape, and nothing that has to be safe
            shape = BinaryPrimitives.ReadUInt64BigEndian(MD5.HashData(Encoding.UTF8.GetBytes(words.ToString())));
#pragma warning restore CA5351
        }

        return true;
    }

    // Java's own names can't be changed by whoever hides a mod, so they count. Everything else doesn't.
    private static string Name(Slot[] pool, int used)
    {
        Slot At(int i) => i < pool.Length ? pool[i] : default;
        var member = At(used);
        if (member.Kind is SlotKind.Empty or SlotKind.Text || At(member.A) is not { Kind: SlotKind.One or SlotKind.Two } owner || At(owner.A).Text is not { } name
            || !Api.Any(a => name.StartsWith(a, StringComparison.Ordinal)) || member.Kind != SlotKind.Two || At(member.B) is not { Kind: SlotKind.One or SlotKind.Two } what || At(what.A).Text is not { } called)
        {
            return "";
        }

        return name + "." + called;
    }

    private static bool TryU16(ReadOnlySpan<byte> data, long at, out int value)
    {
        bool there = at >= 0 && at + 2 <= data.Length;
        value = there ? BinaryPrimitives.ReadUInt16BigEndian(data[(int)at..]) : 0;
        return there;
    }

    private static bool TryU32(ReadOnlySpan<byte> data, long at, out uint value)
    {
        bool there = at >= 0 && at + 4 <= data.Length;
        value = there ? BinaryPrimitives.ReadUInt32BigEndian(data[(int)at..]) : 0;
        return there;
    }

    private static bool TryI32(ReadOnlySpan<byte> data, long at, out int value)
    {
        bool there = TryU32(data, at, out uint read);
        value = unchecked((int)read);
        return there;
    }
}
