using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>The test capture sink behind the <see cref="IAccountMailer"/> boundary.</summary>
internal sealed class CapturingAccountMailer : IAccountMailer
{
    private readonly ConcurrentQueue<AccountMessage> _messages = new();

    public IReadOnlyList<AccountMessage> Messages => [.. _messages];

    public Task SendAsync(AccountMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<AccountMessage> To(string email)
    {
        return Messages
            .Where(message => string.Equals(message.To, email, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    /// <summary>The raw link token in the newest message to <paramref name="email"/>.</summary>
    public string LatestToken(string email)
    {
        var message = To(email)[^1];
        return TokenOf(message);
    }

    public static string TokenOf(AccountMessage message)
    {
        const string marker = "/users/log-in/";
        var start = message.Text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "The message carries no sign-in link.");
        start += marker.Length;
        var end = start;
        while (end < message.Text.Length && (char.IsAsciiLetterOrDigit(message.Text[end]) || message.Text[end] is '-' or '_'))
        {
            end++;
        }

        return message.Text[start..end];
    }
}

/// <summary>A session cookie value a test sets once it has signed in.</summary>
internal sealed class SessionCookieHolder
{
    public string? Value { get; set; }
}

/// <summary>A readiness gate held open, for hosts with no platform database.</summary>
internal sealed class OpenTestReadinessGate : ITargetReadinessGate
{
    public static OpenTestReadinessGate Instance { get; } = new();

    public bool IsOpen => true;

    public Task WhenOpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// An in-memory session store for hosts with no platform database. Sessions are added
/// directly; the cookie is minted with the host's own Data Protection provider.
/// </summary>
internal sealed class InMemoryBrowserSessionStore : IBrowserSessionStore
{
    private readonly ConcurrentDictionary<string, SessionPrincipal> _sessions = new(StringComparer.Ordinal);

    public int Reads;

    public SessionPrincipal Add(Guid userId, string email, out byte[] key)
    {
        key = RandomNumberGenerator.GetBytes(AccountSessionDefaults.KeyBytes);
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var session = new SessionPrincipal(
            id,
            userId,
            email,
            IsAdministrator: false,
            ProductTier: "free",
            Locale: "en-US",
            CreatedAt: now,
            AuthenticatedAt: now,
            AuthenticationMethod: AuthenticationMethods.MagicLink,
            ExpiresAt: now + AccountSessionDefaults.Lifetime,
            Remember: false,
            ReissuedAt: null,
            LineageId: id);
        _sessions[Convert.ToHexString(BrowserSessionIssuer.Digest(key))] = session;
        return session;
    }

    public Task<SessionPrincipal?> FindAsync(byte[] keyDigest, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Reads);
        return Task.FromResult(
            _sessions.TryGetValue(Convert.ToHexString(keyDigest), out var session) && session.ExpiresAt > now
                ? session
                : null);
    }

    public Task<bool> TryReissueAsync(
        SessionPrincipal prior,
        BrowserSession replacement,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }
}

internal static class AccountTestHosts
{
    public const string SessionCookie = AccountSessionDefaults.CookieName;
    public const string AntiforgeryCookie = "grimoire_antiforgery";
    public const string TestRemoteAddressHeader = "X-Test-Remote-Address";

    /// <summary>The cookie value that carries <paramref name="key"/> for the host's Data Protection key ring.</summary>
    public static string ProtectSessionKey(IServiceProvider services, byte[] key)
    {
        var protector = services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(AccountSessionDefaults.ProtectorPurpose);
        return WebEncoders.Base64UrlEncode(protector.Protect(key));
    }

    /// <summary>
    /// Sets <c>Connection.RemoteIpAddress</c> from a test-only header, so the per-IP
    /// limiter can be exercised through the in-memory test server, which has no address.
    /// </summary>
    public static void UseTestRemoteAddress(IServiceCollection services)
    {
        services.AddSingleton<IStartupFilter, TestRemoteAddressStartupFilter>();
    }

    public static async Task WaitUntilReadyAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var response = await client.GetAsync("/health/ready", limit.Token);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), limit.Token);
        }
    }

    public static HttpClient CreateRawClient(this TargetWebApplicationFactory factory)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
    }

    /// <summary>
    /// Registers a session for a fixed user in an in-memory store, with an ephemeral Data
    /// Protection provider and the readiness gate held open, and returns the cookie value
    /// that authenticates as that user through the real session handler.
    /// </summary>
    public static string AddSignedInTestSession(
        IServiceCollection services,
        InMemoryBrowserSessionStore store,
        Guid userId,
        string email)
    {
        var protection = AddInMemorySessions(services, store);
        store.Add(userId, email, out var key);
        return WebEncoders.Base64UrlEncode(
            protection.CreateProtector(AccountSessionDefaults.ProtectorPurpose).Protect(key));
    }

    /// <summary>The in-memory session store, an ephemeral key ring, and an open gate; no database.</summary>
    public static IDataProtectionProvider AddInMemorySessions(IServiceCollection services, InMemoryBrowserSessionStore store)
    {
        var protection = new EphemeralDataProtectionProvider();
        services.AddSingleton<IDataProtectionProvider>(protection);
        services.AddSingleton<IBrowserSessionStore>(store);
        services.AddSingleton<ITargetReadinessGate>(OpenTestReadinessGate.Instance);
        Provider.ProviderTestCredentials.Publish(services, protection);
        return protection;
    }

    /// <summary>
    /// Adds <paramref name="cookie"/>'s value as the session cookie to every request that
    /// carries no <c>Cookie</c> header, so tests written around a plain client run signed in.
    /// </summary>
    public static void InjectSessionCookie(IServiceCollection services, SessionCookieHolder cookie)
    {
        services.AddSingleton<IStartupFilter>(new SessionCookieStartupFilter(cookie));
    }

    private sealed class SessionCookieStartupFilter(SessionCookieHolder cookie) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use((context, nextMiddleware) =>
                {
                    if (cookie.Value is { } value && !context.Request.Headers.ContainsKey("Cookie"))
                    {
                        context.Request.Headers.Cookie = $"{SessionCookie}={value}";
                    }

                    return nextMiddleware(context);
                });
                next(app);
            };
        }
    }

    private sealed class TestRemoteAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(static (context, nextMiddleware) =>
                {
                    if (context.Request.Headers.TryGetValue(TestRemoteAddressHeader, out var value) &&
                        IPAddress.TryParse(value, out var address))
                    {
                        context.Connection.RemoteIpAddress = address;
                    }

                    return nextMiddleware(context);
                });
                next(app);
            };
        }
    }
}

