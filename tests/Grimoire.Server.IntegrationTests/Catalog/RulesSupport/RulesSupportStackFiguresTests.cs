using System.Globalization;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The figures the rules support pages show over a real catalog (report-engine-coverage task
/// 7.3), read through <see cref="RulesSupportReadService"/>, the one read both transports serve,
/// against the database <see cref="RulesSupportSnapshotBudgetTests.ConnectionVariable"/> names,
/// with the committed seed manifest. Explicit and read-only: it prints the manifest header's tier
/// counts, three formats' counts, and three cards' details for the design's evidence.
/// </summary>
public sealed class RulesSupportStackFiguresTests
{
    private const string Locale = "en-US";

    private static readonly string[] Formats = ["commander", "modern", "standard"];

    private static readonly (string Name, Guid OracleId)[] Cards =
    [
        ("Lightning Bolt", Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070")),
        ("Llanowar Elves", Guid.Parse("68954295-54e3-4303-a6bc-fc4547a4e3a3")),
        ("Atraxa, Praetors' Voice", Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb")),
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task TheStackFiguresAreRecorded()
    {
        var manifest = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath)).Manifest;
        Assert.True(manifest.IsAvailable);
        Write($"manifest header: {File.ReadLines(RulesSupportSeed.ManifestPath).First()}");

        await using var services = await ServicesAsync(manifest);
        var reads = services.GetRequiredService<RulesSupportReadService>();

        var formats = Assert.IsType<RulesSupportAnswer<CatalogRulesSupportFormatsResponse>.Found>(
            await reads.GetFormatsAsync(Locale, Cancellation)).Value.Data;
        Write($"provenance: {formats.Provenance}");
        foreach (var format in formats.Formats)
        {
            var marker = Formats.Contains(format.Key, StringComparer.Ordinal) ? "*" : " ";
            Write($"{marker} {format.Key}: legal {format.LegalCards}, covered {format.CoveredCards}, verified {format.VerifiedCards}, not supported {format.NotSupportedCards}, stale {format.StaleCards}, not assessed {format.NotAssessedCards}");
            Assert.Equal(format.LegalCards, format.CoveredCards + format.NotSupportedCards + format.StaleCards + format.NotAssessedCards);
        }

        foreach (var (name, oracleId) in Cards)
        {
            var card = Assert.IsType<RulesSupportAnswer<CatalogCardRulesSupportResponse>.Found>(
                await reads.GetCardAsync(oracleId, Locale, Cancellation)).Value.Data;
            Assert.Equal(name, card.Name);
            Write($"{card.Name}: tier {card.Tier}, assessment {card.Assessment}, outcome {card.Outcome?.ToString() ?? "none"}, catalog blocker {card.CatalogBlocker?.Code ?? "none"}, tier reasons {card.TierReasons.Count}, blockers [{string.Join(", ", card.Blockers.Select(static blocker => blocker.Key))}], faces {card.Faces.Count}");
        }
    }

    /// <summary>A guarded provider whose support manifest is the committed seed manifest.</summary>
    private static Task<ServiceProvider> ServicesAsync(SupportManifest manifest)
    {
        var connection = Environment.GetEnvironmentVariable(RulesSupportSnapshotBudgetTests.ConnectionVariable);
        Assert.False(string.IsNullOrWhiteSpace(connection), $"set {RulesSupportSnapshotBudgetTests.ConnectionVariable} to the web role's connection string.");
        return ServerServices.CreateGuardedAsync(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = connection,
                ["Platform:WebRole"] = PostgreSqlFixture.WebRole
            },
            Cancellation,
            afterProduction: services =>
            {
                services.RemoveAll<ICatalogSupportManifest>();
                services.AddSingleton<ICatalogSupportManifest>(new InMemoryCatalogSupportManifest(manifest));
            });
    }

    private static void Write(FormattableString line) =>
        TestContext.Current.TestOutputHelper?.WriteLine(line.ToString(CultureInfo.InvariantCulture));
}
