using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Theseus.Core.Online;

/// <param name="Code">The website's answer code, or 0 when it didn't answer.</param>
public readonly record struct WebAnswer(int Code, string Body);

/// <summary>
/// The only way Theseus goes online. It talks to the sites on its list and to nothing else, always encrypted, and it never
/// follows a site that sends it somewhere else.
/// </summary>
public sealed class Web : IDisposable
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "www.virustotal.com", "api.modrinth.com", "api.curseforge.com", "api.github.com"
    };

    private const int MostBytes = 8 << 20;

    private readonly HttpClient _client;

    /// <param name="handler">Only for tests, which use a pretend internet.</param>
    public Web(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All
        })
        { Timeout = TimeSpan.FromSeconds(20) };
        _client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"Theseus/{Product.Version} (https://github.com/SergeantGriff/Theseus)");
    }

    /// <summary>
    /// Something on this PC refused the last connection. A website that's down never looks like this, and neither does a PC
    /// without internet.
    /// </summary>
    public bool CutOff { get; private set; }

    /// <summary>Asks a question. <paramref name="json"/> makes it a question with a body. Neither ever contains a mod.</summary>
    public async Task<WebAnswer> Ask(Uri address, (string Name, string Value)? key = null, string? json = null, CancellationToken stop = default)
    {
        if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || !Allowed.Contains(address.Host) || address.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("Theseus doesn't talk to " + address.Host);
        }

        using var question = new HttpRequestMessage(json is null ? HttpMethod.Get : HttpMethod.Post, address);
        if (key is { } k)
        {
            question.Headers.TryAddWithoutValidation(k.Name, k.Value);
        }

        if (json is not null)
        {
            question.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        try
        {
            using var answer = await _client.SendAsync(question, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            CutOff = false;
            using var stream = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            var all = new MemoryStream();
            var part = new byte[16384];
            int n;
            while ((n = await stream.ReadAsync(part, stop).ConfigureAwait(false)) > 0)
            {
                if (all.Length + n > MostBytes)
                {
                    return new WebAnswer(0, "");
                }

                all.Write(part, 0, n);
            }

            return new WebAnswer((int)answer.StatusCode, Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
        {
            CutOff = ex.InnerException is SocketException { SocketErrorCode: SocketError.AccessDenied };
            return new WebAnswer(0, "");
        }
    }

    public void Dispose() => _client.Dispose();
}
