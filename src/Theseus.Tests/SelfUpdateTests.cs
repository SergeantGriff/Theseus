using System.Net;
using System.Security.Cryptography;
using System.Text;
using Theseus.Core.Online;
using Theseus.Core.Updating;
using Theseus.Setup.Engine;

namespace Theseus.Tests;

/// <summary>Stage 8: how Theseus updates itself, with a pretend GitHub.</summary>
internal static class SelfUpdateTests
{
    private sealed class PretendGitHub : HttpMessageHandler
    {
        public byte[] File { get; set; } = Encoding.ASCII.GetBytes("the installer 1.2.0");
        public string Tag { get; set; } = "v1.2.0";
        public string? Page { get; set; }
        public string Name { get; set; } = "Theseus-Setup-1.2.0.exe";
        public string? Print { get; set; }
        public long? Size { get; set; }
        public string To { get; set; } = "https://release-assets.githubusercontent.com/file?x=1";
        public int Code { get; set; } = 200;
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string address = request.RequestUri!.ToString();
            Asked.Add(address);
            HttpResponseMessage answer;
            if (request.RequestUri.Host == "api.github.com")
            {
                string print = Print ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes("the installer 1.2.0")));
                answer = new HttpResponseMessage((HttpStatusCode)Code)
                {
                    Content = new StringContent(Page ?? $"{{\"tag_name\":\"{Tag}\",\"draft\":false,\"prerelease\":false,\"assets\":[{{\"name\":\"notes.txt\",\"size\":1,\"digest\":null}},{{\"name\":\"{Name}\",\"size\":{Size ?? File.Length},\"digest\":\"{print}\",\"browser_download_url\":\"https://evil.example/x.exe\"}}]}}")
                };
            }
            else if (request.RequestUri.Host == "github.com")
            {
                answer = new HttpResponseMessage(HttpStatusCode.Found) { Content = new StringContent("") };
                answer.Headers.Location = new Uri(To);
            }
            else
            {
                answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File) };
            }

            return Task.FromResult(answer);
        }
    }

    public static async Task Run(string holding)
    {
        Checks.Section("Updating Theseus itself");
        string folder = Path.Combine(holding, "self-update");
        var log = new List<string>();
        byte[] key = new byte[32];

        // Returns the version, or what the user is told.
        async Task<string> Try(PretendGitHub github, string inside = "1.2.0", string now = "1.1.0")
        {
            using var web = new Web(github);
            try
            {
                return await new SelfUpdate(web, folder, key, log.Add, now).Get(_ => inside, default);
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }
        }

        bool Nothing() => !File.Exists(Path.Combine(folder, "Theseus-Setup.exe")) && !File.Exists(Path.Combine(folder, "Theseus-Setup.exe.part")) && !File.Exists(Path.Combine(folder, "note.txt"));
        async Task Refused(string what, PretendGitHub github, string says, string inside = "1.2.0", string now = "1.1.0")
        {
            string answer = await Try(github, inside, now);
            Checks.That(what, answer.Contains(says) && Nothing(), answer);
        }

        await Refused("the version it already has isn't installed again", new PretendGitHub(), "up to date", now: "1.2.0");
        await Refused("an older one is never installed", new PretendGitHub(), "up to date", now: "1.3.0");
        await Refused("GitHub doesn't answer", new PretendGitHub { Code = 500 }, "isn't responding");
        await Refused("a page without a fingerprint", new PretendGitHub { Print = "" }, "isn't complete");
        await Refused("a page with an impossible fingerprint", new PretendGitHub { Print = "sha256:" + new string('z', 64) }, "isn't complete");
        await Refused("a page without the installer", new PretendGitHub { Name = "other.exe" }, "isn't complete");
        await Refused("a version name that is a path", new PretendGitHub { Tag = "v1.2.0/../../x" }, "isn't complete");
        await Refused("rubbish instead of a page", new PretendGitHub { Page = "{\"tag_name\":5}" }, "isn't complete");
        await Refused("a test version isn't for everyone", new PretendGitHub { Page = "{\"tag_name\":\"v1.2.0\",\"draft\":false,\"prerelease\":true,\"assets\":[]}" }, "isn't complete");
        await Refused("a changed download", new PretendGitHub { File = Encoding.ASCII.GetBytes("the installer 1.2.1") }, "isn't the real file");
        await Refused("a download that stops halfway", new PretendGitHub { File = Encoding.ASCII.GetBytes("the inst"), Size = 19 }, "didn't finish");
        await Refused("a download that's too big", new PretendGitHub { File = new byte[5000], Size = 19 }, "didn't finish");
        await Refused("an old installer under a new name", new PretendGitHub(), "isn't the real file", inside: "1.0.0");
        foreach (string elsewhere in new[] { "https://evil.example/x.exe", "http://release-assets.githubusercontent.com/x", "https://release-assets.githubusercontent.com.evil.example/x" })
        {
            var github = new PretendGitHub { To = elsewhere };
            string answer = await Try(github);
            Checks.That($"it doesn't follow a download to {elsewhere}", Nothing() && !github.Asked.Contains(elsewhere), answer);
        }

        var good = new PretendGitHub();
        string got = await Try(good);
        Checks.That("the real one is downloaded, and never from the address on the page", got == "1.2.0" && File.ReadAllText(Path.Combine(folder, "Theseus-Setup.exe")) == "the installer 1.2.0" && !good.Asked.Exists(a => a.Contains("evil")) && good.Asked.Contains("https://github.com/SergeantGriff/Theseus/releases/download/v1.2.0/Theseus-Setup-1.2.0.exe"), got + " " + string.Join(", ", good.Asked));
        using var none = new Web(good);
        Checks.That("when the old version is still here afterwards, it says so", new SelfUpdate(none, folder, key, log.Add, "1.1.0").HowItWent().Contains("old version came back"));
        var after = new SelfUpdate(none, folder, key, log.Add, "1.2.0");
        Checks.That("when the new one runs, there's nothing to say, and nothing stays behind", after.HowItWent() == "" && after.CleanUp() && !Directory.Exists(folder) && after.HowItWent() == "");

        using var auto = new Web(new PretendGitHub());
        await new SelfUpdate(auto, folder, key, log.Add, "1.1.0").Get(_ => "1.2.0", default, byItself: true);
        var itself = new SelfUpdate(auto, folder, key, log.Add, "1.2.0");
        Checks.That("it remembers that nobody asked for the update, so the user can be told", itself.HowItWent() == "" && itself.Ended is { ByItself: true, To: "1.2.0" } && itself.CleanUp());

        Checks.Section("What the installer passes on");
        Checks.That("it asks with the names that Theseus knows", (Questions.Stop, Questions.Setup, Questions.SelfTest, Questions.FullScan, Questions.Status, Questions.DeleteHeld)
            == (Theseus.Core.Talk.Commands.Stop, Theseus.Core.Talk.Commands.Setup, Theseus.Core.Talk.Commands.SelfTest, Theseus.Core.Talk.Commands.FullScan, Theseus.Core.Talk.Commands.Status, Theseus.Core.Talk.Commands.DeleteHeld));
        var chosen = new SetupOptions { VirusTotalKey = "a\"b\\c", StartWithWindows = false };
        var read = Theseus.Core.Talk.Message.Unpack<Theseus.Core.Talk.SetupChoices>(System.Text.Json.JsonDocument.Parse(chosen.Json).RootElement);
        Checks.That("its choices arrive as they were made", read == new Theseus.Core.Talk.SetupChoices("a\"b\\c", "", false, true), chosen.Json);
        var left = UninstallOptions.From(["/uninstall", "/quiet"]);
        var all = UninstallOptions.From(new UninstallOptions { KeepQuarantine = true, DeleteHeld = true, KeepBackups = false }.Arguments.Split(' '));
        Checks.That("an uninstall without choices uses the ones from the blueprint", left is { KeepQuarantine: false, DeleteHeld: false, KeepBackups: true } && all is { KeepQuarantine: true, DeleteHeld: true, KeepBackups: false });
    }
}
