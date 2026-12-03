using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The operation rules several areas share; each answers one message per broken rule.</summary>
internal static class AppOpenApiAreaRules
{
    /// <summary>A session-only operation declares no <c>security</c>.</summary>
    public static IEnumerable<string> SessionOnly(string path, string method, JsonElement operation)
    {
        if (operation.TryGetProperty("security", out _))
        {
            yield return $"{method} {path} is session-only but declares security.";
        }
    }

    /// <summary>The operation declares a response with <paramref name="status"/>.</summary>
    public static IEnumerable<string> Declares(string path, string method, JsonElement operation, string status)
    {
        if (!Responses(operation).Contains(status, StringComparer.Ordinal))
        {
            yield return $"{method} {path} declares no {status} response.";
        }
    }

    /// <summary>Of <paramref name="statuses"/>, the operation declares each one, in that order.</summary>
    public static IEnumerable<string> DeclaresAll(string path, string method, JsonElement operation, string[] statuses)
    {
        var declared = Responses(operation).Where(status => statuses.Contains(status, StringComparer.Ordinal)).ToArray();
        if (!declared.SequenceEqual(statuses, StringComparer.Ordinal))
        {
            yield return $"{method} {path} declares [{string.Join(", ", declared)}] of [{string.Join(", ", statuses)}].";
        }
    }

    /// <summary>The operation declares exactly <paramref name="statuses"/>.</summary>
    public static IEnumerable<string> Statuses(string path, string method, JsonElement operation, string[] statuses)
    {
        var declared = Responses(operation).ToArray();
        if (!declared.SequenceEqual(statuses, StringComparer.Ordinal))
        {
            yield return $"{method} {path} declares [{string.Join(", ", declared)}], expected [{string.Join(", ", statuses)}].";
        }
    }

    private static IEnumerable<string> Responses(JsonElement operation) =>
        operation.GetProperty("responses").EnumerateObject().Select(static response => response.Name);
}
