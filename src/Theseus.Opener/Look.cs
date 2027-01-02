using System.Text;
using Theseus.Opener.Rules;

namespace Theseus.Opener;

/// <summary>Everything the opener saw in one file.</summary>
/// <param name="Gives">The IDs of the mod and of every mod packed inside it.</param>
/// <param name="Needs">The IDs of the mods it can't work without.</param>
internal sealed record Report(string Kind, IReadOnlyList<ModId> Mods, IReadOnlyList<string> Gives, IReadOnlyList<string> Needs, string PackName, IReadOnlyList<Finding> Findings, string? Problem, Portrait Portrait);

/// <summary>Reads one file from start to end, once, with every rule watching.</summary>
internal static class Look
{
    private static readonly HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase) { ".js", ".py", ".lua", ".sh", ".bat", ".cmd", ".ps1", ".vbs" };
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".html" };

    /// <summary>The mod checker only looks at the first 2 million bytes of a piece of code.</summary>
    private const int CheckerReads = 2_000_000;

    public static Report At(Stream file, string name, Limits? limits = null)
    {
        var findings = new Findings();
        var library = new FakeLibrary();
        var mods = new List<ModId>();
        var gives = new HashSet<string>(StringComparer.Ordinal);
        var portrait = new Portrait();
        string? pack = null, problem = null;
        Jar? top = null;

        var walker = new JarWalker(limits ?? new Limits(), jar =>
        {
            top ??= jar;
            library.Look(jar);
        }, piece =>
        {
            if (piece.Kind == PieceKind.Code)
            {
                var code = ClassFile.Read(piece.Data);
                library.Look(piece, code);
                if (piece.Data.Length > CheckerReads)
                {
                    problem ??= "a piece of its code is far bigger than in a real mod"; // the mod checker would skip part of it without saying so
                }

                if (code is not null)
                {
                    if (code.WrittenOddly)
                    {
                        problem ??= "its code is written in a way that hides what it says";
                    }

                    Markers.Check(code, piece.Where, findings);
                    TheftRules.Check(code, piece.Where, findings);
                    portrait.Look(piece, code);
                }

                return;
            }

            library.Look(piece, null);
            if (ModIds.Read(piece.Name, piece.Data) is { } mod)
            {
                portrait.Is(piece.Jar, mod.Id);
                gives.UnionWith([mod.Id, .. mod.AlsoCalled]);
                if (piece.Jar == top)
                {
                    mods.Add(mod);
                }
            }

            if (piece.Jar == top)
            {
                pack ??= ModIds.ReadPack(piece.Name, piece.Data);
            }

            string ending = Path.GetExtension(piece.Name);
            if (!Documents.Contains(ending)) // a changelog may name malware without being any
            {
                string text = Encoding.UTF8.GetString(piece.Data);
                Markers.CheckInside(text, piece.Where, findings);
                if (Scripts.Contains(ending))
                {
                    foreach (string line in text.Split('\n').Where(l => l.Length <= 20000))
                    {
                        TheftRules.Check(line, piece.Where, findings);
                    }
                }
            }
        });

        walker.Walk(file, name);
        library.Finish(findings);
        string kind = pack is not null ? "modpack" : top is not null && ModIds.Files.Any(top.Entries.Contains) ? "mod" : "other";
        return new Report(kind, mods, [.. gives.Take(300)], [.. mods.SelectMany(m => m.Needs).Distinct().Where(n => !gives.Contains(n)).Take(100)], pack ?? "", findings.All, walker.Problem ?? problem, portrait);
    }
}
