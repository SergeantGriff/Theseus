using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Theseus.Opener;

/// <summary>What a library packed inside a mod can do.</summary>
/// <param name="Name">Its mod ID, or its file name without the version.</param>
/// <param name="Print">The fingerprint of its code, so the same library in two mods can be recognized.</param>
internal sealed record LibraryAbilities(string Name, string Print, IReadOnlyList<Ability> Abilities);

/// <summary>What a mod can do, which websites it names, and the shape of its code. Its own code and its libraries are kept apart.</summary>
internal sealed partial class Portrait
{
    /// <summary>With fewer methods than this, there's too little to recognize a mod by.</summary>
    private const int FewestShapes = 8;
    private const int MostShapes = 60_000;

    private sealed class Part
    {
        public HashSet<Ability> Abilities { get; } = [];
        public IncrementalHash Code { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public string? Id { get; set; }
    }

    private readonly Dictionary<Jar, Part> _parts = [];
    private readonly HashSet<string> _hosts = new(StringComparer.Ordinal);
    private readonly HashSet<ulong> _ownShapes = [], _allShapes = [];

    [GeneratedRegex(@"\b(?:https?|wss?|ftp|tcp)://([a-z0-9.-]+\.[a-z]{2,}|\d+\.\d+\.\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Host();

    [GeneratedRegex(@"[-_]?v?\d.*")]
    private static partial Regex VersionPart();

    /// <summary>Mojang's own servers for logging in. Every mod that checks who somebody is asks these.</summary>
    private static readonly HashSet<string> LoginServers = new(StringComparer.Ordinal) { "sessionserver.mojang.com", "authserver.mojang.com", "api.mojang.com", "api.minecraftservices.com" };

    public void Look(Piece piece, ClassFile code)
    {
        var part = Of(piece.Jar);
        part.Code.AppendData(piece.Data);
        bool own = piece.Jar.Parent is null;
        var hosts = code.Texts.SelectMany(t => Host().Matches(t)).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (hosts.Count > 0 && hosts.IsSubsetOf(LoginServers) && !part.Abilities.Contains(Ability.Internet))
        {
            Abilities.Find(code, part.Abilities);
            part.Abilities.Remove(Ability.Internet);
        }
        else
        {
            Abilities.Find(code, part.Abilities);
        }

        if (own)
        {
            _hosts.UnionWith(hosts);
        }

        foreach (ulong shape in CodeShape.Of(piece.Data))
        {
            if (_allShapes.Count < MostShapes)
            {
                _allShapes.Add(shape);
            }

            if (own && _ownShapes.Count < MostShapes)
            {
                _ownShapes.Add(shape);
            }
        }
    }

    public void Is(Jar jar, string id) => Of(jar).Id ??= id;

    private Part Of(Jar jar) => _parts.TryGetValue(jar, out var part) ? part : _parts[jar] = new Part();

    public IReadOnlyList<Ability> Own => [.. _parts.Where(p => p.Key.Parent is null).SelectMany(p => p.Value.Abilities).Order()];

    public IReadOnlyList<string> Hosts => [.. _hosts.Order(StringComparer.Ordinal).Take(50)];

    public IReadOnlyList<LibraryAbilities> Libraries =>
        [.. _parts.Where(p => p.Key.Parent is not null && p.Value.Abilities.Count > 0)
            .Select(p => new LibraryAbilities(p.Value.Id ?? VersionPart().Replace(Path.GetFileNameWithoutExtension(p.Key.Name), ""), Convert.ToHexStringLower(p.Value.Code.GetCurrentHash())[..32], [.. p.Value.Abilities.Order()])).Take(200)];

    /// <summary>
    /// The shapes of its own code, 8 bytes each. A mod that's only a wrapper around another one is known by what's inside. Empty
    /// when there's too little.
    /// </summary>
    public byte[] Shapes
    {
        get
        {
            var shapes = _ownShapes.Count >= FewestShapes ? _ownShapes : _allShapes;
            if (shapes.Count < FewestShapes)
            {
                return [];
            }

            var all = new byte[shapes.Count * 8];
            int at = 0;
            foreach (ulong shape in shapes.Order())
            {
                BinaryPrimitives.WriteUInt64BigEndian(all.AsSpan(at), shape);
                at += 8;
            }

            return all;
        }
    }
}
