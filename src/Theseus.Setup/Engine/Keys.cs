using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace Theseus.Setup.Engine;

internal enum KeyState
{
    Empty,
    Checking,
    Works,
    Wrong,
    NoAnswer
}

/// <summary>Asks a website whether a key works. The key goes to that website and nowhere else, and it's never written to a log.</summary>
internal static class Keys
{
    // The fingerprint of an empty file. Asking about it tells nothing about this PC.
    private const string Nothing = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private static readonly HttpClient Web = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<KeyState> Check(bool virusTotal, string key)
    {
        if (key.Length == 0)
        {
            return KeyState.Empty;
        }

        if (key.Length > 500 || key.Any(c => c is < '!' or > '~'))
        {
            return KeyState.Wrong;
        }

        try
        {
            using var question = new HttpRequestMessage(HttpMethod.Get, virusTotal ? "https://www.virustotal.com/api/v3/files/" + Nothing : "https://api.curseforge.com/v1/games/432");
            question.Headers.TryAddWithoutValidation(virusTotal ? "x-apikey" : "x-api-key", key);
            using var answer = await Web.SendAsync(question, HttpCompletionOption.ResponseHeadersRead);
            return (int)answer.StatusCode switch { 200 or 404 or 429 => KeyState.Works, 401 or 403 => KeyState.Wrong, _ => KeyState.NoAnswer };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return KeyState.NoAnswer;
        }
    }
}
