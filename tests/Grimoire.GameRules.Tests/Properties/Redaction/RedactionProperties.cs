using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>
/// The design Decision 8 redaction properties at one checkpoint, for every non-omniscient viewer:
/// each seat, the public viewer, and a seat identifier that names no seat.
/// <list type="number">
/// <item><b>Leak check:</b> no identifier of an object in any library, or in another player's hand,
/// appears in the viewer's projection; the reveal allowlist has no projection entry.</item>
/// <item><b>Legal-action secrecy:</b> a seat's legal actions name no other seat's hidden object, and
/// its own library cards only where <see cref="RevealAllowlist"/> allows, each one a real card of
/// that library; each removed payload names no hidden object outside that library; every other
/// viewer gets no actions for the seat.</item>
/// <item><b>Hidden-card permutation invariance:</b> after <see cref="HiddenCardPermutation"/> rotates
/// one player's library or hand contents, every viewer who cannot see them gets byte-identical
/// projections and legal actions apart from hash fields. For a library, the owner's projection
/// stays identical too, and the owner's legal actions stay identical once the allowed payloads are
/// removed; the removed search options, as a set, describe the same cards.</item>
/// </list>
/// </summary>
internal static class RedactionProperties
{
    /// <summary>A seat identifier that names no seat; such a viewer gets the public view.</summary>
    public const string UnseatedViewerId = "unseated-viewer";

    private static readonly Zone[] HiddenZones = [Zone.Library, Zone.Hand];

    /// <summary>
    /// Checks every property and fails with the viewer, the checkpoint, and the path of each finding;
    /// returns the allowances that removed a payload from some seat's legal actions.
    /// </summary>
    public static ImmutableSortedSet<string> AssertHold(GameState game, string checkpoint)
    {
        var (failures, allowances) = Inspect(game, checkpoint, ViewerSurfaces.Engine);
        Assert.True(failures.IsEmpty, failures.Length + " redaction finding(s):" + Environment.NewLine + string.Join(Environment.NewLine, failures.Take(30)));
        return allowances;
    }

    /// <summary>Every finding at the checkpoint, read through the engine's surfaces.</summary>
    public static ImmutableArray<string> Check(GameState game, string checkpoint) => Inspect(game, checkpoint, ViewerSurfaces.Engine).Failures;

    /// <summary>Every finding at the checkpoint, read through <paramref name="surfaces"/>.</summary>
    public static ImmutableArray<string> Check(GameState game, string checkpoint, ViewerSurfaces surfaces) => Inspect(game, checkpoint, surfaces).Failures;

    /// <summary>Only the permutation-invariance findings, read through <paramref name="surfaces"/>.</summary>
    public static ImmutableArray<string> CheckPermutationInvariance(GameState game, string checkpoint, ViewerSurfaces surfaces)
    {
        var failures = ImmutableArray.CreateBuilder<string>();
        CheckPermutationInvariance(game, checkpoint, Observe(game, surfaces), surfaces, failures);
        return failures.ToImmutable();
    }

    private static (ImmutableArray<string> Failures, ImmutableSortedSet<string> Allowances) Inspect(GameState game, string checkpoint, ViewerSurfaces surfaces)
    {
        var failures = ImmutableArray.CreateBuilder<string>();
        var baseline = Observe(game, surfaces);
        CheckLeaks(game, checkpoint, baseline, failures);
        CheckLegalActionSecrecy(game, checkpoint, baseline, failures);
        CheckPermutationInvariance(game, checkpoint, baseline, surfaces, failures);
        var allowances = baseline.Actions.Values.SelectMany(static seat => seat.Shown).Select(static card => card.Allowance).ToImmutableSortedSet(StringComparer.Ordinal);
        return (failures.ToImmutable(), allowances);
    }

    /// <summary>Every non-omniscient viewer, labelled for findings.</summary>
    public static ImmutableArray<(string Label, Viewer Viewer)> Viewers(GameState game) =>
    [
        .. game.TurnOrder.Select(static playerId => ("seat " + playerId, Viewer.Seat(playerId))),
        ("public", Viewer.Public),
        ("unseated seat", Viewer.Seat(UnseatedViewerId)),
    ];

