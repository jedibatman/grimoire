namespace Grimoire.Server.IntegrationTests.Harness;

/// <summary>
/// How long each integration test collection of 10 seconds or more takes in a full
/// <c>pnpm validate</c> run, in seconds rounded to 5, keyed as
/// <see cref="LongestFirstCollectionOrderer.Key"/> names them. A stale weight only changes when
/// a collection starts. Refresh the table from <c>pnpm validate:history --collection-weights</c>
/// when the validate summary's slowest collections drift from it.
/// </summary>
internal static class CollectionWeights
{
    // Seeded from five gate-shaped runs: the median of three runs on main at 730a7903 and two
    // earlier runs on 2026-12-03. The accounts split's two collections take the 14:25 run's
    // times, the one run that had them.
    public static IReadOnlyDictionary<string, int> Seconds { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["accounts-postgresql"] = 460,
        ["accounts-external-postgresql"] = 370,
        ["accounts-provider-postgresql"] = 370,
        ["Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests"] = 345,
        ["analytics-persistence-postgresql"] = 345,
        ["collection-domain-postgresql"] = 330,
        ["decks-persistence-postgresql"] = 290,
        ["playtesting-persistence-postgresql"] = 280,
        ["operations-postgresql"] = 270,
        ["persistence-postgresql"] = 255,
        ["playtesting-commands-postgresql"] = 225,
        ["analytics-dashboard-postgresql"] = 220,
        ["catalog-operations-postgresql"] = 205,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpAuthorizationTests"] = 150,
        ["analytics-events-postgresql"] = 150,
        ["Grimoire.Server.IntegrationTests.Catalog.CatalogTransportContractTests"] = 130,
        ["Grimoire.Server.IntegrationTests.Diagnostics.HealthEndpointTests"] = 130,
        ["analytics-capture-postgresql"] = 130,
        ["catalog-shape-postgresql"] = 130,
        ["Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportOutcomeTests"] = 105,
        ["Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportUploadTests"] = 105,
        ["playtesting-glossary-postgresql"] = 100,
        ["Grimoire.Server.IntegrationTests.Collection.CollectionTransportContractTests"] = 95,
        ["Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportRouteContractTests"] = 85,
        ["Grimoire.Server.IntegrationTests.Http.ApiDocumentationTests"] = 80,
        ["analytics-entitlement-postgresql"] = 80,
        ["analytics-usage-postgresql"] = 80,
        ["Grimoire.Server.IntegrationTests.Accounts.AccountHttpBoundaryTests"] = 75,
        ["collection-shape-postgresql"] = 75,
        ["deck-import-http-postgresql"] = 75,
        ["Grimoire.Server.IntegrationTests.Collection.Import.CollectionImportTransportTests"] = 65,
        ["Grimoire.Server.IntegrationTests.Http.SpaHostingTests"] = 55,
        ["catalog-read-postgresql"] = 55,
        ["deck-catalog-postgresql"] = 55,
        ["playtesting-coverage-postgresql"] = 55,
        ["Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportReferenceDataTests"] = 50,
        ["Grimoire.Server.IntegrationTests.Accounts.ExternalSignInBoundaryTests"] = 40,
        ["Grimoire.Server.IntegrationTests.Collection.CollectionTransportOutcomeTests"] = 40,
        ["Grimoire.Server.IntegrationTests.Http.BoundaryFallbackTests"] = 40,
        ["Grimoire.Server.IntegrationTests.Playtesting.Game.PlaytestWalkAzoriusTests"] = 40,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpConcurrencyTests"] = 40,
        ["deck-construction-postgresql"] = 40,
        ["Grimoire.Server.IntegrationTests.Collection.CollectionIdorInMemoryTests"] = 35,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpCommandTests"] = 35,
        ["playtesting-readiness-postgresql"] = 30,
        ["Grimoire.Server.IntegrationTests.Catalog.PublicApiSurfaceTests"] = 25,
        ["Grimoire.Server.IntegrationTests.Playtesting.Game.PlaytestWalkGruulTests"] = 25,
        ["Grimoire.Server.IntegrationTests.Playtesting.Game.PlaytestWalkRakdosTests"] = 25,
        ["Grimoire.Server.IntegrationTests.Playtesting.Game.PlaytestWalkSimicTests"] = 25,
        ["deck-concurrency-postgresql"] = 25,
        ["deck-import-postgresql"] = 25,
        ["Grimoire.Server.IntegrationTests.Accounts.AccountPasswordVerifierTests"] = 20,
        ["Grimoire.Server.IntegrationTests.Catalog.BootstrapRetirementTests"] = 20,
        ["Grimoire.Server.IntegrationTests.Catalog.Ingestion.CatalogSeedImportTests"] = 20,
        ["Grimoire.Server.IntegrationTests.Collection.CollectionRoundTripInMemoryTests"] = 15,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpRedactionTests"] = 15,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpRestartLossTests"] = 15,
        ["Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpStartTests"] = 15,
        ["catalog-keywords-postgresql"] = 15,
        ["decks-catalog-replacement-postgresql"] = 15,
        ["Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportSeedManifestRouteTests"] = 10,
    };
}
