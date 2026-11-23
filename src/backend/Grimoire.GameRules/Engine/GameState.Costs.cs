namespace Grimoire.GameRules.Engine;

/// <summary>Costs, cost requests, cost reducers, and commander tax.</summary>
public sealed partial record GameState
{
    /// <summary>Adds the commander-tax increment to the designated commander's next cast.</summary>
    internal RulesResult<GameState> IncrementCommanderTax(string commanderDesignationId) =>
        throw new NotImplementedException();
}
