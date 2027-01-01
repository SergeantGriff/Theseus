using System.Net;
using System.Net.Sockets;
using System.Text;
using Theseus.Core.Storage;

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
        "www.virustotal.com", "api.modrinth.com", "api.curseforge.com", "api.github.com", Files
    };

    /// <summary>Where Modrinth keeps its files. Updates come from there and from nowhere else.</summary>
    public const string Files = "cdn.modrinth.com";

    /// <summary>Where GitHub keeps the files of a version. It always sends a download on to one of these, and only from there is it followed.</summary>
    public static readonly IReadOnlySet<string> Releases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "release-assets.githubusercontent.com", "objects.githubusercontent.com" };

    private const int MostBytes = 8 << 20;

    /// <summary>A website that stops in the middle of an answer doesn't keep Theseus waiting.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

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
        Check(address);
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
            while ((n = await Next(stream, part, stop).ConfigureAwait(false)) > 0)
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

    /// <summary>Saves a file, and says whether all of it came. It's never more than the size it should have.</summary>
    public async Task<bool> Download(Uri address, string to, long size, CancellationToken stop = default)
    {
        bool release = address.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && address.AbsolutePath.StartsWith($"/{Updating.Parts.Own}/releases/download/", StringComparison.Ordinal);
        Check(address, release ? OwnPage : Allowed);
        try
        {
            using var first = await _client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            CutOff = false;
            HttpResponseMessage? second = null;
            if (release && first.StatusCode == HttpStatusCode.Found && first.Headers.Location is { IsAbsoluteUri: true } there)
            {
                Check(there, Releases);
                second = await _client.GetAsync(there, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            }

            using var onward = second;
            var answer = second ?? first;
            if (answer.StatusCode != HttpStatusCode.OK)
            {
                return false;
            }

            using var stream = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            using var file = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
            var part = new byte[1 << 16];
            long all = 0;
            int n;
            while ((n = await Next(stream, part, stop).ConfigureAwait(false)) > 0)
            {
                all += n;
                if (all > size)
                {
                    return false;
                }

                file.Write(part, 0, n);
                StopPoint.Pass("u-downloading");
            }

            file.Flush(flushToDisk: true);
            return all == size;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !stop.IsCancellationRequested))
        {
            CutOff = ex.InnerException is SocketException { SocketErrorCode: SocketError.AccessDenied };
            return false;
        }
    }

    private static readonly HashSet<string> OwnPage = new(StringComparer.OrdinalIgnoreCase) { "github.com" };

    private static void Check(Uri address, IReadOnlySet<string>? allowed = null)
    {
        if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || !(allowed ?? Allowed).Contains(address.Host) || address.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("Theseus doesn't talk to " + address.Host);
        }
    }

    private static async Task<int> Next(Stream from, byte[] part, CancellationToken stop)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        return await from.ReadAsync(part, patience.Token).ConfigureAwait(false);
    }

    public void Dispose() => _client.Dispose();
}
