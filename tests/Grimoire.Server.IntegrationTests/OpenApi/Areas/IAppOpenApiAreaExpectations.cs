using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>
/// One API area's expectations for the application OpenAPI document. Each area lives in its own
/// file and is found by reflection, so a change to an area's operations edits only that file.
/// </summary>
public interface IAppOpenApiAreaExpectations
{
    /// <summary>The area's name, used in failure messages.</summary>
    string Area { get; }

    /// <summary>The path prefixes the area owns: a path belongs to it when it equals one or continues it with <c>/</c>.</summary>
    IReadOnlyList<string> PathPrefixes { get; }

    /// <summary>The one tag every operation of the area carries.</summary>
    string Tag { get; }

    /// <summary>The area's document paths.</summary>
    IReadOnlyList<string> Paths { get; }

    /// <summary>
    /// The problem types each problem response names, keyed <c>"method path status"</c>, in the
    /// order the response declares them.
    /// </summary>
    IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; }

    /// <summary>The area's own operation rules; answers one message per broken rule.</summary>
    IEnumerable<string> CheckOperation(string path, string method, JsonElement operation);
}
