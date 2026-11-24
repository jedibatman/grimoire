using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The post-grant fact check asks each step for its facts with the order of every
/// registered step, so a step can choose its facts by which other steps are registered.
/// No database is needed: the facts are chosen before any is evaluated.
/// </summary>
public sealed class MigrationStepPrivilegeFactsTests
{
    [Fact]
    public void AStepOverridingPrivilegeFactsForReceivesTheOrderOfEveryRegisteredStep()
    {
        var overriding = new OrderAwareStep(MigrationStepOrder.DeckShape);
        var plain = new PlainStep(MigrationStepOrder.CollectionShape);
        var rules = new PlainStep(MigrationStepOrder.RulesShape);
        var runner = CreateRunner(overriding, plain, rules);

        var facts = runner.StepPrivilegeFacts([overriding]);

        Assert.Equal(
            [MigrationStepOrder.CollectionShape, MigrationStepOrder.DeckShape, MigrationStepOrder.RulesShape],
            overriding.ReceivedOrders?.Order());
        Assert.Equal(["rules step registered"], facts.Select(static fact => fact.Violation));
    }

    [Fact]
    public void TheOverridingStepSeesOnlyTheStepsActuallyRegistered()
    {
        var overriding = new OrderAwareStep(MigrationStepOrder.DeckShape);
        var runner = CreateRunner(overriding, new PlainStep(MigrationStepOrder.CollectionShape));

        var facts = runner.StepPrivilegeFacts([overriding]);

        Assert.Equal(
            [MigrationStepOrder.CollectionShape, MigrationStepOrder.DeckShape],
            overriding.ReceivedOrders?.Order());
        Assert.Equal(["no rules step"], facts.Select(static fact => fact.Violation));
    }

    [Fact]
    public void AStepThatDoesNotOverrideAssertsItsPrivilegeFacts()
    {
        var plain = new PlainStep(MigrationStepOrder.CollectionShape);
        var runner = CreateRunner(plain, new PlainStep(MigrationStepOrder.RulesShape));

        var facts = runner.StepPrivilegeFacts([plain]);

        Assert.Equal(plain.PrivilegeFacts, facts);
    }

    private static PlatformMigrationRunner CreateRunner(params IMigrationStep[] steps)
    {
        // Choosing facts reads only the registered steps; the other collaborators are unused.
        return new PlatformMigrationRunner(
            new ConfigurationBuilder().Build(),
            [],
            null!,
            null!,
            null!,
            steps,
            NullLogger<PlatformMigrationRunner>.Instance);
    }

    private class PlainStep(int order) : IMigrationStep
    {
        public int Order => order;

        public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [new($"fact of {order}", "false")];

        public Task PreflightAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RunAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public IReadOnlyList<string> GrantStatements(string quotedWebRole) => [];
    }

    private sealed class OrderAwareStep(int order) : PlainStep(order), IMigrationStep
    {
        public IReadOnlySet<int>? ReceivedOrders { get; private set; }

        public IReadOnlyList<PrivilegeFact> PrivilegeFactsFor(IReadOnlySet<int> registeredOrders)
        {
            ReceivedOrders = registeredOrders;

            return registeredOrders.Contains(MigrationStepOrder.RulesShape)
                ? [new("rules step registered", "false")]
                : [new("no rules step", "false")];
        }
    }
}
