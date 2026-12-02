using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestBanlists;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestCards;
using Codes = Grimoire.Server.Features.Decks.Contracts.DeckCommanderValidationCodes;

namespace Grimoire.Server.IntegrationTests.Decks.Validation;

/// <summary>
/// Banlist, catalog readiness, and capability support on explicit inputs, each case arranging
/// its own banlist and readiness state: no snapshot or a completed snapshot, and a full or a
/// partial catalog selection.
/// </summary>
public sealed class CommanderReadinessValidationTests
{
    private static string[] CodesOf(IEnumerable<DeckCommanderValidationIssue> issues) => [.. issues.Select(static issue => issue.Code)];

    /// <summary>A valid Kefnet deck holding Sol Ring and Counterspell.</summary>
    private static CommanderDeckDraft KefnetDeck() => new CommanderDeckDraft()
        .Commander(Kefnet)
        .Entry(Island, 97)
        .Entry(SolRing, 1)
        .Entry(Counterspell, 1);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReadinessSourcesOnlyWarn(bool withSnapshot, bool commanderReady)
    {
        var report = KefnetDeck().Validate(withSnapshot ? Snapshot() : null, commanderReady);

        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        Assert.Empty(report.Errors);
        Assert.Equal(!commanderReady, report.Warnings.Any(static issue => issue.Code == Codes.CatalogReadinessUnverified));
        Assert.Equal(!withSnapshot, report.Warnings.Any(static issue => issue.Code == Codes.BanlistSnapshotMissing));
        Assert.Equal(withSnapshot ? SnapshotId : null, report.Facts.BanlistSnapshotId);
        Assert.Equal(commanderReady, report.Facts.CatalogReady);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BannedCardIsAnErrorOnlyWithASnapshot(bool withSnapshot, bool commanderReady)
    {
        var report = KefnetDeck().Validate(withSnapshot ? Snapshot(Banned(SolRing)) : null, commanderReady);

        if (withSnapshot)
        {
            var issue = Assert.Single(report.Errors);
            Assert.Equal(Codes.BanlistViolation, issue.Code);
            Assert.Equal(IdOf(SolRing), issue.OracleCardId);
            Assert.Equal(SnapshotId, issue.BanlistSnapshotId);
            Assert.Equal("Sol Ring appears in the Commander banlist snapshot.", issue.Message);
            Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
        }
        else
        {
            Assert.Empty(report.Errors);
            Assert.Contains(Codes.BanlistSnapshotMissing, CodesOf(report.Warnings));
            Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        }

        Assert.Equal(!commanderReady, report.Warnings.Any(static issue => issue.Code == Codes.CatalogReadinessUnverified));
    }

    [Fact]
    public void CompiledGrantsDecideUnsupportedWarnings()
    {
        var report = KefnetDeck().Validate(commanderReady: true);

        var unsupported = report.Warnings.Where(static issue => issue.Code == Codes.UnsupportedCardCapabilities).ToList();
        Assert.DoesNotContain(unsupported, static issue => issue.OracleCardId == IdOf(SolRing));
        Assert.DoesNotContain(unsupported, static issue => issue.OracleCardId == IdOf(Counterspell));
        Assert.DoesNotContain(unsupported, static issue => issue.OracleCardId == IdOf(Island));
        var kefnet = Assert.Single(unsupported);
        Assert.Equal(IdOf(Kefnet), kefnet.OracleCardId);
        Assert.Equal("Kefnet the Mindful is not supported by the current capability bundle.", kefnet.Message);
        Assert.Equal([CapabilityUnsupportedReasons.CapabilityNotCovered], kefnet.Reasons!);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", report.Facts.CapabilityBundleVersion);
        Assert.Equal(
            CapabilitySupport.Build([Kefnet, Island, SolRing, Counterspell], CommanderDeckDraft.At).Version,
            report.Facts.CapabilityBundleVersion);
        Assert.True(report.Facts.CatalogReady);
        Assert.DoesNotContain(Codes.CatalogReadinessUnverified, CodesOf(report.Warnings));
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
    }

    [Fact]
    public void PartialCatalogSelectionWarnsThatReadinessIsUnverified()
    {
        var report = new CommanderDeckDraft().Commander(Kefnet).Entry(Island, 99).Validate(commanderReady: false);

        Assert.False(report.Facts.CatalogReady);
        Assert.Equal(Codes.CatalogReadinessUnverified, report.Warnings[0].Code);
        Assert.Equal("Commander validation is running without a full local card catalog.", report.Warnings[0].Message);
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
    }

    [Fact]
    public void UnsupportedCardWarningCarriesTheBundleReasons()
    {
        var typeless = Card("Typeless Card", "Artifact", []) with { PayloadTypeLine = null };

        var report = KefnetDeck().Entry(typeless, 1, "maybeboard").Validate(Snapshot());

        var issue = Assert.Single(report.Warnings, issue => issue.OracleCardId == IdOf(typeless));
        Assert.Equal(Codes.UnsupportedCardCapabilities, issue.Code);
        Assert.Contains(CapabilityUnsupportedReasons.MissingTypeLine, issue.Reasons!);
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
    }

    [Fact]
    public void WarningsFollowTheCheckOrder()
    {
        var withheld = Card("New Card", "Artifact", [], legalities: Legalities());
        var draft = new CommanderDeckDraft()
            .Commander(Kefnet)
            .Entry(Island, 97)
            .Entry(SolRing, 1)
            .Entry(withheld, 1);

        var report = draft.Validate(Snapshot(Entry(Flash, "banned", "unresolved")), commanderReady: false);

        Assert.Equal(
            [
                Codes.CatalogReadinessUnverified,
                Codes.CommanderLegalityUnavailable,
                Codes.BanlistUnresolvedEntries,
                Codes.UnsupportedCardCapabilities,
                Codes.UnsupportedCardCapabilities,
            ],
            CodesOf(report.Warnings));
        // The bundle orders cards by Oracle identifier text; Kefnet's sorts before New Card's.
        Assert.Equal(
            [IdOf(Kefnet), IdOf(withheld)],
            report.Warnings.Skip(3).Select(static issue => issue.OracleCardId!.Value));
    }

    [Fact]
    public void ResolvedBanAppliesToTheCommandZone()
    {
        var report = new CommanderDeckDraft()
            .Commander(Kinnan)
            .Entry(Forest, 99)
            .Validate(Snapshot(Banned(Kinnan)));

        var issue = Assert.Single(report.Errors);
        Assert.Equal((Codes.BanlistViolation, IdOf(Kinnan)), (issue.Code, issue.OracleCardId!.Value));
    }

    [Theory]
    [InlineData("sideboard")]
    [InlineData("maybeboard")]
    public void BannedCardOutsideThePlayableDeckIsNotABan(string section)
    {
        var report = KefnetDeck().Entry(Flash, 1, section).Validate(Snapshot(Banned(Flash)));

        Assert.DoesNotContain(Codes.BanlistViolation, CodesOf(report.Errors));
    }

    [Theory]
    [InlineData("companion_only")]
    [InlineData("restricted")]
    [InlineData("category")]
    [InlineData("unsupported_mechanic")]
    public void CategoryAndConditionalLimitsAreNotGeneralizedIntoBans(string restrictionKind)
    {
        var report = KefnetDeck().Validate(Snapshot(Entry(SolRing, restrictionKind)));

        Assert.Empty(report.Errors);
        Assert.DoesNotContain(Codes.BanlistUnresolvedEntries, CodesOf(report.Warnings));
        Assert.DoesNotContain(Codes.BanlistSnapshotMissing, CodesOf(report.Warnings));
    }

    [Fact]
    public void CompanionOnlyEntryIsNotANormalBan()
    {
        var report = new CommanderDeckDraft()
            .Commander(Kinnan)
            .Entry(Lutri, 1)
            .Entry(Forest, 98)
            .Validate(Snapshot(Entry(Lutri, "companion_only")));

        Assert.DoesNotContain(Codes.BanlistViolation, CodesOf(report.Errors));
    }

    [Theory]
    [InlineData("unresolved")]
    [InlineData("ambiguous")]
    public void UnresolvedOrAmbiguousEntriesWarnWithoutABan(string resolutionStatus)
    {
        var report = KefnetDeck().Validate(Snapshot(
            Entry(SolRing, "banned", resolutionStatus),
            Entry(Counterspell, "banned", resolutionStatus),
            Banned(Flash)));

        Assert.Empty(report.Errors);
        var issue = Assert.Single(report.Warnings, static issue => issue.Code == Codes.BanlistUnresolvedEntries);
        Assert.Equal(2, issue.Count);
        Assert.Equal("The Commander banlist has unresolved entries.", issue.Message);
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
    }

    [Fact]
    public void CategoryOnlyEntryNeitherBansNorCountsAsUnresolved()
    {
        var category = Entry(SolRing, "banned", "category") with { OracleCardId = IdOf(SolRing) };

        var report = KefnetDeck().Validate(Snapshot(category));

        Assert.Empty(report.Errors);
        Assert.DoesNotContain(Codes.BanlistUnresolvedEntries, CodesOf(report.Warnings));
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
    }

    [Theory]
    [InlineData("unresolved")]
    [InlineData("ambiguous")]
    public void UnresolvedEntryNamingADeckCardWarnsWithoutABan(string resolutionStatus)
    {
        var unresolved = Entry(SolRing, "banned", resolutionStatus) with { OracleCardId = IdOf(SolRing) };

        var report = KefnetDeck().Validate(Snapshot(unresolved));

        Assert.Empty(report.Errors);
        var issue = Assert.Single(report.Warnings, static issue => issue.Code == Codes.BanlistUnresolvedEntries);
        Assert.Equal(1, issue.Count);
    }

    [Fact]
    public void BannedEntryWhoseCardLeftTheCatalogBansNothing()
    {
        var orphaned = Banned(SolRing) with { OracleCardId = null };

        var report = KefnetDeck().Validate(Snapshot(orphaned));

        Assert.Empty(report.Errors);
        Assert.DoesNotContain(Codes.BanlistUnresolvedEntries, CodesOf(report.Warnings));
    }
}
