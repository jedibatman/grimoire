using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Construction;

/// <summary>
/// The lane S services as the app composes them: every interface resolves from the real
/// service container to its production implementation, with the inert fault seam, and a
/// workspace read goes through the real report service.
/// </summary>
[Collection(DeckConstructionPostgreSqlTestGroup.Name)]
public sealed class DeckServicesContainerTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task TheAppContainerResolvesEachServiceAndReadsAWorkspaceThroughTheRealReport()
    {
        await using var host = await CreateAsync(fixture);
        var services = host.Services;

        Assert.Same(NoDeckConstructionFaults.Instance, services.GetRequiredService<IDeckConstructionFaults>());
        Assert.IsType<DeckReportService>(services.GetRequiredService<IDeckReportService>());
        var workspaces = Assert.IsType<DeckWorkspaceReader>(services.GetRequiredService<IDeckWorkspaceReader>());
        var construction = Assert.IsType<DeckConstructionService>(services.GetRequiredService<IDeckConstructionService>());
        var import = Assert.IsType<DeckImportService>(services.GetRequiredService<IDeckImportService>());
        var reader = Assert.IsType<DeckConstructionReader>(services.GetRequiredService<IDeckConstructionReader>());
        var validation = Assert.IsType<DeckCommanderValidationService>(services.GetRequiredService<IDeckCommanderValidation>());

        var owner = await host.NewUserAsync();
        var created = await construction.CreateAsync(owner, new DeckCreateRequest("Container", null, null, "Commander\n1 Krenko, Mob Boss\n\n3 Island"), Cancellation);
        var deckId = Assert.IsType<DeckConstructionOutcome.Created>(created).Workspace.Deck.Id;
        var preview = Assert.IsType<DeckImportPreviewOutcome.Previewed>(await import.PreviewAsync(
            owner,
            deckId,
            DeckImportMode.MergeAdd,
            "1 Mountain"u8.ToArray(),
            DeckImportSource.Text,
            Cancellation)).Preview;
        Assert.IsType<DeckImportApplyOutcome.Applied>(await import.ApplyAsync(
            owner,
            deckId,
            new DeckImportApplyRequest(preview.Mode, preview.SourceText!, preview.DeckFingerprint, preview.PreviewFingerprint),
            Cancellation));

        var workspace = await workspaces.ReadAsync(owner, deckId, Cancellation);

        Assert.NotNull(workspace);
        Assert.Equal(0, host.Reports.Calls);
        var report = Assert.IsType<DeckReport>(workspace.Report);
        Assert.Equal(4, report.TotalRequiredQuantity);
        Assert.Equal(0, report.TotalOwnedQuantity);
        Assert.Equal(4, report.TotalMissingQuantity);
        Assert.All(workspace.Entries, static entry => Assert.NotNull(entry.Card));
        var read = Assert.IsType<DecksResult<DeckConstruction?>.Available>(await reader.ReadAsync(owner, deckId, Cancellation)).Value;
        Assert.Equal(workspace.DeckFingerprint, read!.ContentFingerprint);
        Assert.NotNull(Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
            await validation.ValidateAsync(owner, deckId, Cancellation)).Value);
    }
}
