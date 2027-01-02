using System.Buffers.Binary;
using System.Text;

namespace Theseus.Opener;

/// <summary>What one piece of Java code contains: its texts, its name, and the other code it uses.</summary>
internal sealed class ClassFile
{
    public required string Name { get; init; }
    public required IReadOnlyList<string> Texts { get; init; }
    public required IReadOnlyList<string> UsedClasses { get; init; }

    /// <summary>Everything it calls, written as owner.name, such as java/lang/Runtime.exec.</summary>
    public required IReadOnlyList<string> Calls { get; init; }

    /// <summary>The same with what goes in and comes out, such as java/lang/Runtime.exec(Ljava/lang/String;)Ljava/lang/Process;</summary>
    public required IReadOnlyList<string> Uses { get; init; }

    public static bool LooksLikeOne(ReadOnlySpan<byte> start) => start.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(start) == 0xCAFEBABE;

    /// <summary>Null when it isn't valid. Java refuses those too, so they can't run.</summary>
    public static ClassFile? Read(ReadOnlySpan<byte> data)
    {
        try
        {
            return LooksLikeOne(data) ? Parse(data) : null;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static ClassFile? Parse(ReadOnlySpan<byte> data)
    {
        int count = U2(data, 8), at = 10;
        var kind = new byte[count];
        var a = new int[count];
        var b = new int[count];
        var text = new string?[count];
        for (int i = 1; i < count; i++)
        {
            kind[i] = data[at];
            switch (kind[i])
            {
                case 1: // text
                    int length = U2(data, at + 1);
                    text[i] = Letters(data.Slice(at + 3, length));
                    at += 3 + length;
                    break;
                case 3 or 4 or 9 or 10 or 11 or 12 or 17 or 18:
                    a[i] = U2(data, at + 1);
                    b[i] = U2(data, at + 3);
                    at += 5;
                    break;
                case 5 or 6: // these take two places in the list
                    at += 9;
                    i++;
                    break;
                case 7 or 8 or 16 or 19 or 20:
                    a[i] = U2(data, at + 1);
                    at += 3;
                    break;
                case 15:
                    at += 4;
                    break;
                default:
                    return null;
            }
        }

        string Text(int i) => i > 0 && i < count ? text[i] ?? "" : "";
        string Class(int i) => i > 0 && i < count && kind[i] == 7 ? Text(a[i]) : "";
        var texts = new HashSet<string>();
        var classes = new HashSet<string>();
        var calls = new HashSet<string>();
        var uses = new HashSet<string>();
        for (int i = 1; i < count; i++)
        {
            if (kind[i] == 8)
            {
                texts.Add(Text(a[i]));
            }
            else if (kind[i] == 7)
            {
                string used = Text(a[i]);
                classes.Add(used.StartsWith('[') ? used.TrimStart('[').TrimStart('L').TrimEnd(';') : used);
            }
            else if (kind[i] is 9 or 10 or 11 && b[i] < count && kind[b[i]] == 12)
            {
                string call = Class(a[i]) + "." + Text(a[b[i]]);
                calls.Add(call);
                uses.Add(call + Text(b[b[i]]));
            }
        }

        return new ClassFile { Name = Class(U2(data, at + 2)), Texts = [.. texts], UsedClasses = [.. classes], Calls = [.. calls], Uses = [.. uses] };
    }

    // Java writes two kinds of letters in its own way: an empty one, and ones like emoji as two halves.
    private static string Letters(ReadOnlySpan<byte> data)
    {
        if (data.IndexOfAny((byte)0xC0, (byte)0xED) < 0)
        {
            return Encoding.UTF8.GetString(data);
        }

        var letters = new StringBuilder(data.Length);
        for (int i = 0; i < data.Length;)
        {
            int size = data[i] < 0x80 ? 1 : data[i] < 0xE0 ? 2 : 3;
            if (i + size > data.Length)
            {
                break;
            }

            letters.Append((char)(size == 1 ? data[i] : size == 2 ? ((data[i] & 0x1F) << 6) | (data[i + 1] & 0x3F) : ((data[i] & 0xF) << 12) | ((data[i + 1] & 0x3F) << 6) | (data[i + 2] & 0x3F)));
            i += size;
        }

        return letters.ToString();
    }

    private static int U2(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
}
