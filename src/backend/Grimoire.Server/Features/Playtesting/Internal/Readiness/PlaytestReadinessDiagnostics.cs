using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>
/// Reports readiness, setup, and freshness outcomes through the frozen <c>2150</c>–<c>2169</c>
/// events. Readiness itself does not know which route called it, so the caller passes the route
/// token and the elapsed time. Every value logged is a route or reason token, a dependency and
/// state token, or a count; no deck, card, seed, or fingerprint reaches an event.
/// </summary>
internal static class PlaytestReadinessDiagnostics
{
    public const string SetupRoute = "playtest_setup";
    public const string ReadinessRoute = "playtest_readiness";
    public const string StartRoute = "playtest_start";
    public const string CoverageRoute = "playtest_coverage";
    public const string ActionRoute = "playtest_action";
    public const string AdvanceRoute = "playtest_advance";

    public const string DecksDependency = "decks";
    public const string CatalogDependency = "catalog";
    public const string RulesDependency = "rules";

    /// <summary>The <c>deck_not_found</c> refusal reason of the route's deck.</summary>
    public const string DeckNotFoundReason = "deck_not_found";

    /// <summary>An unavailable dependency of the setup read; an available setup or a missing deck logs nothing.</summary>
    public static void Setup(ILogger logger, PlaytestSetupRead read, double elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(read);
        switch (read)
        {
            case PlaytestSetupRead.DecksUnavailable decks:
                DiagnosticEvents.PlaytestDependencyUnavailable(
                    logger, SetupRoute, DecksDependency, DecksStateTokens.ToToken(decks.State), elapsedMs);
                break;
            case PlaytestSetupRead.RulesUnavailable rules:
                DiagnosticEvents.PlaytestDependencyUnavailable(
                    logger, SetupRoute, RulesDependency, PlaytestingStateTokens.ToToken(rules.State), elapsedMs);
                break;
        }
    }

    /// <summary>
    /// A preparation's outcome on <paramref name="route"/> (<see cref="ReadinessRoute"/>,
    /// <see cref="StartRoute"/>, or <see cref="CoverageRoute"/>): the evaluated outcome with its
    /// blocker counts by scope, a refused request by reason, or an unavailable dependency. The
    /// coverage command reports unavailability through its own refusal event, so it passes only
    /// prepared and refused outcomes here.
    /// </summary>
    public static void Preparation(ILogger logger, string route, PlaytestPreparation preparation, double elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(preparation);
        switch (preparation)
        {
            case PlaytestPreparation.Prepared prepared:
                DiagnosticEvents.PlaytestReadinessEvaluated(
                    logger,
                    route,
                    prepared.Report.Ready ? "ready" : "blocked",
                    prepared.Report.Blockers.Count(static blocker => blocker.Scope == PlaytestBlockerScopes.Table),
                    prepared.Report.Blockers.Count(static blocker => blocker.Scope == PlaytestBlockerScopes.Deck),
                    elapsedMs);
                break;
            case PlaytestPreparation.DeckNotFound:
                DiagnosticEvents.PlaytestRequestRejected(logger, route, DeckNotFoundReason, elapsedMs);
                break;
            case PlaytestPreparation.RequestInvalid invalid:
                DiagnosticEvents.PlaytestRequestRejected(logger, route, invalid.Reason, elapsedMs);
                break;
            case PlaytestPreparation.DecksUnavailable decks:
                DiagnosticEvents.PlaytestDependencyUnavailable(
                    logger, route, DecksDependency, DecksStateTokens.ToToken(decks.State), elapsedMs);
                break;
            case PlaytestPreparation.CatalogUnavailable catalog:
                DiagnosticEvents.PlaytestDependencyUnavailable(
                    logger, route, CatalogDependency, CatalogStateTokens.ToToken(catalog.State), elapsedMs);
                break;
            case PlaytestPreparation.RulesUnavailable rules:
                DiagnosticEvents.PlaytestDependencyUnavailable(
                    logger, route, RulesDependency, PlaytestingStateTokens.ToToken(rules.State), elapsedMs);
                break;
        }
    }

    /// <summary>
    /// The freshness check's unavailable Decks dependency on <paramref name="route"/>
    /// (<see cref="ActionRoute"/> or <see cref="AdvanceRoute"/>). A fresh answer logs nothing,
    /// and the caller reports a stale one through its command event.
    /// </summary>
    public static void Freshness(ILogger logger, string route, PlaytestFreshness freshness, double elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(freshness);
        if (freshness is PlaytestFreshness.DecksUnavailable decks)
        {
            DiagnosticEvents.PlaytestDependencyUnavailable(
                logger, route, DecksDependency, DecksStateTokens.ToToken(decks.State), elapsedMs);
        }
    }
}
