using System.Text.RegularExpressions;
using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Decks.Contracts;
using Codes = Grimoire.Server.Features.Decks.Contracts.DeckCommanderValidationCodes;

namespace Grimoire.Server.Features.Decks.Internal.Validation;

internal sealed partial class DeckCommanderValidator
{
    private const string CommanderFormat = "commander";
    private const string CommanderLegalityKey = "commander";
    private const string LegalStatus = "legal";
    private const string NotLegalStatus = "not_legal";
    private const string MainboardSection = "mainboard";
    private const string SideboardSection = "sideboard";
    private const string MaybeboardSection = "maybeboard";
    private const string PartnerRole = "partner";
    private const string BannedRestriction = "banned";
    private const string ResolvedStatus = "resolved";
    private const int MaxCommanderCount = 2;
    private const long CommanderDeckSize = 100;

    /// <summary>The five colors, in WUBRG order; colorless never counts against a color identity.</summary>
    private static readonly string[] Wubrg = ["W", "U", "B", "R", "G"];

    private static readonly string[] UnresolvedStatuses = ["unresolved", "ambiguous"];

    /// <summary>A line of the generic Partner ability: the word alone or followed by its reminder text.</summary>
    [GeneratedRegex(@"^Partner(?:\s*\(|$)", RegexOptions.CultureInvariant)]
    private static partial Regex GenericPartnerLine();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    /// <summary>
    /// A card in the playable deck: a mainboard entry or a commander. The group key is the
    /// normalized card name the singleton rule groups by; a card with no facts groups alone.
    /// </summary>
    private sealed record PlayableRow(Guid OracleCardId, string Name, string GroupKey, long Quantity, DeckCard? Card);

    /// <summary>One report: the checks in their fixed order, collecting errors and warnings.</summary>
    private sealed class Run
    {
        private readonly DeckConstruction construction;
        private readonly Dictionary<Guid, DeckCard> cards;
        private readonly DeckCommanderBanlistSnapshot? banlistSnapshot;
        private readonly bool commanderReady;
        private readonly CapabilityBundle bundle;
        private readonly List<DeckConstructionEntry> entries;
        private readonly List<DeckConstructionCommander> commanders;
        private readonly List<PlayableRow> playableRows;
        private readonly List<PlayableRow> playableCards;
        private readonly List<string> combinedColorIdentity;
        private readonly List<DeckCommanderValidationIssue> errors = [];
        private readonly List<DeckCommanderValidationIssue> warnings = [];

        public Run(
            DeckConstruction construction,
            Dictionary<Guid, DeckCard> cards,
            DeckCommanderBanlistSnapshot? banlistSnapshot,
            bool commanderReady,
            CapabilityBundle bundle)
        {
            this.construction = construction;
            this.cards = cards;
            this.banlistSnapshot = banlistSnapshot;
            this.commanderReady = commanderReady;
            this.bundle = bundle;

            // The construction promises no entry order, so the report fixes one.
            entries =
            [
                .. construction.Entries
                    .OrderBy(static entry => SectionRank(entry.Section))
                    .ThenBy(static entry => entry.Section, StringComparer.Ordinal)
                    .ThenBy(static entry => entry.OracleCardId)
                    .ThenBy(static entry => entry.CatalogPrintId)
                    .ThenBy(static entry => entry.Id),
            ];
            commanders =
            [
                .. construction.Commanders
                    .OrderBy(static commander => commander.Position)
                    .ThenBy(static commander => commander.InsertedAt)
                    .ThenBy(static commander => commander.Id),
            ];
            playableRows =
            [
                .. entries
                    .Where(static entry => entry.Section == MainboardSection)
                    .Select(entry => Playable(entry.OracleCardId, entry.Quantity)),
                .. commanders.Select(commander => Playable(commander.OracleCardId, 1)),
            ];
            playableCards = [.. playableRows.DistinctBy(static row => row.OracleCardId)];
            combinedColorIdentity = ColorSorted(commanders
                .Select(commander => CardOf(commander.OracleCardId))
                .OfType<DeckCard>()
                .SelectMany(static card => card.Snapshot.ColorIdentity)
                .Where(Wubrg.Contains));
        }