/// <summary>
/// One browser: a cookie jar it manages itself (so a test can replay an old cookie),
/// the antiforgery token, and the account calls the SPA makes.
/// </summary>
internal sealed class AccountBrowser(HttpClient client)
{
    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

    public string? AntiforgeryToken { get; set; }

    public Guid? ExpectedUser { get; set; }

    public string? SessionCookie => Cookies.GetValueOrDefault(AccountTestHosts.SessionCookie);

    public string? RemoteAddress { get; set; }

    public string? AcceptLanguage { get; set; }

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(static cookie => $"{cookie.Key}={cookie.Value}")));
        }

        if (RemoteAddress is not null)
        {
            request.Headers.Add(AccountTestHosts.TestRemoteAddressHeader, RemoteAddress);
        }

        if (AcceptLanguage is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", AcceptLanguage);
        }

        var response = await client.SendAsync(request, cancellationToken);
        Capture(response);
        return response;
    }

    public async Task<string> FetchAntiforgeryAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/app-api/account/antiforgery");
        using var response = await SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        AntiforgeryToken = body.RootElement.GetProperty("token").GetString();
        return AntiforgeryToken!;
    }

    public async Task<HttpResponseMessage> PostJsonAsync(
        string path,
        object body,
        CancellationToken cancellationToken,
        bool antiforgery = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        AddProtection(request, antiforgery);
        return await SendDisposingRequestAsync(request, cancellationToken);
    }

    public async Task<HttpResponseMessage> DeleteSessionAsync(CancellationToken cancellationToken, bool antiforgery = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/app-api/account/session");
        AddProtection(request, antiforgery);
        return await SendDisposingRequestAsync(request, cancellationToken);
    }

    public async Task<JsonDocument> SessionAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/app-api/account/session");
        using var response = await SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    public async Task<Guid?> SessionUserAsync(CancellationToken cancellationToken)
    {
        using var session = await SessionAsync(cancellationToken);
        return session.RootElement.GetProperty("authenticated").GetBoolean()
            ? session.RootElement.GetProperty("userId").GetGuid()
            : null;
    }

    public async Task<HttpResponseMessage> RequestAccessAsync(
        string email,
        CancellationToken cancellationToken,
        string? returnUrl = null)
    {
        if (AntiforgeryToken is null)
        {
            await FetchAntiforgeryAsync(cancellationToken);
        }

        return await PostJsonAsync(
            "/app-api/account/access-requests",
            new Dictionary<string, object?> { ["email"] = email, ["returnUrl"] = returnUrl },
            cancellationToken);
    }

    public async Task<HttpResponseMessage> ConsumeAsync(
        string token,
        CancellationToken cancellationToken,
        bool remember = false)
    {
        if (AntiforgeryToken is null)
        {
            await FetchAntiforgeryAsync(cancellationToken);
        }

        return await PostJsonAsync(
            "/app-api/account/magic-links/consume",
            new Dictionary<string, object?> { ["token"] = token, ["remember"] = remember },
            cancellationToken);
    }

    /// <summary>The full SPA flow: request a link, read it from the capture sink, consume it.</summary>
    public async Task<Guid> SignInAsync(
        CapturingAccountMailer mailer,
        string email,
        CancellationToken cancellationToken,
        bool remember = false)
    {
        await FetchAntiforgeryAsync(cancellationToken);
        using (var access = await RequestAccessAsync(email, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using var consumed = await ConsumeAsync(mailer.LatestToken(email), cancellationToken, remember);
        var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(consumed.StatusCode == HttpStatusCode.OK, $"consume returned {(int)consumed.StatusCode}: {body}");
        using var signIn = JsonDocument.Parse(body);
        var userId = signIn.RootElement.GetProperty("userId").GetGuid();

        // The SPA refetches its token after sign-in: the old one was bound to anonymous.
        ExpectedUser = userId;
        await FetchAntiforgeryAsync(cancellationToken);
        return userId;
    }

    private void AddProtection(HttpRequestMessage request, bool antiforgery)
    {
        if (antiforgery && AntiforgeryToken is not null)
        {
            request.Headers.Add("X-XSRF-TOKEN", AntiforgeryToken);
        }

        if (ExpectedUser is { } expected)
        {
            request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
        }
    }

    private async Task<HttpResponseMessage> SendDisposingRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using (request)
        {
            return await SendAsync(request, cancellationToken);
        }
    }

    private void Capture(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var value in values)
        {
            if (!SetCookieHeaderValue.TryParse(value, out var cookie))
            {
                continue;
            }

            var name = cookie.Name.ToString();
            if (cookie.Value.Length == 0 ||
                (cookie.Expires is { } expires && expires <= DateTimeOffset.UtcNow))
            {
                Cookies.Remove(name);
            }
            else
            {
                Cookies[name] = cookie.Value.ToString();
            }
        }
    }
}

