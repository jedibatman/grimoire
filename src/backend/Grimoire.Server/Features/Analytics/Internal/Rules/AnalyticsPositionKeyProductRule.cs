using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>The grouping fields a position key hashes, from one collection group.</summary>
internal sealed record AnalyticsPositionIdentity(
    Guid? CatalogPrintId,
    string Game,
    string? Name,
    string? SetCode,
    string? CollectorNumber,
    string? Notes,
    string Finish,
    string Condition)
{
    public static AnalyticsPositionIdentity FromGroup(CollectionGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return new AnalyticsPositionIdentity(
            group.CatalogPrintId,
            group.Game,
            group.Name,
            group.SetCode,
            group.CollectorNumber,
            group.Notes,
            group.Finish,
            group.Condition);
    }
}

/// <summary>
/// The stable position key: <c>v1</c>, the print id as lowercase hyphenated text or <c>manual</c>,
/// game, name, set code, collector number, notes, finish, and condition, each absent value empty
/// and each value trimmed by <see cref="AnalyticsText.Trim"/>, joined with U+0000, hashed with
/// SHA-256 over UTF-8, and written as lowercase hex.
/// </summary>
internal sealed class AnalyticsPositionKeyProductRule : IProductRule
{
    public const string Version = "v1";
    public const string Manual = "manual";

    public static string Compute(AnalyticsPositionIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        string?[] fields =
        [
            Version,
            identity.CatalogPrintId is { } printId ? printId.ToString("D") : Manual,
            identity.Game,
            identity.Name,
            identity.SetCode,
            identity.CollectorNumber,
            identity.Notes,
            identity.Finish,
            identity.Condition
        ];

        var text = string.Join('\u0000', fields.Select(static field => AnalyticsText.Trim(field ?? string.Empty)));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
