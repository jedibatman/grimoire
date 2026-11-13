namespace Grimoire.Server.Http;

/// <summary>
/// Fixed RFC 9457 <c>type</c> URNs shared by target API endpoints.
/// </summary>
internal static class ProblemTypes
{
    public const string Validation = "urn:grimoire:problem:validation";

    public const string Unauthenticated = "urn:grimoire:problem:unauthenticated";
}
