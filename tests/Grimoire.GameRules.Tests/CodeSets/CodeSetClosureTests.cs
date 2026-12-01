using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.CodeSets;

/// <summary>
/// Both directions of the closed-set check for the eight sets of <see cref="CodeSetCatalog"/>: rules
/// errors, capability-schema errors, deferral reasons, capability unsupported reasons, scenario
/// failure codes, the compiler's reason and tier-reason codes, and game event types. Every code has
/// an emission site in the library and a test that asserts it by its constant. Nothing the library
/// emits is outside its set: the library spells a code's text only in its set's file, a code sink
/// never takes a string literal, an event type reaches an event only as one constant of its set,
/// and every rules error and deferral reason seen while probing seeded walks is in its set. That each set's
/// constants equal its <c>All</c> is checked by <c>FoundationRecordTests</c>.
/// </summary>
public sealed class CodeSetClosureTests(ITestOutputHelper output)
{
    /// <summary>Test files that name codes only to list them, never to produce them.</summary>
    private static readonly ImmutableArray<string> ListingFiles = ["CodeSets/CodeSetCatalog.cs", "CodeSets/CodeSetClosureTests.cs"];

    /// <summary>Library string literals that equal a code's text but are other vocabulary, with what they are.</summary>
    private static readonly ImmutableArray<(string File, string Text, string Meaning)> CoincidentLiterals =
    [
        ("Engine/GameState.StateBasedActions.cs", "player_lost", "the loss reason for a player at zero life"),
        ("Engine/GameState.ResolutionEffects.cs", "life_gained", "the details key for the life an exile or sweeper effect gained"),
    ];

