using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Haki.Feeds;

/// <summary>
/// The only feed network code in Haki. Process P18 (H-02 R17, R18). Https only, listed hosts only, redirects
/// followed by hand (at most 3, each to a listed host), no cookies, no referrer, no account, no ID; the request
/// names the program only. Every fetch has a size cap and a 15 second limit, start to last byte.
/// </summary>
public sealed class FeedFetcher : IDisposable
{
    public const int MaxRedirects = 3;
    public const string UserAgent = "Haki/1.0";
    private static readonly TimeSpan PerFetch = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client;

    public FeedFetcher()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    /// <summary>
    /// Fetches the address. Returns the body, or null with the reason in plain words. Never throws for network
    /// trouble, a refused host, a redirect off the list, or a body over the cap.
    /// </summary>
    public async Task<(byte[]? Body, string Reason)> GetAsync(Uri address, IReadOnlyList<string> allowedHosts, long maxBytes, CancellationToken token = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(PerFetch);
        Uri current = address;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (current.Scheme != Uri.UriSchemeHttps)
            {
                return (null, $"{current.Host} is not an https address.");
            }

            if (!FeedCatalog.HostAllowed(current.Host, allowedHosts))
            {
                return (null, $"{current.Host} is not a listed host for this source.");
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/atom+xml, application/xml, text/xml, image/*, */*;q=0.5");
                using HttpResponseMessage response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                int code = (int)response.StatusCode;
                if (code >= 300 && code < 400 && response.Headers.Location is Uri next)
                {
                    current = next.IsAbsoluteUri ? next : new Uri(current, next);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return (null, $"{current.Host} answered {code}.");
                }

                if (response.Content.Headers.ContentLength > maxBytes)
                {
                    return (null, $"{current.Host} sent more than {maxBytes / 1024} KB.");
                }

                await using Stream stream = await response.Content.ReadAsStreamAsync(limit.Token);
                byte[]? body = await ReadCappedAsync(stream, maxBytes, limit.Token);
                return body is null
                    ? (null, $"{current.Host} sent more than {maxBytes / 1024} KB.")
                    : (body, string.Empty);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return (null, $"{current.Host} took longer than {PerFetch.TotalSeconds:0} seconds.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return (null, $"{current.Host} could not be reached ({ex.Message}).");
            }
        }

        return (null, $"More than {MaxRedirects} redirects.");
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    private static async Task<byte[]?> ReadCappedAsync(Stream stream, long maxBytes, CancellationToken token)
    {
        using var memory = new MemoryStream();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (memory.Length + read > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }
}
