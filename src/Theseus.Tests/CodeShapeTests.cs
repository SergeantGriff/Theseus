using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Theseus.Opener;

namespace Theseus.Tests;

/// <summary>Mod DNA's code shapes, on Java classes made here. The cases were written by Grok 4.7.</summary>
internal static class CodeShapeTests
{
    public static void Run()
    {
        Checks.Section("The shape of code");
        ulong plain = One(Class("com/mod/Plain", new byte[25]));
        var renamed = new ClassMaker("org/newname/Renamed");
        renamed.Text("other unused words");
        renamed.Long();
        Checks.That("a mod that was renamed is still recognized", plain != 0 && One(renamed.Build([0x15, 7, .. new byte[25]])) == plain && One(Class("a/B", [0x15, 1, .. new byte[25]])) == plain);

        ulong max = Uses(0xB8, "java/lang/Math", "max"), own = Uses(0xB8, "com/mod/Own", "alpha");
        Checks.That("Java's own names count", max != 0 && new[] { max, Uses(0xB8, "java/lang/Math", "min"), Uses(0xB8, "java/lang/StrictMath", "max"), Uses(0xB2, "java/lang/System", "out"), Uses(0xB2, "java/lang/System", "err") }.Distinct().Count() == 5);
        Checks.That("and the mod's own names don't", own != 0 && Uses(0xB8, "com/mod/Own", "beta") == own && Uses(0xB8, "com/mod/Other", "alpha") == own);
        Checks.That("a long in the list of names doesn't shift anything", Uses(0xB8, "java/lang/Math", "max", withLong: true) == max);

        byte[] changed = new byte[25];
        changed[12] = 4;
        Checks.That("a changed instruction gives another number", One(Class("a/B", changed)) is not 0 and var other && other != plain);
        Checks.That("24 instructions are too few, and 25 are enough", CodeShape.Of(Class("a/B", new byte[24])).Count == 0 && CodeShape.Of(Class("a/B", new byte[24], new byte[25])) is [var second] && second == plain);
        Checks.That("loads and stores of local variables don't count", CodeShape.Of(Class("a/B", Locals(24))).Count == 0 && One(Class("a/B", Locals(25))) == plain);

        var shapes = new[] { true, false }.Select(table => Enumerable.Range(0, 4).Select(align => (Same: One(Class("a/B", Switch(align, table, 3))), Changed: One(Class("a/B", Switch(align, table, 4))))).ToList()).ToList();
        Checks.That("both kinds of switch are skipped, wherever they start", shapes.All(s => s.All(x => x.Same != 0 && x.Same == s[0].Same && x.Changed != x.Same)) && shapes[0][0].Same != shapes[1][0].Same);
        ulong Wide(byte a, byte b, byte after) => One(Class("a/B", [.. new byte[12], 0xC4, 0x84, 0, 1, a, b, after, .. new byte[12]]));
        Checks.That("the longest way to add to a variable is 6 bytes", Wide(3, 1, 0) == Wide(4, 9, 0) && Wide(0, 0, 3) != Wide(0, 0, 4));

        var rich = new ClassMaker("com/mod/Rich");
        rich.Text("keep");
        rich.Long();
        int call = rich.Use(10, "java/lang/Math", "max");
        byte[] valid = rich.Build([.. new byte[24], 0xB8, (byte)(call >> 8), (byte)call], Switch(2, true, 3));
        byte[] Patched(bool code)
        {
            byte[] file = Class("a/B", new byte[25]);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(file.Length - 2 - 4 - 25 - (code ? 4 : 12)), uint.MaxValue);
            return file;
        }

        var clock = Stopwatch.StartNew();
        string threw = "";
        try
        {
            for (int length = 0; length <= valid.Length; length++)
            {
                CodeShape.Of(valid.AsSpan(0, length));
            }

            var random = new Random(7);
            for (int i = 0; i < 20_000; i++)
            {
                byte[] damaged = [.. valid];
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
                CodeShape.Of(damaged);
            }

            foreach (byte[] trap in new[] { Class("a/B", [0xAA, 0, 0, 0, .. Int(0), .. Int(int.MinValue), .. Int(int.MaxValue)]), Class("a/B", [0xAA, 0, 0, 0, .. Int(0), .. Int(5), .. Int(2)]), Class("a/B", [0xAB, 0, 0, 0, .. Int(0), .. Int(-1)]), Patched(true) })
            {
                threw += CodeShape.Of(trap).Count == 0 ? "" : "a trap gave a shape ";
            }

            CodeShape.Of(Patched(false)); // what came before the damage still counts
        }
        catch (Exception ex)
        {
            threw = ex.Message;
        }

