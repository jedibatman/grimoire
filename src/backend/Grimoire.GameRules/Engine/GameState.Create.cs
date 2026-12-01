using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// Game creation: seat validation, zone building from seat cards and their capabilities, the setup
/// shuffle, opening hands, and the initial bookkeeping.
/// </summary>
public sealed partial record GameState
{
    private const long CommanderSeatCount = 4;
    private const long OpeningHandSize = 7;

    private static readonly ImmutableSortedSet<string> BasicLandNames =
        SortedKeyed.SetFrom([
            "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes",
            "Snow-Covered Plains", "Snow-Covered Island", "Snow-Covered Swamp",
            "Snow-Covered Mountain", "Snow-Covered Forest", "Snow-Covered Wastes",
        ]);

    /// <summary>
    /// Creates a game, or returns the first seat, format, or seed problem. Every string in the seed,
    /// the seats, and the bundle must be valid UTF-16, so nothing malformed reaches a hash.
    /// </summary>
    internal static RulesResult<GameState> Create(SnapshotBundle bundle, Format format, ImmutableArray<Seat> seats, string seed)
    {
        if (seed.Length == 0)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidSeed);
        }

        if (Format.FromName(format.Name) is not { } commander ||
            !CanonicalWriter.IsValidText(seed) ||
            !IsWellFormed(seats) ||
            bundle.TryDigest() is not { } digest)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        return ValidateSeats(seats).Then(playerIds => RulesResult.Success(Build(bundle, digest, commander, seats, playerIds, seed)));
    }

    private static bool IsWellFormed(ImmutableArray<Seat> seats) =>
        !seats.IsDefault &&
        seats.All(static seat => seat is not null &&
                                 seat.PlayerId is not "" &&
                                 CanonicalWriter.IsValidText(seat.PlayerId) &&
                                 IsWellFormed(seat.Library) && IsWellFormed(seat.Commanders) && IsWellFormed(seat.Battlefield));

    private static bool IsWellFormed(ImmutableArray<SeatCard> cards) =>
        !cards.IsDefault && cards.All(static card => card is not null && !string.IsNullOrEmpty(card.CardId) && HasValidText(card));

    private static bool HasValidText(SeatCard card) =>
        CanonicalWriter.IsValidText(card.CardId) &&
        CanonicalWriter.IsValidText(card.Name) &&
        CanonicalWriter.IsValidText(card.CommanderDesignationId) &&
        CanonicalWriter.IsValidText(card.AttachedToId) &&
        (card.Characteristics is not { } characteristics || CanonicalWriter.IsValidText(characteristics));

    /// <summary>Returns the player identifiers in seat order, or the first Commander seat problem.</summary>
    private static RulesResult<ImmutableArray<string>> ValidateSeats(ImmutableArray<Seat> seats)
    {
        if (seats.Length != CommanderSeatCount)
        {
            return RulesResult.Failure<ImmutableArray<string>>(RulesErrorCodes.InvalidCommanderSeatCount, seats.Length);
        }

        ImmutableArray<string> playerIds = [.. seats.Select(static (seat, index) => PlayerIdOf(seat, index))];
        if (playerIds.Distinct(StringComparer.Ordinal).Count() != playerIds.Length)
        {
            return RulesResult.Failure<ImmutableArray<string>>(RulesErrorCodes.DuplicatePlayerId);
        }

        var designationIds = seats
            .SelectMany((seat, seatIndex) => seat.Commanders.Select((card, index) => CommanderDesignationIdOf(card, playerIds[seatIndex], index)))
            .ToImmutableArray();
        if (designationIds.Distinct(StringComparer.Ordinal).Count() != designationIds.Length)
        {
            return RulesResult.Failure<ImmutableArray<string>>(RulesErrorCodes.DuplicateCommanderDesignationId);
        }

        for (var index = 0; index < seats.Length; index++)
        {
            var libraryCardIds = SortedKeyed.SetFrom(seats[index].Library.Select(static card => card.CardId));
            if (seats[index].Commanders.FirstOrDefault(card => libraryCardIds.Contains(card.CardId)) is { } duplicate)
            {
                return RulesResult.Failure<ImmutableArray<string>>(
                    RulesErrorCodes.CommanderInLibrary,
                    RulesValue.Map([("player_id", playerIds[index]), ("card_id", duplicate.CardId)]));
            }
        }

        return RulesResult.Success(playerIds);
    }

    private static GameState Build(
        SnapshotBundle bundle,
        string digest,
        Format format,
        ImmutableArray<Seat> seats,
        ImmutableArray<string> playerIds,
        string seed)
    {
        var players = SortedKeyed.Builder<PlayerState>();
        for (var index = 0; index < seats.Length; index++)
        {
            var seat = seats[index];
            var playerId = playerIds[index];
            var library = ShuffleLibrary(BuildZone(bundle, playerId, Zone.Library, seat.Library), seed, SeededRank.SetupScope, playerId);
            var (rest, hand) = DrawOpeningHand(library, OpeningHandSize);
            players.Add(playerId, new PlayerState
            {
                Id = playerId,
                SeatIndex = index,
                Life = seat.Life ?? format.StartingLife ?? 0,
                Zones = new PlayerZones
                {
                    Library = rest,
                    Hand = hand,
                    Battlefield = BuildZone(bundle, playerId, Zone.Battlefield, seat.Battlefield),
                    Command = BuildZone(bundle, playerId, Zone.Command, seat.Commanders),
                },
            });
        }

        var firstPlayerId = playerIds[0];
        var designationIds = players.Values.SelectMany(static player => player.Zones.Command)
            .Select(static card => card.CommanderDesignationId)
            .OfType<string>()
            .ToImmutableArray();
        var zeroByDesignation = SortedKeyed.From(designationIds.Select(static id => KeyValuePair.Create(id, 0L)));

        var game = new GameState
        {
            SnapshotBundle = bundle,
            SnapshotDigest = digest,
            Format = format,
            Seats = seats,
            Seed = seed,
            Status = GameStatus.Waiting,
            Turn = new TurnState { Number = 1, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep },
            ActivePlayerId = firstPlayerId,
            Players = players.ToImmutable(),
            TurnOrder = playerIds,
            PriorityPlayerId = firstPlayerId,
            ManaPools = SortedKeyed.From(playerIds.Select(static id => KeyValuePair.Create(id, new ManaPool()))),
            Setup = new SetupState
            {
                Phase = SetupPhase.Mulligans,
                StartingPlayerId = firstPlayerId,
                OpeningHandSize = OpeningHandSize,
                MulligansTaken = SortedKeyed.From(playerIds.Select(static id => KeyValuePair.Create(id, 0L))),
                BottomCounts = SortedKeyed.From(playerIds.Select(static id => KeyValuePair.Create(id, 0L))),
            },
            Combat = new CombatState { Phase = CombatPhase.None },
            Commander = new CommanderState
            {
                Tax = zeroByDesignation,
                Casts = zeroByDesignation,
                Damage = SortedKeyed.From(playerIds.Select(id => KeyValuePair.Create(id, zeroByDesignation))),
            },
        };

        return game.AppendEvent(
            GameEventTypes.GameStarted,
            firstPlayerId,
            null,
            null,
            RulesValue.Map(
            [
                ("format", format.Name),
                ("seed", seed),
                ("snapshot_digest", digest),
                ("turn_order", RulesValue.List(playerIds.Select(static id => (RulesValue)id))),
                ("opening_hand_size", OpeningHandSize),
            ]),
            EventCause.Setup(null));
    }

    private static string PlayerIdOf(Seat seat, int index) =>
        seat.PlayerId ?? "p" + (index + 1).ToString(CultureInfo.InvariantCulture);

    private static string CommanderDesignationIdOf(SeatCard card, string playerId, int index) =>
        card.CommanderDesignationId ?? playerId + ":commander:" + index.ToString(CultureInfo.InvariantCulture);

    private static ImmutableArray<GameObject> BuildZone(SnapshotBundle bundle, string playerId, Zone zone, ImmutableArray<SeatCard> cards) =>
    [
        .. cards.Select((card, index) => new GameObject
        {
            Id = playerId + ":" + CanonicalNames.Of(zone) + ":" + index.ToString(CultureInfo.InvariantCulture),
            CardId = card.CardId,
            Name = card.Name,
            OwnerId = playerId,
            ControllerId = playerId,
            Zone = zone,
            CommanderDesignationId = zone == Zone.Command ? CommanderDesignationIdOf(card, playerId, index) : card.CommanderDesignationId,
            AttachedToId = zone == Zone.Battlefield ? card.AttachedToId : null,
            Characteristics = Merge(card.Characteristics, CapabilityOf(bundle, card.CardId)),
        }),
    ];

    private static CardCapability? CapabilityOf(SnapshotBundle bundle, string cardId) =>
        bundle.Capabilities is { } capabilities && capabilities.CardsByOracleId.TryGetValue(cardId, out var capability) ? capability : null;

    /// <summary>
    /// Merges seat-supplied characteristics with those derived from the card's capability. A value
    /// the seat supplies wins: a set flag, a non-null value, or a non-empty list.
    /// </summary>
    private static ObjectCharacteristics Merge(ObjectCharacteristics? supplied, CardCapability? capability)
    {
        var derived = Derive(capability);
        if (supplied is null)
        {
            return derived;
        }

        return new ObjectCharacteristics
        {
            CapabilitySupportStatus = supplied.CapabilitySupportStatus ?? derived.CapabilitySupportStatus,
            Capability = supplied.Capability ?? derived.Capability,
            UnsupportedReasons = Either(supplied.UnsupportedReasons, derived.UnsupportedReasons),
            TypeLine = supplied.TypeLine ?? derived.TypeLine,
            Supertypes = Either(supplied.Supertypes, derived.Supertypes),
            CardTypes = Either(supplied.CardTypes, derived.CardTypes),
            Subtypes = Either(supplied.Subtypes, derived.Subtypes),
            ColorIdentity = Either(supplied.ColorIdentity, derived.ColorIdentity),
            Keywords = Either(supplied.Keywords, derived.Keywords),
            Abilities = Either(supplied.Abilities, derived.Abilities),
            Effects = Either(supplied.Effects, derived.Effects),
            IsCastable = supplied.IsCastable || derived.IsCastable,
            SpellTiming = supplied.SpellTiming ?? derived.SpellTiming,
            ManaCost = supplied.ManaCost ?? derived.ManaCost,
            IsLand = supplied.IsLand || derived.IsLand,
            IsBasicLand = supplied.IsBasicLand || derived.IsBasicLand,
            IsCreature = supplied.IsCreature || derived.IsCreature,
            Power = supplied.Power ?? derived.Power,
            Toughness = supplied.Toughness ?? derived.Toughness,
            IsAttachment = supplied.IsAttachment || derived.IsAttachment,
            AttachmentHost = supplied.AttachmentHost ?? derived.AttachmentHost,
            AttachmentCleanup = supplied.AttachmentCleanup ?? derived.AttachmentCleanup,
            EntersTapped = supplied.EntersTapped || derived.EntersTapped,
            EntersTappedUnless = Either(supplied.EntersTappedUnless, derived.EntersTappedUnless),
            IsIndestructible = supplied.IsIndestructible || derived.IsIndestructible,
            HasNoMaximumHandSize = supplied.HasNoMaximumHandSize || derived.HasNoMaximumHandSize,
        };
    }

    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> values) => values.IsDefault ? [] : values;

    private static ImmutableArray<T> Either<T>(ImmutableArray<T> supplied, ImmutableArray<T> derived) =>
        supplied.IsDefaultOrEmpty ? derived : supplied;

    /// <summary>
    /// The characteristics a capability implies. An unsupported capability contributes only its
    /// status and reasons; a missing one contributes nothing.
    /// </summary>
    private static ObjectCharacteristics Derive(CardCapability? capability)
    {
        if (capability is null)
        {
            return new ObjectCharacteristics();
        }

        if (capability.SupportStatus != SupportStatus.Supported)
        {
            return new ObjectCharacteristics
            {
                CapabilitySupportStatus = capability.SupportStatus,
                UnsupportedReasons = OrEmpty(capability.UnsupportedReasons),
            };
        }

        var cardTypes = OrEmpty(capability.CardTypes);
        var effects = OrEmpty(capability.Effects);
        var abilities = OrEmpty(capability.Abilities);
        var isLand = cardTypes.Contains(LandType, StringComparer.Ordinal) || BasicLandNames.Contains(capability.Name);
        var attachment = effects.OfType<AttachmentEffect>().FirstOrDefault();
        var body = effects.OfType<CreatureCharacteristicsEffect>().FirstOrDefault();
        var isAura = cardTypes.Contains("Enchantment", StringComparer.Ordinal) &&
                     capability.TypeLine is { } typeLine && typeLine.Contains("Aura", StringComparison.Ordinal);

        return new ObjectCharacteristics
        {
            CapabilitySupportStatus = SupportStatus.Supported,
            Capability = capability,
            TypeLine = capability.TypeLine,
            Supertypes = OrEmpty(capability.Supertypes),
            CardTypes = cardTypes,
            Subtypes = OrEmpty(capability.Subtypes),
            ColorIdentity = OrEmpty(capability.ColorIdentity),
            Keywords = [.. abilities.OfType<KeywordAbility>().Select(static ability => ability.Keyword)],
            Abilities = abilities,
            Effects = effects,
            IsCastable = !isLand,
            SpellTiming = cardTypes.Contains("Instant", StringComparer.Ordinal) ? "instant" : "sorcery",
            ManaCost = capability.ManaCosts.IsDefaultOrEmpty || capability.ManaCosts[0].Length == 0 ? null : capability.ManaCosts[0],
            IsLand = isLand,
            IsBasicLand = isLand && BasicLandNames.Contains(capability.Name),
            IsCreature = cardTypes.Contains("Creature", StringComparer.Ordinal) || body is not null,
            Power = body is null ? null : ParseInteger(body.Power),
            Toughness = body is null ? null : ParseInteger(body.Toughness),
            IsAttachment = attachment is not null,
            AttachmentHost = attachment?.Target,
            AttachmentCleanup = attachment is not null && isAura ? "graveyard" : null,
            EntersTapped = effects.OfType<EntersTappedEffect>().Any(),
            EntersTappedUnless = [.. effects.Where(IsEntersTappedCondition)],
            IsIndestructible = effects.OfType<IndestructibleEffect>().Any(),
            HasNoMaximumHandSize = effects.OfType<NoMaximumHandSizeEffect>().Any(),
        };
    }

    private static bool IsEntersTappedCondition(CapabilityEffect effect) => effect is
        EntersTappedUnlessControllerControlsLandSubtypeEffect or
        EntersTappedUnlessControllerControlsBasicLandsEffect or
        EntersTappedUnlessControllerControlsOtherLandsEffect or
        EntersTappedUnlessOpponentsControlLandsEffect or
        EntersTappedUnlessPaysLifeEffect or
        EntersTappedUnlessRevealsLandSubtypeEffect;

    private static long? ParseInteger(string text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;
}