        public DeckCommanderValidationReport Report()
        {
            var mainboardQuantity = SectionQuantity(MainboardSection);
            var sideboardQuantity = SectionQuantity(SideboardSection);
            var totalPlayableQuantity = mainboardQuantity + commanders.Count;

            CheckCatalogReadiness();
            CheckFormat();
            CheckCommanderCount();
            CheckCommanderPair();
            CheckDeckSize(totalPlayableQuantity);
            CheckSideboard(sideboardQuantity);
            CheckCommandZoneSeparation();
            CheckCommanderEligibility();
            CheckSingleton();
            CheckColorIdentity();
            CheckCommanderLegality();
            CheckBanlist();
            CheckCapabilitySupport();

            return new DeckCommanderValidationReport(
                errors.Count == 0 ? DeckCommanderValidationStatus.Valid : DeckCommanderValidationStatus.Invalid,
                errors,
                warnings,
                new DeckCommanderValidationFacts(
                    commanders.Count,
                    mainboardQuantity,
                    sideboardQuantity,
                    SectionQuantity(MaybeboardSection),
                    totalPlayableQuantity,
                    combinedColorIdentity,
                    banlistSnapshot?.Id,
                    bundle.Version,
                    commanderReady));
        }

        private void CheckCatalogReadiness()
        {
            if (!commanderReady)
            {
                warnings.Add(Issue(Codes.CatalogReadinessUnverified, "Commander validation is running without a full local card catalog."));
            }
        }

        private void CheckFormat()
        {
            if (construction.Format != CommanderFormat)
            {
                errors.Add(Issue(Codes.FormatNotCommander, "Commander validation only applies to Commander decks.") with
                {
                    Format = construction.Format,
                });
            }
        }

        private void CheckCommanderCount()
        {
            if (commanders.Count == 0)
            {
                errors.Add(Issue(Codes.CommanderMissing, "Select at least one commander."));
            }
            else if (commanders.Count > MaxCommanderCount)
            {
                errors.Add(Issue(Codes.TooManyCommanders, "Commander validation currently supports up to two commanders.") with
                {
                    CommanderCount = commanders.Count,
                });
            }
        }

        /// <summary>Two commanders pass only as two generic Partner cards designated with the partner role.</summary>
        private void CheckCommanderPair()
        {
            if (commanders is not [var first, var second] || (GenericPartner(first) && GenericPartner(second)))
            {
                return;
            }

            errors.Add(Issue(
                Codes.CommanderPairNotSupported,
                "Two commanders are supported only when both have the partner role and the generic Partner ability.") with
            {
                Roles = [first.Role, second.Role],
            });
        }

        private bool GenericPartner(DeckConstructionCommander commander) =>
            commander.Role == PartnerRole &&
            CardOf(commander.OracleCardId)?.Facts.OracleText is { } oracleText &&
            oracleText.Split('\n').Any(static line => GenericPartnerLine().IsMatch(line.Trim()));

        private void CheckDeckSize(long totalPlayableQuantity)
        {
            if (totalPlayableQuantity != CommanderDeckSize)
            {
                errors.Add(Issue(Codes.InvalidDeckSize, "Commander decks must contain 100 playable cards including commanders.") with
                {
                    TotalPlayableQuantity = totalPlayableQuantity,
                });
            }
        }

        private void CheckSideboard(long sideboardQuantity)
        {
            if (sideboardQuantity != 0)
            {
                errors.Add(Issue(Codes.SideboardNotAllowed, "Commander validation excludes sideboard cards from the playable deck.") with
                {
                    SideboardQuantity = sideboardQuantity,
                });
            }
        }