        Checks.That("damaged files and traps never crash it or make it hang", threw.Length == 0 && clock.Elapsed < TimeSpan.FromSeconds(20), threw + clock.Elapsed);

        // Long names in many instructions would fill the memory.
        var heavy = new ClassMaker("a/B");
        int big = heavy.Use(10, "java/" + new string('x', 60000), "y");
        byte[] calls = [.. Enumerable.Repeat(new byte[] { 0xB8, (byte)(big >> 8), (byte)big }, 20000).SelectMany(c => c)];
        long before = GC.GetAllocatedBytesForCurrentThread();
        CodeShape.Of(heavy.Build(calls));
        Checks.That("names that are only there to fill the memory don't", GC.GetAllocatedBytesForCurrentThread() - before < 20 << 20);
    }

    private static ulong One(byte[] file) => CodeShape.Of(file) is [var one] ? one : 0;

    private static byte[] Class(string name, params byte[][] methods) => new ClassMaker(name).Build(methods);

    private static ulong Uses(byte instruction, string owner, string name, bool withLong = false)
    {
        var made = new ClassMaker("com/mod/Uses");
        if (withLong)
        {
            made.Long();
        }

        int index = made.Use((byte)(instruction == 0xB8 ? 10 : 9), owner, name);
        return One(made.Build([.. new byte[24], instruction, (byte)(index >> 8), (byte)index]));
    }

    private static byte[] Locals(int others) => [.. Enumerable.Repeat<byte[]>([0, 0x15, 9, 0x3A, 9, .. Enumerable.Range(0x1A, 20).Select(o => (byte)o), .. Enumerable.Range(0x3B, 20).Select(o => (byte)o)], others).SelectMany(x => x)];

    private static byte[] Switch(int align, bool table, byte after)
    {
        byte[] numbers = table ? [.. Int(0), .. Int(0), .. Int(1), .. Int(4), .. Int(8)] : [.. Int(0), .. Int(1), .. Int(7), .. Int(12)];
        return [.. Enumerable.Repeat((byte)0x1A, align), (byte)(table ? 0xAA : 0xAB), .. Enumerable.Repeat((byte)0xFF, 3 - align), .. numbers, after, .. new byte[24]];
    }

    private static byte[] Int(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }
}

/// <summary>Makes a small, valid Java class.</summary>
internal sealed class ClassMaker
{
    private readonly List<byte> _names = [];
    private readonly int _this, _base, _code, _method, _kind;
    private int _count = 1;

    public ClassMaker(string name)
    {
        (_this, _base) = (Class(name), Class("java/lang/Object"));
        (_code, _method, _kind) = (Word("Code"), Word("m"), Word("()V"));
    }

    private static byte[] U2(int value) => [(byte)(value >> 8), (byte)value];

    private static byte[] U4(int value) => [.. U2(value >> 16), .. U2(value)];

    private int Add(byte[] entry, int places = 1)
    {
        _names.AddRange(entry);
        _count += places;
        return _count - places;
    }

    private int Word(string text)
    {
        byte[] letters = Encoding.UTF8.GetBytes(text);
        return Add([1, .. U2(letters.Length), .. letters]);
    }

    private int Class(string name) => Add([7, .. U2(Word(name))]);

    public int Text(string text) => Add([8, .. U2(Word(text))]);

    public int Long() => Add([5, 0, 0, 0, 0, 0, 0, 0, 1], 2);

    /// <param name="kind">9 for a field, 10 for a method.</param>
    public int Use(byte kind, string owner, string name)
    {
        int type = Class(owner), what = Add([12, .. U2(Word(name)), .. U2(Word("()V"))]);
        return Add([kind, .. U2(type), .. U2(what)]);
    }

    public byte[] Build(params byte[][] methods) =>
    [
        0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 65, .. U2(_count), .. _names, 0, 0x21, .. U2(_this), .. U2(_base), 0, 0, 0, 0, .. U2(methods.Length),
        .. methods.SelectMany(code => (byte[])[0, 9, .. U2(_method), .. U2(_kind), 0, 1, .. U2(_code), .. U4(12 + code.Length), 0, 8, 0, 16, .. U4(code.Length), .. code, 0, 0, 0, 0]), 0, 0
    ];
}
