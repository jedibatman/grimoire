using System.Collections.Concurrent;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The PostgreSQL world: the whole target web host over a freshly reset and migrated
/// fixture database, with the production collection registrations (the real read and
/// mutation services, the real state probe, and the real context factory on the web role).
/// Only authentication changes: the bearer stand-in answers <c>Bearer test-scopes:…</c> as
/// <see cref="TestBearerHandler.UserId"/>, and the in-memory session store signs the browser
/// in as <see cref="CollectionTransportTestHost.SessionUserId"/>, its cookie protected by the
/// host's own database-backed key ring (an ephemeral one would fail the readiness monitor's
/// credential audit). The readiness gate is the real one. The real read and mutation
/// services sit behind decorators that count calls and record owners, so the suites can
/// prove what reached them. Groups are seeded and digested as <c>cards</c> rows through the
/// cluster administrator.
/// </summary>
internal sealed class PostgreSqlCollectionTransportWorld : CollectionTransportWorld
{
    private readonly PostgreSqlFixture fixture;
    private readonly CollectionServiceRecorder recorder = new();
    private readonly TargetWebApplicationFactory factory;
    private readonly InMemoryBrowserSessionStore sessions = new();
    private string? sessionCookie;
    private HttpClient? client;

    private PostgreSqlCollectionTransportWorld(PostgreSqlFixture fixture)
    {
        this.fixture = fixture;
        factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            new Dictionary<string, string?> { ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureTestServices(services =>
                {
                    Decorate<ICollectionReadService>(services, inner => new ObservedCollectionReadService(inner, recorder));
                    Decorate<ICollectionMutationService>(services, inner => new ObservedCollectionMutationService(inner, recorder));
                    services.Configure<AuthenticationOptions>(options =>
                        options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));
                    services.AddSingleton<IBrowserSessionStore>(sessions);
                });
            });
    }

    public override HttpClient Client => client ?? throw new InvalidOperationException("The world is not started.");

    public override int ServiceCalls => recorder.Calls;

    public override IReadOnlyCollection<Guid> ObservedOwners => [.. recorder.Owners];

    /// <summary>
    /// Resets and migrates the fixture database, adds the three owners' <c>users</c> rows
    /// with empty collections, and starts the host.
    /// </summary>
    public static async Task<PostgreSqlCollectionTransportWorld> CreateAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken)
    {
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var world = new PostgreSqlCollectionTransportWorld(fixture);
        try
        {
            await world.AddUsersAsync(cancellationToken);
            world.client = world.factory.CreateRawClient();
            await AccountTestHosts.WaitUntilReadyAsync(world.client, cancellationToken);
            world.sessions.Add(CollectionTransportTestHost.SessionUserId, "collector@example.test", out var key);
            world.sessionCookie = WebEncoders.Base64UrlEncode(world.factory.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(AccountSessionDefaults.ProtectorPurpose)
                .Protect(key));
            return world;
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    public override async Task<AccountBrowser> CreateBrowserAsync(CancellationToken cancellationToken)
    {
        var browser = new AccountBrowser(Client);
        browser.Cookies[AccountTestHosts.SessionCookie] = sessionCookie
            ?? throw new InvalidOperationException("The world is not started.");
        await browser.FetchAntiforgeryAsync(cancellationToken);
        browser.ExpectedUser = SessionOwner;
        return browser;
    }

    public override async Task<Guid> SeedGroupAsync(Guid owner, string name, int copies, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            WITH inserted AS (
                INSERT INTO public.cards (id, game, name, quantity, finish, condition, user_id, inserted_at, updated_at)
                SELECT gen_random_uuid(), 'other', @name, 1, 'nonfoil', 'near_mint', @owner, @at, @at
                FROM generate_series(1, @copies)
                RETURNING id)
            SELECT pg_catalog.min(id::text)::uuid FROM inserted
            """,
            connection);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("copies", copies);
        command.Parameters.AddWithValue("at", NpgsqlTypes.NpgsqlDbType.Timestamp, new DateTime(2026, 1, 1, 0, 0, 0));
        return (Guid)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public override async Task<string> DigestAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT coalesce(string_agg(c::text, E'\n' ORDER BY c.id), '')
            FROM public.cards c
            WHERE c.user_id = @owner
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public override async Task<int> CopyCountAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*)::int FROM public.cards WHERE user_id = @owner", connection);
        command.Parameters.AddWithValue("owner", owner);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Deletes <paramref name="owner"/>'s <c>users</c> row, as an owner deleted between authentication and a write.</summary>
    public async Task DeleteUserAsync(Guid owner, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        await using var command = new NpgsqlCommand("DELETE FROM public.users WHERE id = @owner", connection);
        command.Parameters.AddWithValue("owner", owner);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    public override void Dispose()
    {
        client?.Dispose();
        factory.Dispose();
    }

    private async Task AddUsersAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAdminAsync(cancellationToken);
        foreach (var owner in new[] { BearerOwner, SessionOwner, ForeignOwner })
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
                VALUES (@id, @email, now(), now(), now())
                """,
                connection);
            command.Parameters.AddWithValue("id", owner);
            command.Parameters.AddWithValue("email", $"owner-{owner:N}@example.test");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private async Task<NpgsqlConnection> OpenAdminAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Replaces <typeparamref name="TService"/>'s registration with <paramref name="wrap"/> around the registered implementation.</summary>
    private static void Decorate<TService>(IServiceCollection services, Func<TService, TService> wrap)
        where TService : class
    {
        var registered = services.Last(static descriptor => descriptor.ServiceType == typeof(TService));
        var implementation = registered.ImplementationType
            ?? throw new InvalidOperationException($"{typeof(TService).Name} is not registered by type.");
        services.Remove(registered);
        services.AddSingleton(provider => wrap((TService)ActivatorUtilities.CreateInstance(provider, implementation)));
    }
}

/// <summary>Counts collection service calls and records each owner the endpoints passed.</summary>
internal sealed class CollectionServiceRecorder
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<Guid> Owners { get; } = new();

    public void Record(Guid owner)
    {
        Interlocked.Increment(ref calls);
        Owners.Enqueue(owner);
    }
}

/// <summary>The real read service, recording each call before it runs.</summary>
internal sealed class ObservedCollectionReadService(ICollectionReadService inner, CollectionServiceRecorder recorder)
    : ICollectionReadService
{
    public Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        recorder.Record(ownerId);
        return inner.ListAsync(ownerId, sort, displayLocale, cancellationToken);
    }

    public Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        recorder.Record(ownerId);
        return inner.GetAsync(ownerId, cardId, displayLocale, cancellationToken);
    }
}

/// <summary>The real mutation service, recording each call before it runs.</summary>
internal sealed class ObservedCollectionMutationService(ICollectionMutationService inner, CollectionServiceRecorder recorder)
    : ICollectionMutationService
{
    public Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        recorder.Record(ownerId);
        return inner.CreateAsync(ownerId, card, transport, displayLocale, cancellationToken);
    }

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        recorder.Record(ownerId);
        return inner.UpdateAsync(ownerId, cardId, card, transport, displayLocale, cancellationToken);
    }

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken)
    {
        recorder.Record(ownerId);
        return inner.DeleteAsync(ownerId, cardId, transport, cancellationToken);
    }
}
