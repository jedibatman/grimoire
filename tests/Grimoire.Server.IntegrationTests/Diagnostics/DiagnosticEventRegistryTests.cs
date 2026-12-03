using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>
/// The event registry stays collision-free: every <see cref="LoggerMessageAttribute"/>
/// event id and name in the server is unique. Each feature's block checks live in
/// <c>DiagnosticEventRegistryTests.&lt;Feature&gt;.cs</c>.
/// </summary>
public sealed partial class DiagnosticEventRegistryTests
{
    private static readonly IReadOnlyList<(int Id, string Name, string Method)> Events = typeof(DiagnosticEvents).Assembly
        .GetTypes()
        .SelectMany(static type => type.GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Select(static method => (Method: method, Attribute: method.GetCustomAttribute<LoggerMessageAttribute>()))
        .Where(static entry => entry.Attribute is not null)
        .Select(static entry => (entry.Attribute!.EventId, entry.Attribute.EventName ?? string.Empty, $"{entry.Method.DeclaringType!.Name}.{entry.Method.Name}"))
        .ToList();

    [Fact]
    public void EveryEventIdAndNameIsUnique()
    {
        Assert.NotEmpty(Events);
        Assert.Empty(Events.GroupBy(static entry => entry.Id).Where(static group => group.Count() > 1).Select(static group => group.Key));
        Assert.Empty(Events.GroupBy(static entry => entry.Name).Where(static group => group.Count() > 1).Select(static group => group.Key));
    }
}