    /// <summary>Identifiers of every library object and of every hand object the viewer's seat does not own.</summary>
    public static IReadOnlySet<string> HiddenFrom(GameState game, Viewer viewer)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var player in game.Players.Values)
        {
            hidden.UnionWith(player.Zones.Library.Select(static card => card.Id));
            if (!viewer.IsSeatOf(player.Id))
            {
                hidden.UnionWith(player.Zones.Hand.Select(static card => card.Id));
            }
        }

        return hidden;
    }

    /// <summary>A projection's canonical text with its hash fields cleared.</summary>
    public static string ProjectionText(GameState game, Viewer viewer) =>
        TestGames.Canonical(RulesEngine.View(game, viewer) with { StateHash = string.Empty, LatestEventHash = null });

    /// <summary>A list of actions as one canonical JSON array.</summary>
    public static string ActionsText(ImmutableArray<GameAction> actions) =>
        "[" + string.Join(",", actions.Select(static action => TestGames.Canonical(action))) + "]";

    private static Observation Observe(GameState game, ViewerSurfaces surfaces)
    {
        var projections = Viewers(game).ToImmutableDictionary(static entry => entry.Label, entry => surfaces.Projection(game, entry.Viewer), StringComparer.Ordinal);
        var actions = game.TurnOrder.ToImmutableDictionary(
            static playerId => playerId,
            playerId => SeatActionsOf(game, playerId, surfaces),
            StringComparer.Ordinal);
        return new Observation(projections, actions);
    }

    private static SeatActions SeatActionsOf(GameState game, string playerId, ViewerSurfaces surfaces)
    {
        var actions = surfaces.SeatActions(game, playerId);
        var (stripped, shown) = RevealAllowlist.Strip(actions);
        return new SeatActions(ActionsText(actions), ActionsText(stripped), shown);
    }

    private static void CheckLeaks(GameState game, string checkpoint, Observation baseline, ImmutableArray<string>.Builder failures)
    {
        foreach (var (label, viewer) in Viewers(game))
        {
            foreach (var leak in LeakScanner.Scan(baseline.Projections[label], HiddenFrom(game, viewer)))
            {
                failures.Add($"[{checkpoint}] leak in the {label} projection: {leak.Identifier} at {leak.Path}");
            }
        }

        if (!string.Equals(baseline.Projections["unseated seat"], baseline.Projections["public"], StringComparison.Ordinal))
        {
            failures.Add($"[{checkpoint}] the unseated seat's projection differs from the public projection");
        }
    }

    private static void CheckLegalActionSecrecy(GameState game, string checkpoint, Observation baseline, ImmutableArray<string>.Builder failures)
    {
        foreach (var playerId in game.TurnOrder)
        {
            var seat = baseline.Actions[playerId];
            foreach (var leak in LeakScanner.Scan(seat.Stripped, HiddenFrom(game, Viewer.Seat(playerId)), "actions"))
            {
                failures.Add($"[{checkpoint}] leak in seat {playerId}'s legal actions: {leak.Identifier} at {leak.Path}");
            }

            foreach (var problem in ShownCardProblems(game, playerId, seat.Shown))
            {
                failures.Add($"[{checkpoint}] seat {playerId}'s legal actions: {problem}");
            }

            foreach (var problem in ShownPayloadLeaks(game, playerId, seat.Shown))
            {
                failures.Add($"[{checkpoint}] seat {playerId}'s legal actions: {problem}");
            }

            foreach (var (label, viewer) in Viewers(game).Append(("omniscient", Viewer.Omniscient)))
            {
                if (!viewer.IsSeatOf(playerId) && !RulesEngine.LegalActions(game, playerId, viewer).IsEmpty)
                {
                    failures.Add($"[{checkpoint}] the {label} viewer was given seat {playerId}'s legal actions");
                }
            }
        }
    }

    /// <summary>Each card an allowance showed must be a card of the seat's own library, shown as it is.</summary>
    internal static IEnumerable<string> ShownCardProblems(GameState game, string playerId, ImmutableArray<ShownCard> shown)
    {
        var library = game.Players[playerId].Zones.Library;
        foreach (var card in shown)
        {
            var index = IndexOfId(library, card.ObjectId);
            if (index < 0)
            {
                yield return $"{card.ActionId} shows {card.ObjectId} under {card.Allowance}, which is not in the seat's own library";
                continue;
            }

            if (!string.Equals(library[index].CardId, card.CardId, StringComparison.Ordinal))
            {
                yield return $"{card.ActionId} shows {card.ObjectId} as {card.CardId}, but it is {library[index].CardId}";
            }

            if (string.Equals(card.Allowance, RevealAllowlist.ScryCard, StringComparison.Ordinal) && index != 0)
            {
                yield return $"{card.ActionId} shows {card.ObjectId} for a scry, but it is not the top card";
            }
        }
    }

    /// <summary>
    /// Each removed payload may name the seat's own library cards, which the allowance shows, but no
    /// other hidden object: no other library's card and no other seat's hand card.
    /// </summary>
    internal static IEnumerable<string> ShownPayloadLeaks(GameState game, string playerId, ImmutableArray<ShownCard> shown)
    {
        var hidden = new HashSet<string>(HiddenFrom(game, Viewer.Seat(playerId)), StringComparer.Ordinal);
        hidden.ExceptWith(game.Players[playerId].Zones.Library.Select(static card => card.Id));
        foreach (var card in shown)
        {
            foreach (var leak in LeakScanner.Scan(card.Payload, hidden, card.ActionId + " " + card.Allowance))
            {
                yield return $"the payload removed under {card.Allowance} names hidden {leak.Identifier} at {leak.Path}";
            }
        }
    }

    private static void CheckPermutationInvariance(
        GameState game,
        string checkpoint,
        Observation baseline,
        ViewerSurfaces surfaces,
        ImmutableArray<string>.Builder failures)
    {
        foreach (var owner in game.TurnOrder)
        {
            foreach (var zone in HiddenZones)
            {
                var (permuted, changed) = HiddenCardPermutation.Rotate(game, owner, zone);
                if (!changed)
                {
                    continue;
                }

                var what = $"{owner}'s {CanonicalNames.Of(zone)} contents were permuted";
                foreach (var (label, viewer) in Viewers(game))
                {
                    if (zone == Zone.Hand && viewer.IsSeatOf(owner))
                    {
                        continue;
                    }

                    if (!string.Equals(surfaces.Projection(permuted, viewer), baseline.Projections[label], StringComparison.Ordinal))
                    {
                        failures.Add($"[{checkpoint}] {what}, and the {label} projection changed");
                    }
                }

                foreach (var playerId in game.TurnOrder)
                {
                    var before = baseline.Actions[playerId];
                    var after = SeatActionsOf(permuted, playerId, surfaces);
                    if (!string.Equals(playerId, owner, StringComparison.Ordinal))
                    {
                        if (!string.Equals(after.Full, before.Full, StringComparison.Ordinal))
                        {
                            failures.Add($"[{checkpoint}] {what}, and seat {playerId}'s legal actions changed");
                        }
                    }
                    else if (zone == Zone.Library)
                    {
                        if (!string.Equals(after.Stripped, before.Stripped, StringComparison.Ordinal))
                        {
                            failures.Add($"[{checkpoint}] {what}, and the owner's legal actions changed outside the allowed payloads");
                        }

                        if (!SearchContents(after.Shown).SequenceEqual(SearchContents(before.Shown), StringComparer.Ordinal))
                        {
                            failures.Add($"[{checkpoint}] {what}, and the owner's search options no longer describe the same cards as a set");
                        }

                        foreach (var problem in ShownCardProblems(permuted, playerId, after.Shown))
                        {
                            failures.Add($"[{checkpoint}] {what}, and the owner's legal actions: {problem}");
                        }
                    }
                }
            }
        }
    }

    /// <summary>The search options' contents without identifiers, per action, as a sorted list.</summary>
    private static ImmutableArray<string> SearchContents(ImmutableArray<ShownCard> shown) =>
    [
        .. shown
            .Where(static card => string.Equals(card.Allowance, RevealAllowlist.SearchOptions, StringComparison.Ordinal))
            .Select(static card => card.ActionId + "\n" + card.Content)
            .Order(StringComparer.Ordinal),
    ];

    private static int IndexOfId(ImmutableArray<GameObject> objects, string id)
    {
        for (var index = 0; index < objects.Length; index++)
        {
            if (string.Equals(objects[index].Id, id, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// What a viewer reads: a projection's canonical text with hash fields cleared, and a seat's own
    /// legal actions. The checker's own tests substitute leaky surfaces to prove a check can fail.
    /// </summary>
    internal sealed record ViewerSurfaces(Func<GameState, Viewer, string> Projection, Func<GameState, string, ImmutableArray<GameAction>> SeatActions)
    {
        public static ViewerSurfaces Engine { get; } = new(ProjectionText, static (game, playerId) => RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId)));
    }

    private sealed record Observation(ImmutableDictionary<string, string> Projections, ImmutableDictionary<string, SeatActions> Actions);

    private sealed record SeatActions(string Full, string Stripped, ImmutableArray<ShownCard> Shown);
}
