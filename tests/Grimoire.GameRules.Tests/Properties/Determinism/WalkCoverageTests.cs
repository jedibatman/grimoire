using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// Guards the reach of the 32 property walks, so the determinism and application properties keep
/// covering the engine's action families instead of mostly priority passes: across the walks, every
/// listed action type is taken and every input kind is filled by a taken action.
/// </summary>
public sealed class WalkCoverageTests(ITestOutputHelper output)
{
    /// <summary>Action types no walk can take, with the reason.</summary>
    private static readonly ImmutableSortedDictionary<string, string> UnlistedActionTypes = ImmutableSortedDictionary.CreateRange(
        StringComparer.Ordinal,
        [
            KeyValuePair.Create(
                "begin_combat",
                "Combat begins when the precombat main phase ends; begin_combat is a trusted action only, so LegalActions never lists it."),
            KeyValuePair.Create(
                "choose_commander_zone",
                "No fixture walk kills a commander; CommanderZoneChoiceTests and the combat walk past lethal commander damage take it."),
            KeyValuePair.Create(
                "keep_legendary_permanent",
                "No fixture card is legendary and no table can hold two copies of one; LegendRuleTests take it."),
        ]);

    /// <summary>Every input kind the engine publishes.</summary>
    private static readonly ImmutableArray<string> InputKinds =
        ["attackers", "blockers", "boolean", "integer", "library_card", "mana_color", "object_id", "object_ids", "player"];

    private static readonly ImmutableArray<string> DetailKeys = ["effect", "action", "reason"];

    [Fact]
    public void EveryFixtureCapabilityPassesTheCapabilitySchema()
    {
        Assert.All(TestCards.FixtureCapabilities, static capability => Assert.Empty(CapabilitySchema.Validate(capability)));
        Assert.All(TestCards.FixtureSeats, static seat => Assert.Single(seat.Commanders));
    }

    [Fact]
    public void TheWalksTakeEveryListedActionTypeAndFillEveryInputKind()
    {
        var types = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var events = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var turns = new List<long>();
        foreach (var seed in Enumerable.Range(1, DeterminismWalks.SeedCount))
        {
            var trace = DeterminismWalks.Trace(seed);
            for (var index = 0; index < trace.Walk.Log.Length; index++)
            {
                var step = trace.Walk.Log[index];
                var action = RulesEngine.LegalActions(trace.States[index], step.PlayerId, Viewer.Seat(step.PlayerId))
                    .Single(action => action.Id == step.ActionId);
                Count(types, action.Type);
                foreach (var input in action.Inputs.Where(input => step.Args.Any(arg => arg.Key == input.Key)))
                {
                    Count(kinds, input.Kind);
                }
            }

            foreach (var gameEvent in trace.Walk.Final.Events)
            {
                Count(events, Detailed(gameEvent));
            }

            turns.Add(trace.Walk.Final.Turn.Number);
        }

        output.WriteLine("Action types taken: " + Describe(types));
        output.WriteLine("Input kinds filled: " + Describe(kinds));
        output.WriteLine("Events: " + Describe(events));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Final turn numbers: min {turns.Min()}, max {turns.Max()}"));
        Assert.Empty(ActionTypeNames.Where(type => !types.ContainsKey(type) && !UnlistedActionTypes.ContainsKey(type)));
        Assert.DoesNotContain(types.Keys, UnlistedActionTypes.ContainsKey);
        Assert.Empty(InputKinds.Where(kind => !kinds.ContainsKey(kind)));
        Assert.Empty(kinds.Keys.Except(InputKinds));
    }

    private static ImmutableArray<string> ActionTypeNames { get; } =
    [
        .. typeof(ActionTypes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static field => field.IsLiteral)
            .Select(static field => (string)field.GetRawConstantValue()!),
    ];

    /// <summary>An event's type, with its effect, action, or reason when it names one.</summary>
    private static string Detailed(GameEvent gameEvent) =>
        DetailKeys.Aggregate(
            gameEvent.Type,
            (text, key) => gameEvent.Details.Entries.TryGetValue(key, out var value) && value is RulesText detail ? text + ":" + detail.Value : text);

    private static void Count(SortedDictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static string Describe(SortedDictionary<string, int> counts) =>
        string.Join(", ", counts.Select(static entry => entry.Key + " " + entry.Value.ToString(CultureInfo.InvariantCulture)));
}