        /// <summary>A commander's Oracle card in any entry section, once per entry.</summary>
        private void CheckCommandZoneSeparation()
        {
            var commanderIds = commanders.Select(static commander => commander.OracleCardId).ToHashSet();
            foreach (var entry in entries.Where(entry => commanderIds.Contains(entry.OracleCardId)))
            {
                errors.Add(Issue(Codes.CommanderInDeckEntries, "Commander cards must not also appear in deck entries.") with
                {
                    OracleCardId = entry.OracleCardId,
                    Section = entry.Section,
                    Quantity = entry.Quantity,
                });
            }
        }

        private void CheckCommanderEligibility()
        {
            foreach (var commander in commanders)
            {
                switch (CardOf(commander.OracleCardId))
                {
                    case { Snapshot.IsCommanderEligible: true }:
                        break;
                    case { } card:
                        errors.Add(Issue(Codes.CommanderNotEligible, $"{card.Snapshot.Name} is not currently recognized as commander-eligible.") with
                        {
                            OracleCardId = commander.OracleCardId,
                        });
                        break;
                    default:
                        errors.Add(Issue(Codes.CommanderCatalogMissing, "Commander catalog data is missing.") with
                        {
                            OracleCardId = commander.OracleCardId,
                        });
                        break;
                }
            }
        }

        /// <summary>Playable rows grouped by normalized name, in name order; only Basic Lands repeat.</summary>
        private void CheckSingleton()
        {
            var groups = playableRows
                .GroupBy(static row => row.GroupKey, StringComparer.Ordinal)
                .OrderBy(static group => group.Key, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var totalQuantity = group.Sum(static row => row.Quantity);
                if (totalQuantity <= 1 || group.All(static row => row.Card?.Snapshot.IsBasicLand == true))
                {
                    continue;
                }

                errors.Add(Issue(Codes.SingletonViolation, "Commander decks can only include one copy of nonbasic cards.") with
                {
                    Name = group.First().Name,
                    Quantity = totalQuantity,
                });
            }
        }

        private void CheckColorIdentity()
        {
            foreach (var row in playableCards)
            {
                if (row.Card is not { Snapshot: var snapshot })
                {
                    errors.Add(Issue(Codes.CatalogSnapshotMissing, "Catalog snapshot data is missing.") with
                    {
                        OracleCardId = row.OracleCardId,
                    });
                    continue;
                }

                if (OutsideIdentity(snapshot.ColorIdentity) is { Count: > 0 } colors)
                {
                    errors.Add(Issue(Codes.ColorIdentityViolation, $"{row.Name} is outside the commanders' color identity.") with
                    {
                        OracleCardId = row.OracleCardId,
                        Colors = colors,
                    });
                }

                if (snapshot.IsBasicLand && OutsideIdentity(snapshot.ProducedManaColors) is { Count: > 0 } produced)
                {
                    errors.Add(Issue(Codes.BasicLandColorViolation, $"{row.Name} can produce mana outside the commanders' color identity.") with
                    {
                        OracleCardId = row.OracleCardId,
                        Colors = produced,
                    });
                }
            }
        }

        /// <summary>A card legal in Commander passes; an empty legality map is unavailable, not an error.</summary>
        private void CheckCommanderLegality()
        {
            foreach (var row in playableCards)
            {
                if (row.Card is not { Snapshot.Legalities: var legalities })
                {
                    continue;
                }

                var hasStatus = legalities.TryGetValue(CommanderLegalityKey, out var status);
                if (hasStatus && status == LegalStatus)
                {
                    continue;
                }

                if (legalities.Count == 0)
                {
                    warnings.Add(Issue(Codes.CommanderLegalityUnavailable, $"Commander legality is unavailable for {row.Name}.") with
                    {
                        OracleCardId = row.OracleCardId,
                    });
                    continue;
                }

                var legality = hasStatus && status is not null ? status : NotLegalStatus;
                errors.Add(Issue(Codes.CommanderLegalityViolation, $"{row.Name} is {legality} in Commander.") with
                {
                    OracleCardId = row.OracleCardId,
                    Legality = legality,
                });
            }
        }

