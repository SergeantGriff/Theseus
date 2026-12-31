using System.Text;
using Theseus.Opener.Rules;

namespace Theseus.Opener;

/// <summary>Everything the opener saw in one file.</summary>
internal sealed record Report(string Kind, IReadOnlyList<ModId> Mods, string PackName, IReadOnlyList<Finding> Findings, string? Problem);

/// <summary>Reads one file from start to end, once, with every rule watching.</summary>
internal static class Look
{
    private static readonly HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase) { ".js", ".py", ".lua", ".sh", ".bat", ".cmd", ".ps1", ".vbs" };
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".html" };

    public static Report At(Stream file, string name, Limits? limits = null)
    {
        var findings = new Findings();
        var library = new FakeLibrary();
        var mods = new List<ModId>();
        string? pack = null;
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
                if (code is not null)
                {
                    Markers.Check(code, piece.Where, findings);
                    TheftRules.Check(code, piece.Where, findings);
                }

                return;
            }

            library.Look(piece, null);
            if (piece.Jar == top)
            {
                if (ModIds.Read(piece.Name, piece.Data) is { } mod)
                {
                    mods.Add(mod);
                }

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
        return new Report(kind, mods, pack ?? "", findings.All, walker.Problem);
    }
}
