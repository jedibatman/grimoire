using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Support;

/// <summary>
/// A support manifest that tests register in place of the loader. It is constructed loaded, so
/// its <see cref="EnsureLoadedAsync"/> returns a completed task and it never reads a file. A
/// database-backed host may <see cref="Use"/> a manifest over its catalog fixture once that
/// fixture is in place, before any test code reads it.
/// </summary>
internal sealed class InMemoryCatalogSupportManifest(
    SupportManifest manifest,
    CatalogSupportManifestAvailability availability = CatalogSupportManifestAvailability.Available) : ICatalogSupportManifest
{
    private SupportManifest _manifest = manifest;

    public SupportManifest Manifest => Volatile.Read(ref _manifest);

    public CatalogSupportManifestAvailability Availability { get; } = availability;

    public Task EnsureLoadedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Replaces the held manifest.</summary>
    public void Use(SupportManifest replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        Volatile.Write(ref _manifest, replacement);
    }
}

/// <summary>
/// The support manifests server tests use: the walk fixture manifest
/// (<c>tests/Fixtures/playtest/walks/rules_support_manifest.jsonl</c>), which every web host
/// registers by default, and in-memory manifests over synthetic cards whose rows agree with the
/// cards' live compile.
/// </summary>
internal static class TestSupportManifests
{
    public const string Covered = "covered";
    public const string NotSupported = "not_supported";
    public const string Verified = "verified";

    private static readonly Lazy<SupportManifest> Walk = new(static () =>
    {
        var parse = SupportManifest.Parse(File.ReadLines(PostgreSqlFixture.FixturePath("playtest", "walks", "rules_support_manifest.jsonl")));
        if (parse.Availability != SupportManifestAvailability.Available)
        {
            throw new InvalidOperationException($"The walk fixture manifest is {parse.Availability}.");
        }

        return parse.Manifest;
    });

    /// <summary>The parsed walk fixture manifest: its 48 cards, each <c>verified</c>.</summary>
    public static SupportManifest WalkFixtureManifest => Walk.Value;

    /// <summary>The walk fixture manifest as the process's support manifest.</summary>
    public static InMemoryCatalogSupportManifest WalkFixture() => new(Walk.Value);

    /// <summary>
    /// The row the manifest builder would write for <paramref name="card"/> from its live
    /// compile: <c>covered</c> when the card compiles Complete, <c>not_supported</c> otherwise.
    /// </summary>
    public static SupportManifestRow RowOf(CatalogCardFacts card)
    {
        var row = SupportManifestRows.FromCompilation(card, NotSupported);
        return row.RecordsDigest is null ? row : row with { Tier = Covered };
    }

    /// <summary>A manifest over <paramref name="cards"/>, each row from <see cref="RowOf"/>.</summary>
    public static SupportManifest Over(IEnumerable<CatalogCardFacts> cards) =>
        SupportManifest.FromRows(cards.DistinctBy(static card => card.OracleCardId, StringComparer.Ordinal).Select(RowOf));

    /// <summary>The process's support manifest over <paramref name="cards"/>.</summary>
    public static InMemoryCatalogSupportManifest Covering(IEnumerable<CatalogCardFacts> cards) => new(Over(cards));

    /// <summary>
    /// Points the in-memory manifest <paramref name="services"/> registered at a manifest with a
    /// row for every Oracle card now in the fixture database's catalog, each from its facts as the
    /// Catalog deck card facts contract returns them, mapped as Decks maps them.
    /// </summary>
    public static async Task CoverCatalogAsync(IServiceProvider services, PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(fixture);
        var ids = new List<Guid>();
        await using (var connection = new NpgsqlConnection(fixture.MigratorConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT id FROM public.catalog_oracle_cards", connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        var result = await services.GetRequiredService<ICatalogDeckCards>().GetAsync(ids, [], cancellationToken);
        var cards = Assert.IsType<DeckCatalogCardsResult.Available>(result).Cards.Values
            .Select(static card => DeckCatalogCardFactsMapping.ToCatalogCardFacts(card.Facts));
        Assert.IsType<InMemoryCatalogSupportManifest>(services.GetRequiredService<ICatalogSupportManifest>()).Use(Over(cards));
    }

    /// <summary>The card capability support contract over <paramref name="manifest"/>.</summary>
    public static ICardCapabilitySupport Support(ICatalogSupportManifest manifest) => new CardCapabilitySupport(manifest);

    /// <summary>The card capability support contract over a manifest covering <paramref name="cards"/>.</summary>
    public static ICardCapabilitySupport Support(IEnumerable<CatalogCardFacts> cards) => Support(Covering(cards));
}
