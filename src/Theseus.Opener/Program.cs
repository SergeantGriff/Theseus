using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Theseus.Opener;

// Theseus.Opener.exe FILE               Prints one line of JSON about the file, then ends.
// Theseus.Opener.exe --language FILE    Prints the names of its settings from its English language file.
var options = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    Encoder = JavaScriptEncoder.Default,
    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
};

object answer;
try
{
    using var file = new FileStream(args[^1], FileMode.Open, FileAccess.Read, FileShare.Read);
    answer = args[0] == "--language" ? new { Ok = true, Language = Language.In(file) } : About(Look.At(file, "mod.jar"));
}
catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or UnauthorizedAccessException or IndexOutOfRangeException)
{
    answer = new { Ok = false, Error = ex is InvalidDataException ? "it isn't a file that Minecraft can open" : ex.Message };
}

using var to = Console.OpenStandardOutput();
to.Write(JsonSerializer.SerializeToUtf8Bytes(answer, options));
to.WriteByte((byte)'\n');
return 0;

static object About(Report report) =>
    new { Ok = true, report.Kind, report.Mods, report.Gives, report.Needs, report.PackName, Findings = report.Findings.Take(20), report.Problem, Abilities = report.Portrait.Own, report.Portrait.Libraries, report.Portrait.Hosts, report.Portrait.Shapes };