        /// <summary>
        /// Only a resolved <c>banned</c> entry bans a playable card. Unresolved and ambiguous
        /// entries warn; category and conditional restrictions are not evaluated.
        /// </summary>
        private void CheckBanlist()
        {
            if (banlistSnapshot is null)
            {
                warnings.Add(Issue(Codes.BanlistSnapshotMissing, "No Commander banlist snapshot is available."));
                return;
            }

            var unresolvedCount = banlistSnapshot.Entries.Count(static entry => UnresolvedStatuses.Contains(entry.ResolutionStatus));
            var bannedIds = banlistSnapshot.Entries
                .Where(static entry => entry.ResolutionStatus == ResolvedStatus && entry.RestrictionKind == BannedRestriction)
                .Select(static entry => entry.OracleCardId)
                .OfType<Guid>()
                .ToHashSet();

            if (unresolvedCount > 0)
            {
                warnings.Add(Issue(Codes.BanlistUnresolvedEntries, "The Commander banlist has unresolved entries.") with
                {
                    Count = unresolvedCount,
                });
            }

            foreach (var row in playableCards.Where(row => bannedIds.Contains(row.OracleCardId)))
            {
                errors.Add(Issue(Codes.BanlistViolation, $"{row.Name} appears in the Commander banlist snapshot.") with
                {
                    OracleCardId = row.OracleCardId,
                    BanlistSnapshotId = banlistSnapshot.Id,
                });
            }
        }

        /// <summary>One warning per construction card the bundle does not support, in bundle order.</summary>
        private void CheckCapabilitySupport()
        {
            foreach (var oracleCardId in bundle.UnsupportedCardIds)
            {
                var capability = bundle.CardsByOracleId[oracleCardId];
                warnings.Add(Issue(Codes.UnsupportedCardCapabilities, $"{capability.Name} is not supported by the current capability bundle.") with
                {
                    OracleCardId = Guid.Parse(capability.OracleCardId),
                    Reasons = [.. capability.UnsupportedReasons],
                });
            }
        }

        private PlayableRow Playable(Guid oracleCardId, long quantity)
        {
            var card = CardOf(oracleCardId);
            return card is null
                ? new PlayableRow(oracleCardId, oracleCardId.ToString("D"), $"\0{oracleCardId:D}", quantity, null)
                : new PlayableRow(oracleCardId, card.Snapshot.Name, NormalizeName(card.Snapshot.Name), quantity, card);
        }

        private DeckCard? CardOf(Guid oracleCardId) => cards.GetValueOrDefault(oracleCardId);

        private long SectionQuantity(string section) =>
            entries.Where(entry => entry.Section == section).Sum(static entry => (long)entry.Quantity);

        private List<string> OutsideIdentity(IEnumerable<string> colors) =>
            [.. colors.Where(color => Wubrg.Contains(color) && !combinedColorIdentity.Contains(color))];
    }

    /// <summary>The deck's section order: mainboard, sideboard, maybeboard, then any other token.</summary>
    private static int SectionRank(string section) => section switch
    {
        MainboardSection => 0,
        SideboardSection => 1,
        MaybeboardSection => 2,
        _ => 3,
    };

    private static DeckCommanderValidationIssue Issue(string code, string message) => new() { Code = code, Message = message };

    private static string NormalizeName(string name) =>
        Whitespace().Replace(name.Trim().ToLowerInvariant(), " ");

    private static List<string> ColorSorted(IEnumerable<string> colors) =>
        [.. colors.Distinct(StringComparer.Ordinal).OrderBy(color => Array.IndexOf(Wubrg, color))];
}
