using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Theseus.Core.Backups;

/// <summary>
/// Reads the settings files of Minecraft and of mods, so two of them can be compared. Every setting gets a path, such as
/// "weather.rainVolume", and its value as text. The same settings in another order, or with other spaces or comments, give the
/// same result.
/// </summary>
public static partial class SettingsReader
{
    private const int MostSettings = 200_000, Deepest = 64, LongestPath = 2000;

    /// <summary>A file that isn't what its name says, or that was made to cause trouble.</summary>
    private sealed class NotUnderstoodException : Exception;

    /// <summary>Every setting in a settings file, with its value as text. Null when the file isn't understood.</summary>
    public static IReadOnlyDictionary<string, string>? Read(string fileName, byte[] data)
    {
        if (data.AsSpan().Contains((byte)0))
        {
            return null;
        }

        string text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
        var found = new Found();
        try
        {
            switch (Path.GetExtension(fileName).ToLowerInvariant())
            {
                case ".json" or ".json5" or ".jsonc":
                    new Values(text, found, toml: false).WholeFile();
                    break;
                case ".toml":
                    new Values(text, found, toml: true).Sections();
                    break;
                case ".yml" or ".yaml":
                    new Yaml(text, found).WholeFile();
                    break;
                case ".cfg" when ForgeLine().IsMatch(text):
                    Forge(text, found);
                    break;
                case ".properties" or ".ini" or ".cfg":
                    Lines(text, found, sure: true);
                    break;
                case ".txt":
                    Lines(text, found, sure: false);
                    break;
                default:
                    return null;
            }
        }
        catch (NotUnderstoodException)
        {
            return null;
        }

        return found.All;
    }

    private sealed class Found
    {
        public Dictionary<string, string> All { get; } = new(StringComparer.Ordinal);

        public void Add(string path, string value)
        {
            All[path] = value;
            if (All.Count > MostSettings)
            {
                throw new NotUnderstoodException();
            }
        }
    }

    private static string Join(string path, string name) =>
        path.Length + name.Length > LongestPath ? throw new NotUnderstoodException() : path.Length == 0 ? name : path + "." + name;

    [GeneratedRegex(@"^([+-]?)0*(\d*)(?:\.(\d*))?$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Number();

    /// <summary>1.0, 1.00 and +1 are all 1. Everything that isn't a number stays as it is.</summary>
    private static string Plain(string value)
    {
        if (value.Length is 0 or > 60)
        {
            return value;
        }

        if (value.Length <= 5 && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase)))
        {
            return value.ToLowerInvariant();
        }

        bool minus = value[0] == '-';
        string rest = value.TrimStart('+', '-');
        if (rest.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(rest.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex))
        {
            return (minus && hex != 0 ? "-" : "") + hex.ToString(CultureInfo.InvariantCulture);
        }

        if (rest is "Infinity" or "NaN")
        {
            return minus && rest == "Infinity" ? "-Infinity" : rest;
        }

        if (!value.Any(char.IsAsciiDigit) || Number().Match(value) is not { Success: true } number)
        {
            return value;
        }

        string whole = number.Groups[2].Value, part = number.Groups[3].Value.TrimEnd('0');
        return whole.Length + part.Length == 0 ? "0" : (minus ? "-" : "") + (whole.Length == 0 ? "0" : whole) + (part.Length == 0 ? "" : "." + part);
    }