    [Fact]
    public void EveryCodeHasAnEmissionSiteInTheLibrary()
    {
        foreach (var set in CodeSetCatalog.All)
        {
            var named = NamedIn(CodeSetSources.LibraryFiles.Where(file => !CodeSetSources.Declares(file, set)), set);
            var missing = set.Constants.Keys.Where(constant => !named.Contains(constant) && !CodeSetCatalog.IsKnownUnproduced(set, constant));

            Assert.True(!missing.Any(), $"{set.Name} constants no library code names: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void EveryCodeIsAssertedByATest()
    {
        foreach (var set in CodeSetCatalog.All)
        {
            var named = NamedIn(TestFilesThatProduce, set);
            var missing = set.Constants.Keys.Where(constant => !named.Contains(constant) && !CodeSetCatalog.IsKnownUnproduced(set, constant));

            Assert.True(!missing.Any(), $"{set.Name} constants no test names: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void KnownUnproducedCodesAreStillInTheirSetsAndStillUnproduced()
    {
        Assert.Equal(CodeSetCatalog.KnownUnproduced.Length, CodeSetCatalog.KnownUnproduced.Distinct().Count());
        foreach (var (set, constant) in CodeSetCatalog.KnownUnproduced)
        {
            Assert.True(set.Constants.TryGetValue(constant, out var code) && set.All.Contains(code), $"{set.Name}.{constant} has left its set; drop the entry.");
            Assert.DoesNotContain(constant, NamedIn(CodeSetSources.LibraryFiles.Where(file => !CodeSetSources.Declares(file, set)), set));
            Assert.DoesNotContain(constant, NamedIn(TestFilesThatProduce, set));
        }
    }

    [Fact]
    public void TheLibrarySpellsEachCodeOnlyInItsOwnSetFile()
    {
        var codes = CodeSetCatalog.All.SelectMany(static set => set.All).ToHashSet(StringComparer.Ordinal);
        var declaringFiles = CodeSetCatalog.All.Select(static set => set.SourceFile).ToHashSet(StringComparer.Ordinal);
        var found = new List<(string File, string Text, int Line)>();
        foreach (var file in CodeSetSources.LibraryFiles.Where(file => !declaringFiles.Contains(file.RelativePath)))
        {
            found.AddRange(CodeSetSources.Tokens(file.Text)
                .Where(token => token.Kind == CodeTokenKind.Literal && codes.Contains(token.Text))
                .Select(token => (file.RelativePath, token.Text, token.Line)));
        }

        var unexplained = found.Where(literal => !CoincidentLiterals.Any(known => known.File == literal.File && known.Text == literal.Text));
        Assert.True(!unexplained.Any(), "Code text spelled outside its set: " + string.Join(", ", unexplained.Select(Describe)));
        Assert.All(CoincidentLiterals, known => Assert.Contains(found, literal => literal.File == known.File && literal.Text == known.Text));
    }

    [Fact]
    public void CodeSinksNeverTakeAStringLiteral()
    {
        var sinks = CodeSetSources.LibraryFiles.SelectMany(static file => CodeSinks.Find(file)).ToImmutableArray();

        Assert.All(CodeSinks.Kinds, kind => Assert.Contains(sinks, sink => sink.Kind == kind));
        var literal = sinks.Where(static sink => sink.Argument.Any(static token => token.Kind == CodeTokenKind.Literal));
        Assert.True(!literal.Any(), "Code sinks given a string literal: " + string.Join(", ", literal.Select(static sink => $"{sink.File}:{sink.Line} {sink.Kind}")));
    }

    [Fact]
    public void EventTypesReachEventsOnlyAsOneConstantOfTheirSet()
    {
        var sinks = CodeSetSources.LibraryFiles
            .SelectMany(static file => CodeSinks.Find(file).Select(sink => (File: file, Sink: sink)))
            .ToImmutableArray();

        var appends = sinks.Where(static entry => entry.Sink.Kind == "AppendEvent").ToImmutableArray();
        Assert.NotEmpty(appends);
        var loose = appends.Where(static entry => !CodeSinks.IsOneConstantOf(entry.File, entry.Sink.Argument, CodeSetCatalog.EventTypes));
        Assert.True(!loose.Any(), "AppendEvent given something other than one GameEventTypes constant: " + string.Join(", ", loose.Select(static entry => $"{entry.Sink.File}:{entry.Sink.Line}")));

        // GameEvent.Create is reached only through AppendEvent, which the check above holds.
        Assert.Equal(
            ["Engine/GameState.cs"],
            sinks.Where(static entry => entry.Sink.Kind == "EventCreate").Select(static entry => entry.Sink.File).ToArray());
    }

    [Fact]
    public void TheSourceChecksSeeConstantsAliasesStaticImportsLiteralsAndSinks()
    {
        const string Probe = """
            using Codes = Grimoire.GameRules.Engine.RulesErrorCodes;
            using static Grimoire.GameRules.Engine.DeferredEffectReasons;
            // RulesErrorCodes.NotLand in a comment does not count.
            var text = "RulesErrorCodes.NotMainPhase";
            var interpolated = $"{Format("x")} and {{braces}}";
            Use(RulesErrorCodes.StackNotEmpty, Codes.PlayerLost, XValueMissing);
            return new RulesError(@"verbatim_code") ?? RulesResult.Failure<(string?, long)>(Pick("literal_code"));
            Deferred(item, "draw_cards", "made_up_reason", details);
            Deferred(item, "draw_cards", DeferredEffectReasons.PlayerMissing, details);
            capability with { UnsupportedReasons = ["made_up"], Name = "kept" };
            return new ScenarioError("made_up_failure") { RulesError = created.Error };
            internal GameState AppendEvent(string type, string? playerId) => this;
            game.AppendEvent("made_up_event", null).AppendEvent(Alias, null).AppendEvent(GameEventTypes.CardDrawn, null);
            game.AppendEvent(flag ? GameEventTypes.LifeLost : GameEventTypes.LifeGained, null);
            var created = GameEvent.Create(0, "made_up_event", null);
            return AppendEvent("made_up_event", null);
            """;
        var file = new SourceFile("Probe.cs", Probe);

        Assert.Equal(["PlayerLost", "StackNotEmpty"], CodeSetSources.ConstantsNamed(Probe, CodeSetCatalog.RulesErrors));
        Assert.Equal(["PlayerMissing", "XValueMissing"], CodeSetSources.ConstantsNamed(Probe, CodeSetCatalog.DeferredReasons));
        Assert.Contains(CodeSetSources.Tokens(Probe), static token => token is { Kind: CodeTokenKind.Literal, Text: "verbatim_code", Line: 7 });
        Assert.Equal(
            ["AppendEvent:13", "AppendEvent:16", "Deferred:8", "EventCreate:15", "Failure:7", "RulesError:7", "ScenarioError:11", "UnsupportedReasons:10"],
            CodeSinks.Find(file)
                .Where(static sink => sink.Argument.Any(static token => token.Kind == CodeTokenKind.Literal))
                .Select(static sink => sink.Kind + ":" + sink.Line.ToString(CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            ["13:made_up_event", "13:Alias", "14:flag", "16:made_up_event"],
            CodeSinks.Find(file)
                .Where(sink => sink.Kind == "AppendEvent" && !CodeSinks.IsOneConstantOf(file, sink.Argument, CodeSetCatalog.EventTypes))
                .Select(static sink => sink.Line.ToString(CultureInfo.InvariantCulture) + ":" + sink.Argument[0].Text));
    }

    [Fact]
    public void RulesErrorsAndDeferralsSeenWhileProbingSeededWalksAreInTheirSets()
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var seed in new[] { "codes-1", "codes-2", "codes-3" })
        {
            var game = TestGames.New(
                "seed-" + seed,
                TestCards.FixtureSeats,
                TestCards.FixtureBundle);
            var walker = new SeededWalker("walk-" + seed);
            for (var step = 0L; step < 120 && SeededWalker.ActingSeat(game) is { } seat; step++)
            {
                Probe(game, seat.PlayerId, seat.Actions, errors);
                var action = walker.ChooseAction(step, seat.Actions);
                var applied = RulesEngine.ApplyLegalAction(game, seat.PlayerId, Viewer.Seat(seat.PlayerId), action.Id, game.StateHash, walker.ChooseInputs(step, action));
                Assert.True(applied.IsSuccess, $"{seed} step {step} {action.Id}: {applied.Error?.Code}");
                game = applied.Value;
            }

            reasons.UnionWith(game.Events
                .Where(static gameEvent => gameEvent.Type == GameEventTypes.CapabilityEffectDeferred)
                .Select(static gameEvent => gameEvent.Details.Entries.TryGetValue("reason", out var reason) && reason is RulesText text ? text.Value : "(none)"));
        }

        output.WriteLine($"Rules errors seen ({errors.Count}): {string.Join(", ", errors)}");
        output.WriteLine($"Deferral reasons seen ({reasons.Count}): {string.Join(", ", reasons)}");
        Assert.Empty(errors.Except(RulesErrorCodes.All));
        Assert.Empty(reasons.Except(DeferredEffectReasons.All));
        Assert.True(errors.Count >= 20, "The probes reached too few codes to mean anything: " + string.Join(", ", errors));
    }

    private static IEnumerable<SourceFile> TestFilesThatProduce =>
        CodeSetSources.TestFiles.Where(static file => !ListingFiles.Contains(file.RelativePath) && !file.RelativePath.StartsWith("Architecture/", StringComparison.Ordinal));

    private static ImmutableSortedSet<string> NamedIn(IEnumerable<SourceFile> files, CodeSet set) =>
        files.SelectMany(file => CodeSetSources.ConstantsNamed(file.Text, set)).ToImmutableSortedSet(StringComparer.Ordinal);

    private static string Describe((string File, string Text, int Line) literal) => $"{literal.File}:{literal.Line} \"{literal.Text}\"";

    /// <summary>
    /// Sends the acting seat's actions, every action type, and boundary forgeries through both entry
    /// points, as every seat, and records each rules error code that comes back.
    /// </summary>
    private static void Probe(GameState game, string actingPlayerId, ImmutableArray<GameAction> actions, SortedSet<string> errors)
    {
        void Record<T>(RulesResult<T> result)
        {
            if (result.Error is { } error)
            {
                errors.Add(error.Code);
            }
        }

        var first = actions[0];
        Record(RulesEngine.ApplyLegalAction(game, actingPlayerId, Viewer.Public, first.Id, game.StateHash));
        Record(RulesEngine.ApplyLegalAction(game, actingPlayerId, Viewer.Seat(actingPlayerId), first.Id, "stale"));
        Record(RulesEngine.ApplyLegalAction(game, actingPlayerId, Viewer.Seat(actingPlayerId), "forged", game.StateHash));
        Record(RulesEngine.AdvanceUntilChoice(game, 0));
        foreach (var action in actions)
        {
            Record(RulesEngine.ApplyLegalAction(game, actingPlayerId, Viewer.Seat(actingPlayerId), action.Id, game.StateHash, [KeyValuePair.Create("not_an_input", (RulesValue)1L)]));
            foreach (var bound in action.Args.Entries)
            {
                Record(RulesEngine.ApplyLegalAction(game, actingPlayerId, Viewer.Seat(actingPlayerId), action.Id, game.StateHash, [bound]));
            }

            foreach (var playerId in game.TurnOrder)
            {
                Record(RulesEngine.ApplyAction(game, action with { PlayerId = playerId }));
                Record(RulesEngine.ApplyAction(game, action with { PlayerId = playerId, Args = RulesValue.EmptyMap }));
            }
        }

        foreach (var type in ActionTypeNames)
        {
            foreach (var playerId in game.TurnOrder.Append("p9"))
            {
                Record(RulesEngine.ApplyAction(game, TestGames.Action("probe", playerId, type, first.Args)));
            }
        }
    }

    /// <summary>Every action type the engine dispatches, and one it does not.</summary>
    private static ImmutableArray<string> ActionTypeNames { get; } =
    [
        .. typeof(ActionTypes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static field => field.IsLiteral)
            .Select(static field => (string)field.GetRawConstantValue()!),
        "unknown_action_type",
    ];
}

/// <summary>A place where a code enters a result, and the tokens of the argument that carries it.</summary>
internal sealed record CodeSink(string File, int Line, string Kind, ImmutableArray<CodeToken> Argument);

/// <summary>
/// Finds the library's code sinks: a rules error's code (<c>new RulesError</c> and the internal
/// <c>RulesResult.Failure</c> overload), a schema error's code, a deferral's reason, a capability's
/// unsupported reasons (<c>Unsupported(snapshot, reasons)</c> and <c>UnsupportedReasons =</c>),
/// a scenario failure's code (<c>new ScenarioError</c>), and an event's type (an
/// <c>AppendEvent</c> call, whose declaration is skipped, and <c>GameEvent.Create</c>).
/// </summary>
internal static class CodeSinks
{
    public static ImmutableArray<string> Kinds { get; } =
        ["RulesError", "Failure", "CapabilitySchemaError", "Deferred", "Unsupported", "UnsupportedReasons", "ScenarioError", "AppendEvent", "EventCreate"];

    public static IEnumerable<CodeSink> Find(SourceFile file)
    {
        var tokens = CodeSetSources.Tokens(file.Text);
        for (var index = 0; index < tokens.Length; index++)
        {
            var (kind, open, argument) = Match(tokens, index);
            if (kind is null)
            {
                continue;
            }

            if (kind == "UnsupportedReasons")
            {
                yield return new CodeSink(file.RelativePath, tokens[index].Line, kind, Expression(tokens, open));
            }
            else if (Arguments(tokens, open) is var arguments && argument < arguments.Length)
            {
                yield return new CodeSink(file.RelativePath, tokens[index].Line, kind, arguments[argument]);
            }
        }
    }

    /// <summary>The sink starting at <paramref name="index"/>: its kind, the index of its opening token, and which argument carries the code.</summary>
    private static (string? Kind, int Open, int Argument) Match(ImmutableArray<CodeToken> tokens, int index)
    {
        bool Is(int at, CodeTokenKind kind, string text) => at < tokens.Length && tokens[at].Kind == kind && tokens[at].Text == text;
        bool Identifier(int at, string text) => Is(at, CodeTokenKind.Identifier, text);
        bool Punctuation(int at, string text) => Is(at, CodeTokenKind.Punctuation, text);

        if (Identifier(index, "new") && Identifier(index + 1, "RulesError") && Punctuation(index + 2, "("))
        {
            return ("RulesError", index + 2, 0);
        }

        if (Identifier(index, "new") && Identifier(index + 1, "CapabilitySchemaError") && Punctuation(index + 2, "("))
        {
            return ("CapabilitySchemaError", index + 2, 2);
        }

        if (Identifier(index, "new") && Identifier(index + 1, "ScenarioError") && Punctuation(index + 2, "("))
        {
            return ("ScenarioError", index + 2, 0);
        }

        if (Identifier(index, "RulesResult") && Punctuation(index + 1, ".") && Identifier(index + 2, "Failure"))
        {
            var open = SkipTypeArguments(tokens, index + 3);
            return Punctuation(open, "(") ? ("Failure", open, 0) : (null, 0, 0);
        }

        // A call, not the declaration: only a declaration's parentheses open with a parameter type and
        // name, two identifiers in a row. A keyword before the name, as in `return AppendEvent(`, is a call.
        if (Identifier(index, "AppendEvent") && Punctuation(index + 1, "(") &&
            !(index + 3 < tokens.Length && tokens[index + 2].Kind == CodeTokenKind.Identifier && tokens[index + 3].Kind == CodeTokenKind.Identifier))
        {
            return ("AppendEvent", index + 1, 0);
        }

        if (Identifier(index, "GameEvent") && Punctuation(index + 1, ".") && Identifier(index + 2, "Create") && Punctuation(index + 3, "("))
        {
            return ("EventCreate", index + 3, 1);
        }

        if (Identifier(index, "Deferred") && Punctuation(index + 1, "("))
        {
            return ("Deferred", index + 1, 2);
        }

        if (Identifier(index, "Unsupported") && Punctuation(index + 1, "("))
        {
            return ("Unsupported", index + 1, 1);
        }

        return Identifier(index, "UnsupportedReasons") && Punctuation(index + 1, "=") && !Punctuation(index + 2, "=")
            ? ("UnsupportedReasons", index + 2, 0)
            : (null, 0, 0);
    }

    /// <summary>
    /// True when <paramref name="argument"/> is exactly one constant of <paramref name="set"/>:
    /// <c>Set.Constant</c>, or a bare constant name in a file with a <c>using static</c> of the set.
    /// </summary>
    public static bool IsOneConstantOf(SourceFile file, ImmutableArray<CodeToken> argument, CodeSet set)
    {
        if (argument is [{ Kind: CodeTokenKind.Identifier } holder, { Kind: CodeTokenKind.Punctuation, Text: "." }, { Kind: CodeTokenKind.Identifier } constant])
        {
            return holder.Text == set.Name && set.Constants.ContainsKey(constant.Text);
        }

        return argument is [{ Kind: CodeTokenKind.Identifier } bare] &&
            set.Constants.ContainsKey(bare.Text) &&
            file.Text.Contains($"using static {set.Holder.FullName};", StringComparison.Ordinal);
    }

    /// <summary>The index after a balanced <c>&lt;...&gt;</c> at <paramref name="index"/>, or <paramref name="index"/> when there is none.</summary>
    private static int SkipTypeArguments(ImmutableArray<CodeToken> tokens, int index)
    {
        if (index >= tokens.Length || tokens[index].Text != "<")
        {
            return index;
        }

        var depth = 0;
        for (; index < tokens.Length; index++)
        {
            depth += tokens[index].Text switch { "<" => 1, ">" => -1, _ => 0 };
            if (depth == 0)
            {
                return index + 1;
            }
        }

        return index;
    }

    /// <summary>The comma-separated arguments of the parenthesized list that opens at <paramref name="open"/>.</summary>
    private static ImmutableArray<ImmutableArray<CodeToken>> Arguments(ImmutableArray<CodeToken> tokens, int open)
    {
        var arguments = ImmutableArray.CreateBuilder<ImmutableArray<CodeToken>>();
        var current = ImmutableArray.CreateBuilder<CodeToken>();
        var depth = 0;
        for (var index = open; index < tokens.Length; index++)
        {
            var token = tokens[index];
            depth += Nesting(token);
            if (depth == 0)
            {
                break;
            }

            if (index == open)
            {
                continue;
            }

            if (depth == 1 && token is { Kind: CodeTokenKind.Punctuation, Text: "," })
            {
                arguments.Add(current.ToImmutable());
                current.Clear();
            }
            else
            {
                current.Add(token);
            }
        }

        if (current.Count > 0)
        {
            arguments.Add(current.ToImmutable());
        }

        return arguments.ToImmutable();
    }

    /// <summary>The tokens of an assigned expression from <paramref name="start"/> to its ending comma, semicolon, or closing bracket.</summary>
    private static ImmutableArray<CodeToken> Expression(ImmutableArray<CodeToken> tokens, int start)
    {
        var expression = ImmutableArray.CreateBuilder<CodeToken>();
        var depth = 0;
        for (var index = start; index < tokens.Length; index++)
        {
            var token = tokens[index];
            if (depth == 0 && token.Kind == CodeTokenKind.Punctuation && token.Text is "," or ";" or "}" or ")" or "]")
            {
                break;
            }

            depth += Nesting(token);
            expression.Add(token);
        }

        return expression.ToImmutable();
    }

    private static int Nesting(CodeToken token) => token.Kind != CodeTokenKind.Punctuation
        ? 0
        : token.Text switch
        {
            "(" or "[" or "{" => 1,
            ")" or "]" or "}" => -1,
            _ => 0,
        };
}
