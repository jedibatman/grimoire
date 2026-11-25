namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>The body a rules URL answered, or the reason the fetch stopped.</summary>
/// <param name="Body">The whole response body when the fetch succeeded.</param>
/// <param name="Failure">
/// A token when it did not: <c>insecure_url</c>, <c>fetch_failed</c>, <c>fetch_timeout</c>,
/// <c>response_too_large</c>, or <c>http_status</c>.
/// </param>
internal sealed record RulesFetchResult(byte[]? Body, string? Failure)
{
    public const string InsecureUrl = "insecure_url";
    public const string FetchFailed = "fetch_failed";
    public const string FetchTimeout = "fetch_timeout";
    public const string ResponseTooLarge = "response_too_large";
    public const string HttpStatus = "http_status";

    public static RulesFetchResult Failed(string failure) => new(null, failure);
}

/// <summary>
/// Fetches a rules source over HTTPS only, through the named <see cref="HttpClientName"/>
/// client, with one 30-second deadline over the request and the whole body and a 10 MiB body
/// limit: a declared length past the limit is refused before the body is read, and an
/// undeclared one stops being read as soon as it passes the limit. The client logs nothing,
/// so neither the URL nor its query reaches a log; failures are reported only as tokens.
/// </summary>
internal sealed class RulesSourceFetcher(IHttpClientFactory clients, TimeProvider time)
{
    /// <summary>The named client; its own logging is removed at registration.</summary>
    public const string HttpClientName = "playtesting-rules-source";

    /// <summary>The deadline over the request and the whole body.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task<RulesFetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (!IsHttps(url))
        {
            return RulesFetchResult.Failed(RulesFetchResult.InsecureUrl);
        }

        using var deadline = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            var client = clients.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);

            // A redirect never lands on plain HTTP: the handler refuses that downgrade, and this
            // check refuses it again for any handler.
            if (response.RequestMessage?.RequestUri is { } final && !IsHttps(final))
            {
                return RulesFetchResult.Failed(RulesFetchResult.InsecureUrl);
            }

            if (!response.IsSuccessStatusCode)
            {
                return RulesFetchResult.Failed(RulesFetchResult.HttpStatus);
            }

            if (response.Content.Headers.ContentLength > PlaytestImportFiles.MaxBytes)
            {
                return RulesFetchResult.Failed(RulesFetchResult.ResponseTooLarge);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(linked.Token);
            var body = await PlaytestImportFiles.ReadBoundedAsync(stream, PlaytestImportFiles.MaxBytes, linked.Token);
            return body is null
                ? RulesFetchResult.Failed(RulesFetchResult.ResponseTooLarge)
                : new RulesFetchResult(body, null);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return RulesFetchResult.Failed(RulesFetchResult.FetchTimeout);
        }
        catch (HttpRequestException)
        {
            return RulesFetchResult.Failed(RulesFetchResult.FetchFailed);
        }
        catch (IOException)
        {
            return RulesFetchResult.Failed(RulesFetchResult.FetchFailed);
        }
    }

    private static bool IsHttps(Uri url) =>
        url.IsAbsoluteUri && string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}
