using Microsoft.EntityFrameworkCore;

// Deliberate violations of the feature and infrastructure dependency rules. They live
// in the test assembly so the rules can be shown to fail; the server assembly never
// contains them.

namespace Grimoire.Server.Features.ProbeA.Internal
{
    internal sealed class ProbeAImplementation;

    internal sealed class ProbeAService : Contracts.IProbeAService;

    internal sealed class ProbeAOwnedDbContext : DbContext;
}

namespace Grimoire.Server.Features.ProbeA.Contracts
{
    internal interface IProbeAService;

    // Violation: a contract exposes its own feature's internal implementation.
    internal static class LeakyProbeAContract
    {
        public static Internal.ProbeAImplementation Create() => new();
    }
}

namespace Grimoire.Server.Features.ProbeB.Internal
{
    // Violation: one feature's internals reference another feature's internals.
    internal static class ProbeBConsumer
    {
        public static ProbeA.Internal.ProbeAImplementation Use() => new();
    }
}

namespace Grimoire.Server.Infrastructure.ArchitectureProbe
{
    // Violation: infrastructure references a feature's internals.
    internal static class InfrastructureProbeConsumer
    {
        public static Features.ProbeA.Internal.ProbeAImplementation Use() => new();
    }

    // Violation: a feature contract implemented outside the feature's internals.
    internal sealed class MisplacedProbeAService : Features.ProbeA.Contracts.IProbeAService;

    // Violation: infrastructure maps a feature-owned DbContext.
    internal sealed class MisplacedProbeDbContext : DbContext;
}

// Violation visible only in a method body: a global-namespace consumer, shaped like the
// top-level Program, that reaches a feature's internals inside an async state machine
// and a lambda, never in a signature.
internal static class GlobalProbeConsumer
{
    public static async Task<int> UseAsync()
    {
        await Task.Yield();
        var implementation = new Grimoire.Server.Features.ProbeA.Internal.ProbeAImplementation();
        Func<int> hash = () => implementation.GetHashCode();
        return hash();
    }
}