    private static string Unquoted(string value) =>
        value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0] ? value[1..^1] : Plain(value);

    // ---- options.txt, .properties and .ini: one setting on each line

    private static void Lines(string text, Found found, bool sure)
    {
        string section = "";
        int good = 0, all = 0;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';' or '!' || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                section = Join("", line[1..^1].Trim());
                continue;
            }

            all++;
            int at = line.IndexOfAny([':', '=']);
            if (at > 0)
            {
                good++;
                found.Add(Join(section, line[..at].Trim()), Unquoted(line[(at + 1)..].Trim()));
            }
        }

        if (!sure && good * 5 < all * 4)
        {
            throw new NotUnderstoodException(); // just a text, such as a mod's readme
        }
    }

    // ---- the .cfg files of old Forge mods: blocks, and a letter in front of every name

    [GeneratedRegex(@"^[ \t]*(?:[A-Z]:[^\r\n]*[=<]|[^#\r\n=:]*\{[ \t]*\r?$)", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ForgeLine();

    private static void Forge(string text, Found found)
    {
        var path = new Stack<string>([""]);
        string? list = null;
        var items = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (list is not null)
            {
                if (line.EndsWith('>'))
                {
                    items.AddRange(line.Length > 1 ? [Plain(line[..^1].Trim())] : []);
                    found.Add(list, "[" + string.Join(", ", items) + "]");
                    list = null;
                    items.Clear();
                }
                else if (line.Length > 0)
                {
                    items.Add(Plain(line));
                }

                continue;
            }

            if (line.Length == 0 || line[0] is '#' or '~')
            {
                continue;
            }

            if (line == "}")
            {
                if (path.Count < 2)
                {
                    throw new NotUnderstoodException();
                }

                path.Pop();
            }
            else if (line[^1] == '{')
            {
                path.Push(path.Count > Deepest ? throw new NotUnderstoodException() : Join(path.Peek(), Unquoted(line[..^1].Trim())));
            }
            else
            {
                string setting = line.Length > 2 && line[1] == ':' && char.IsAsciiLetterUpper(line[0]) ? line[2..] : line;
                int from = setting[0] == '"' ? setting.IndexOf('"', 1) : 0, at = from < 0 ? -1 : setting.IndexOfAny(['=', '<'], from);
                if (at <= 0)
                {
                    throw new NotUnderstoodException();
                }

                string name = Join(path.Peek(), Unquoted(setting[..at].Trim())), value = setting[(at + 1)..].Trim();
                if (setting[at] == '=')
                {
                    found.Add(name, Unquoted(value));
                }
                else if (value.EndsWith('>'))
                {
                    found.Add(name, "[" + Plain(value[..^1].Trim()) + "]");
                }
                else
                {
                    list = name;
                    items.AddRange(value.Length > 0 ? [Plain(value)] : []);
                }
            }
        }

        if (path.Count > 1 || list is not null)
        {
            throw new NotUnderstoodException(); // the end is missing
        }
    }

    // ---- JSON in all its kinds, and TOML, whose values look nearly the same

    private sealed class Values(string text, Found found, bool toml)
    {
        private int _at;

        private char Now => _at < text.Length ? text[_at] : '\0';

        private bool Is(string word) => string.CompareOrdinal(text, _at, word, 0, word.Length) == 0;

        public void WholeFile()
        {
            Skip();
            if (Now is not ('{' or '['))
            {
                throw new NotUnderstoodException();
            }

            if (Value("", 0) is { Length: > 2 } list)
            {
                found.Add("", list);
            }

            Skip();
            if (_at < text.Length)
            {
                throw new NotUnderstoodException();
            }
        }

        /// <summary>One value in a line of YAML.</summary>
        public void OnlyValue(string path)
        {
            string? value = Value(path, 0);
            Skip();
            if (_at < text.Length)
            {
                throw new NotUnderstoodException();
            }

            if (value is not null)
            {
                found.Add(path, value);
            }
        }

        public void Sections()
        {
            string section = "";
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);
            for (Skip(); _at < text.Length; Skip())
            {
                if (Now != '[')
                {
                    Setting(section, 0);
                    SkipSpaces();
                    if (Now is not ('\n' or '\r' or '#' or '\0'))
                    {
                        throw new NotUnderstoodException();
                    }

                    continue;
                }

                bool counts = Is("[[");
                _at += counts ? 2 : 1;
                var names = Names(']');
                if (!Is(counts ? "]]" : "]"))
                {
                    throw new NotUnderstoodException();
                }

                _at += counts ? 2 : 1;
                section = "";
                for (int i = 0; i < names.Count; i++)
                {
                    section = Join(section, names[i]);
                    if (counts && i == names.Count - 1)
                    {
                        counted[section] = counted.TryGetValue(section, out int last) ? last + 1 : 0;
                    }

                    section = counted.TryGetValue(section, out int n) ? Join(section, n.ToString(CultureInfo.InvariantCulture)) : section;
                }
            }
        }

        // a.b."c d" = value, or "a": value
        private void Setting(string path, int depth)
        {
            foreach (string name in Names('\0'))
            {
                path = Join(path, name);
            }

            if (Now != '=' && (toml || Now != ':'))
            {
                throw new NotUnderstoodException();
            }

            _at++;
            if (Value(path, depth + 1) is { } value)
            {
                found.Add(path, value);
            }
        }

        private List<string> Names(char end)
        {
            var names = new List<string>();
            while (true)
            {
                Skip();
                if (Now is '"' or '\'')
                {
                    names.Add(Quoted());
                }
                else
                {
                    int from = _at;
                    while (_at < text.Length && Now is not (':' or '=' or '\n' or '\r' or '{' or '}' or '[' or ']' or ',' or '"' or '#') && !(toml && Now == '.'))
                    {
                        _at++;
                    }

                    names.Add(from == _at ? throw new NotUnderstoodException() : text[from.._at].Trim());
                }

                Skip();
                if (!toml || Now != '.' || names.Count > Deepest)
                {
                    return end == '\0' || Now == end ? names : throw new NotUnderstoodException();
                }

                _at++;
            }
        }

        // The value as text. Null when it was a group, whose settings are added one by one.
        private string? Value(string path, int depth)
        {
            if (depth > Deepest)
            {
                throw new NotUnderstoodException();
            }

            Skip();
            switch (Now)
            {
                case '{':
                    return Group(path, depth);
                case '[':
                    return List(path, depth);
                case '"' or '\'':
                    return Quoted();
                default:
                    int from = _at;
                    while (_at < text.Length && Now is not (',' or ']' or '}' or '{' or '[' or '"' or '\n' or '\r' or '#') && !(!toml && (Now == ':' || Is("//") || Is("/*"))))
                    {
                        _at++;
                    }

                    string word = text[from.._at].Trim();
                    return word.Length == 0 ? throw new NotUnderstoodException() : Plain(word);
            }
        }

        private string? Group(string path, int depth)
        {
            _at++;
            bool any = false;
            for (Skip(); Now != '}'; Skip())
            {
                Setting(path, depth);
                any = true;
                Next('}');
            }

            _at++;
            return any ? null : "{}";
        }

        private string? List(string path, int depth)
        {
            _at++;
            var simple = new List<(int At, string Value)>();
            int count = 0;
            for (Skip(); Now != ']'; Skip())
            {
                if (Value(Join(path, count.ToString(CultureInfo.InvariantCulture)), depth + 1) is { } value)
                {
                    simple.Add((count, value));
                }

                count++;
                Next(']');
            }

            _at++;
            if (simple.Count == count)
            {
                return "[" + string.Join(", ", simple.Select(s => s.Value)) + "]";
            }

            foreach (var (at, value) in simple)
            {
                found.Add(Join(path, at.ToString(CultureInfo.InvariantCulture)), value);
            }

            return null;
        }

        private void Next(char end)
        {
            Skip();
            if (Now == ',')
            {
                _at++;
            }
            else if (Now != end)
            {
                throw new NotUnderstoodException();
            }
        }

        private string Quoted()
        {
            char quote = Now;
            bool plain = toml && quote == '\'', long_ = toml && Is(new string(quote, 3));
            _at += long_ ? 3 : 1;
            if (long_)
            {
                _at += Is("\r\n") ? 2 : Is("\n") ? 1 : 0;
            }

            var all = new StringBuilder();
            while (true)
            {
                if (_at >= text.Length || (!long_ && Now is '\n' && toml))
                {
                    throw new NotUnderstoodException();
                }

                char c = text[_at++];
                if (c == quote && (!long_ || (Now == quote && _at + 1 < text.Length && text[_at + 1] == quote)))
                {
                    _at += long_ ? 2 : 0;
                    return all.ToString();
                }

                if (c != '\\' || plain)
                {
                    all.Append(c);
                    continue;
                }

                c = _at < text.Length ? text[_at++] : throw new NotUnderstoodException();
                switch (c)
                {
                    case 'n': all.Append('\n'); break;
                    case 't': all.Append('\t'); break;
                    case 'r': all.Append('\r'); break;
                    case 'b': all.Append('\b'); break;
                    case 'f': all.Append('\f'); break;
                    case 'x': all.Append(Code(2)); break;
                    case 'u': all.Append(Code(4)); break;
                    case 'U': all.Append(Code(8)); break;
                    case '\r' or '\n':
                        _at += c == '\r' && Now == '\n' ? 1 : 0; // the text goes on in the next line
                        while (toml && char.IsWhiteSpace(Now))
                        {
                            _at++;
                        }

                        break;
                    default: all.Append(c); break;
                }
            }
        }

        private string Code(int digits)
        {
            if (_at + digits > text.Length || !uint.TryParse(text.AsSpan(_at, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint code) || code > 0x10FFFF)
            {
                throw new NotUnderstoodException();
            }

            _at += digits;
            return code is >= 0xD800 and <= 0xDFFF or <= 0xFFFF ? ((char)code).ToString() : char.ConvertFromUtf32((int)code);
        }

        private void SkipSpaces()
        {
            while (Now is ' ' or '\t')
            {
                _at++;
            }
        }

        private void Skip()
        {
            while (_at < text.Length)
            {
                if (char.IsWhiteSpace(Now))
                {
                    _at++;
                }
                else if (Now == '#' || (!toml && Is("//")))
                {
                    int end = text.IndexOf('\n', _at);
                    _at = end < 0 ? text.Length : end;
                }
                else if (!toml && Is("/*"))
                {
                    int end = text.IndexOf("*/", _at + 2, StringComparison.Ordinal);
                    _at = end < 0 ? throw new NotUnderstoodException() : end + 2;
                }
                else
                {
                    return;
                }
            }
        }
    }

    // ---- the simple part of YAML that settings files use

    private sealed partial class Yaml
    {
        private readonly List<(int Indent, string Text)> _lines = [];
        private readonly Found _found;
        private int _at;

        public Yaml(string text, Found found)
        {
            _found = found;
            foreach (string raw in text.Split('\n'))
            {
                string line = WithoutComment(raw).TrimEnd();
                string inside = line.TrimStart(' ');
                if (inside.Length == 0 || (inside == "---" && _lines.Count == 0))
                {
                    continue;
                }

                if (inside[0] is '\t' or '%' or '?' or '&' or '*' or '!' or '|' or '>' or '@' or '`' || inside is "---" or "...")
                {
                    throw new NotUnderstoodException();
                }

                _lines.Add((line.Length - inside.Length, inside));
            }
        }

        private static string WithoutComment(string line)
        {
            char quote = '\0';
            for (int i = 0; i < line.Length; i++)
            {
                if (quote != '\0')
                {
                    i += quote == '"' && line[i] == '\\' ? 1 : 0;
                    quote = i < line.Length && line[i] == quote ? '\0' : quote;
                }
                else if (line[i] is '"' or '\'' && (i == 0 || line[i - 1] is ' ' or '[' or '{' or ','))
                {
                    quote = line[i];
                }
                else if (line[i] == '#' && (i == 0 || line[i - 1] is ' ' or '\t'))
                {
                    return line[..i];
                }
            }

            return line;
        }

        public void WholeFile()
        {
            if (_lines.Count > 0)
            {
                Block(_lines[0].Indent, "", 0);
            }

            if (_at < _lines.Count)
            {
                throw new NotUnderstoodException();
            }
        }

        private static bool IsItem(string line) => line == "-" || line.StartsWith("- ", StringComparison.Ordinal);

        private void Block(int indent, string path, int depth)
        {
            if (depth > Deepest)
            {
                throw new NotUnderstoodException();
            }

            if (IsItem(_lines[_at].Text))
            {
                Items(indent, path, depth);
                return;
            }

            while (_at < _lines.Count && _lines[_at].Indent == indent && !IsItem(_lines[_at].Text))
            {
                string line = _lines[_at].Text;
                int colon = Colon(line);
                if (colon <= 0)
                {
                    throw new NotUnderstoodException();
                }

                _at++;
                string name = Join(path, Text(line[..colon])), value = line[(colon + 1)..].Trim();
                if (value.Length > 0)
                {
                    One(name, value);
                }
                else if (_at < _lines.Count && (_lines[_at].Indent > indent || (_lines[_at].Indent == indent && IsItem(_lines[_at].Text))))
                {
                    Block(_lines[_at].Indent, name, depth + 1);
                }
                else
                {
                    _found.Add(name, "null");
                }
            }

            if (_at < _lines.Count && _lines[_at].Indent > indent)
            {
                throw new NotUnderstoodException();
            }
        }

        private void Items(int indent, string path, int depth)
        {
            var simple = new List<(int At, string Value)>();
            int count = 0;
            for (; _at < _lines.Count && _lines[_at].Indent == indent && IsItem(_lines[_at].Text); count++)
            {
                string line = _lines[_at].Text, rest = line[1..].TrimStart(' ');
                if (rest.Length == 0 && _at + 1 < _lines.Count && _lines[_at + 1].Indent > indent)
                {
                    _at++;
                    Block(_lines[_at].Indent, Join(path, count.ToString(CultureInfo.InvariantCulture)), depth + 1);
                }
                else if (IsItem(rest) || Colon(rest) > 0)
                {
                    _lines[_at] = (indent + line.Length - rest.Length, rest);
                    Block(_lines[_at].Indent, Join(path, count.ToString(CultureInfo.InvariantCulture)), depth + 1);
                }
                else
                {
                    Check(rest);
                    simple.Add((count, rest.Length == 0 ? "null" : Text(rest)));
                    _at++;
                }
            }

            if (_at < _lines.Count && _lines[_at].Indent > indent)
            {
                throw new NotUnderstoodException();
            }

            if (simple.Count == count)
            {
                _found.Add(path, "[" + string.Join(", ", simple.Select(s => s.Value)) + "]");
                return;
            }

            foreach (var (at, value) in simple)
            {
                _found.Add(Join(path, at.ToString(CultureInfo.InvariantCulture)), value);
            }
        }

        private void One(string path, string value)
        {
            Check(value);
            if (value[0] is '[' or '{')
            {
                new Values(value, _found, toml: false).OnlyValue(path);
            }
            else
            {
                _found.Add(path, Text(value));
            }
        }

        private static void Check(string value)
        {
            if (value.Length > 0 && value[0] is '&' or '*' or '!' or '|' or '>' or '%' or '@' or '`')
            {
                throw new NotUnderstoodException();
            }
        }

        private static string Text(string value)
        {
            value = value.Trim();
            if (value.Length == 0 || value[0] is not ('"' or '\''))
            {
                return Plain(value);
            }

            if (value.Length < 2 || value[^1] != value[0])
            {
                throw new NotUnderstoodException();
            }

            return value[0] == '\'' ? value[1..^1].Replace("''", "'") : Escaped().Replace(value[1..^1], m => m.Value switch { "\\n" => "\n", "\\\"" => "\"", "\\\\" => "\\", var other => other });
        }

        // One after the other, so a backslash that belongs to the one before it is never read twice.
        [System.Text.RegularExpressions.GeneratedRegex(@"\\.")]
        private static partial System.Text.RegularExpressions.Regex Escaped();

        // Where a name ends: a colon with a space after it, or at the end of the line.
        private static int Colon(string line)
        {
            int from = 0;
            if (line.Length > 0 && line[0] is '"' or '\'')
            {
                from = line.IndexOf(line[0], 1) + 1;
                if (from == 0)
                {
                    return -1;
                }
            }
            else if (line.Length > 0 && line[0] is '[' or '{')
            {
                return -1;
            }

            for (int i = line.IndexOf(':', from); i >= 0; i = line.IndexOf(':', i + 1))
            {
                if (i + 1 == line.Length || line[i + 1] == ' ')
                {
                    return from > 0 && line[from..i].Trim().Length > 0 ? -1 : i;
                }
            }

            return -1;
        }
    }
}