/// <summary>Reads a <c>Set-Cookie</c> header for a named cookie.</summary>
internal static class SetCookies
{
    public static SetCookieHeaderValue? Find(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        return values
            .Select(static value => SetCookieHeaderValue.TryParse(value, out var cookie) ? cookie : null)
            .LastOrDefault(cookie => cookie is not null && cookie.Name.Equals(name, StringComparison.Ordinal));
    }

    public static void AssertProtectedSessionCookie(SetCookieHeaderValue cookie, bool remembered)
    {
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal("/", cookie.Path.ToString());
        Assert.False(cookie.Secure);
        Assert.True(cookie.Domain.Length == 0);
        if (remembered)
        {
            Assert.NotNull(cookie.Expires);
            var lifetime = cookie.Expires!.Value - DateTimeOffset.UtcNow;
            Assert.InRange(lifetime, TimeSpan.FromDays(13.9), TimeSpan.FromDays(14));
        }
        else
        {
            Assert.Null(cookie.Expires);
            Assert.Null(cookie.MaxAge);
        }
    }

    /// <summary>The cookie must never carry the raw key: it is DP-protected and longer than a bare key.</summary>
    public static void AssertNotRawKey(string value)
    {
        Assert.True(value.Length > 43, "The session cookie looks like a bare key.");
    }
}
