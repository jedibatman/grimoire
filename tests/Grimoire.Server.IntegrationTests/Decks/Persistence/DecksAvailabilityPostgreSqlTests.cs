using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Banlists;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static Grimoire.Server.IntegrationTests.Decks.Persistence.DecksPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// The feature-local deck gate: available only with the marker verified, the <c>decks</c>
/// row naming v1, and the <c>catalog</c> row naming the catalog manifest this build expects.
/// Otherwise the published contracts answer the deck-unavailable result without touching a
/// deck table, the gate logs <c>1804</c>, and the application readiness result is unchanged.
/// </summary>
[Collection(DecksPersistencePostgreSqlTestGroup.Name)]
public sealed class DecksAvailabilityPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string, DecksState, string, string> Unavailable() => new()
    {
        { "decks:v0", DecksState.Incompatible, DecksAvailabilityGate.ShapeIncompatibleReason, DecksAvailabilityGate.DecksShapeObjectClass },
        { "decks:", DecksState.Absent, DecksAvailabilityGate.ShapeAbsentReason, DecksAvailabilityGate.DecksShapeObjectClass },
        { "catalog:v2", DecksState.Incompatible, DecksAvailabilityGate.CatalogShapeIncompatibleReason, DecksAvailabilityGate.CatalogShapeObjectClass },
        { "catalog:", DecksState.Incompatible, DecksAvailabilityGate.CatalogShapeIncompatibleReason, DecksAvailabilityGate.CatalogShapeObjectClass }
    };

    [Fact]
    public async Task AMigratedDatabaseBehindAVerifiedMarkerIsAvailable()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();
        await using var guarded = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation, logs);

        var availability = await guarded.GetRequiredService<IDecksAvailabilityGate>()
            .CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksContractTransport, Cancellation);

        Assert.Equal(new DecksAvailability(DecksState.Available, DecksAvailabilityGate.AvailableReason, DecksAvailabilityGate.NoObjectClass), availability);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1804);
    }

    /// <summary>
    /// A missing or mismatched <c>decks</c> or <c>catalog</c> row makes the gate unavailable,
    /// the banlist reader answers the unavailable result without a deck statement, and one
    /// <c>1804</c> event carries the transport, state, and object class and nothing else.
    /// </summary>
    [Theory]
    [MemberData(nameof(Unavailable))]
    public async Task AMissingOrMismatchedShapeRowMakesDecksUnavailable(
        string arrangement,
        DecksState state,
        string reason,
        string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await LoadBanlistsAsync(fixture, Cancellation);
        await ArrangeAsync(arrangement);
        using var logs = new TestLogCollectorProvider();
        await using var guarded = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation, logs);
        var gate = guarded.GetRequiredService<IDecksAvailabilityGate>();
        var contexts = new RecordingDecksContextFactory(fixture.WebConnectionString);

        var result = await new DeckCommanderBanlistReader(gate, contexts).ReadLatestAsync("commander", Cancellation);

        Assert.Equal(new DecksResult<DeckCommanderBanlistSnapshot?>.Unavailable(state), result);
        Assert.Empty(contexts.Statements);
        var browser = await gate.CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksBrowserTransport, Cancellation);
        Assert.Equal(new DecksAvailability(state, reason, objectClass), browser);

        var events = logs.Entries.Where(static entry => entry.EventId.Id == 1804).ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(
            [("contract", DecksStateTokens.ToToken(state), objectClass), ("app_api", DecksStateTokens.ToToken(state), objectClass)],
            events.Select(static entry => (
                entry.Properties["transport"] as string,
                entry.Properties["state"] as string,
                entry.Properties["objectClass"] as string)));
        Assert.All(events, entry =>
        {
            Assert.Equal(("DecksUnavailable", "decks", "unavailable"), (entry.EventId.Name, entry.Properties["route"] as string, entry.Properties["outcome"] as string));
            Assert.IsType<double>(entry.Properties["elapsedMs"]);
            Assert.Equal(
                ["traceId", "route", "outcome", "transport", "state", "objectClass", "elapsedMs", "{OriginalFormat}"],
                entry.Properties.Keys);
            AssertNoCredentials(fixture, entry);
            Assert.DoesNotContain("Emrakul", entry.SearchableText, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// The same arrangements refuse every other published deck contract through the real
    /// gate: the construction reader, the Commander deck list, and the default validation
    /// form each answer the unavailable result without a deck statement, and each emits one
    /// contract-transport <c>1804</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(Unavailable))]
    public async Task EveryDeckContractRefusesOnAShapeMismatch(
        string arrangement,
        DecksState state,
        string reason,
        string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await LoadBanlistsAsync(fixture, Cancellation);
        await ArrangeAsync(arrangement);
        using var logs = new TestLogCollectorProvider();
        await using var guarded = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation, logs);
        var gate = guarded.GetRequiredService<IDecksAvailabilityGate>();
        var contexts = new RecordingDecksContextFactory(fixture.WebConnectionString);
        var reader = new DeckConstructionReader(gate, contexts);
        var validation = new DeckCommanderValidationService(
            gate,
            contexts,
            new DeckCommanderBanlistReader(gate, contexts),
            guarded.GetRequiredService<ICatalogReadiness>(),
            guarded.GetRequiredService<ICatalogDeckCards>(),
            guarded.GetRequiredService<DeckCommanderValidator>());
        var owner = Guid.NewGuid();
        var deck = Guid.NewGuid();

        Assert.Equal(new DecksResult<DeckConstruction?>.Unavailable(state), await reader.ReadAsync(owner, deck, Cancellation));
        Assert.Equal(
            new DecksResult<IReadOnlyList<DeckSummary>>.Unavailable(state),
            await reader.ListCommanderDecksAsync(owner, Cancellation));
        Assert.Equal(
            new DecksResult<DeckCommanderValidationReport?>.Unavailable(state),
            await validation.ValidateAsync(owner, deck, Cancellation));

        Assert.Empty(contexts.Statements);
        Assert.Equal(new DecksAvailability(state, reason, objectClass), await gate.CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksContractTransport, Cancellation));
        var events = logs.Entries.Where(static entry => entry.EventId.Id == 1804).ToList();
        Assert.Equal(4, events.Count);
        Assert.All(events, entry => Assert.Equal(
            ("contract", DecksStateTokens.ToToken(state), objectClass),
            (entry.Properties["transport"] as string, entry.Properties["state"] as string, entry.Properties["objectClass"] as string)));
    }

    /// <summary>A provider whose one-shot guard has not verified the marker keeps decks unavailable.</summary>
    [Fact]
    public async Task AnUnverifiedMarkerKeepsDecksUnavailable()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await using var unguarded = ServerServices.Create(RuntimeMode.PromoteAdmin, fixture.ServerSettings());

        var availability = await unguarded.GetRequiredService<IDecksAvailabilityGate>()
            .CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksContractTransport, Cancellation);

        Assert.Equal(
            new DecksAvailability(DecksState.Incompatible, DecksAvailabilityGate.MarkerUnverifiedReason, DecksAvailabilityGate.MarkerObjectClass),
            availability);
    }

    [Fact]
    public async Task AnUnmigratedDatabaseIsAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await using var services = ServerServices.Create(RuntimeMode.PromoteAdmin, fixture.ServerSettings());

        var availability = await services.GetRequiredService<IDecksAvailabilityGate>()
            .CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksContractTransport, Cancellation);

        Assert.Equal(
            new DecksAvailability(DecksState.Absent, DecksAvailabilityGate.ShapeAbsentReason, DecksAvailabilityGate.DecksShapeObjectClass),
            availability);
    }

    /// <summary>
    /// The deck shape is not an input to application readiness: <c>/health/ready</c> answers
    /// the same while the <c>decks</c> or <c>catalog</c> row is missing or mismatched, and
    /// the deck gate in the same host reports the feature unavailable.
    /// </summary>
    [Fact]
    public async Task ApplicationReadinessIsUnchangedWhileDecksAreUnavailable()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await using var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            static builder => builder.UseEnvironment(Environments.Development));
        using var client = factory.CreateClient();
        var gate = factory.Services.GetRequiredService<IDecksAvailabilityGate>();
        await WaitUntilReadyAsync(factory);
        var baseline = await ReadinessAsync(client);
        Assert.Equal((HttpStatusCode.OK, "ready"), baseline);
        Assert.True((await gate.CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksBrowserTransport, Cancellation)).IsAvailable);

        foreach (var arrangement in new[] { "decks:v0", "decks:", "catalog:v2", "catalog:" })
        {
            await ArrangeAsync(arrangement);

            // Longer than several readiness polls, so a changed result would have been seen.
            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
            Assert.Equal(baseline, await ReadinessAsync(client));
            Assert.False((await gate.CheckAsync(Infrastructure.Diagnostics.DiagnosticEvents.DecksBrowserTransport, Cancellation)).IsAvailable);

            await fixture.MigrateAsync(Cancellation);
        }
    }

    private async Task ArrangeAsync(string arrangement)
    {
        var (shape, version) = arrangement.Split(':') switch
        {
            [var name, var value] => (name, value.Length == 0 ? null : value),
            _ => throw new ArgumentOutOfRangeException(nameof(arrangement))
        };
        if (shape == "decks")
        {
            await SetDecksRowAsync(fixture, version, Cancellation);
        }
        else
        {
            await fixture.SetCatalogShapeVersionAsMigratorAsync(version, Cancellation);
        }
    }

    private static async Task WaitUntilReadyAsync(GrimoireWebApplicationFactory factory)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var gate = factory.Services.GetRequiredService<IReadinessGate>();
        while (!gate.IsOpen)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), limit.Token);
        }
    }

    private static async Task<(HttpStatusCode Status, string? Body)> ReadinessAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/health/ready", Cancellation);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return (response.StatusCode, body.RootElement.GetProperty("status").GetString());
    }
}
