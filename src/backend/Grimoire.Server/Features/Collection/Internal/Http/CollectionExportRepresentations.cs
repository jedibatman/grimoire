using Grimoire.Server.Features.Collection.Internal.Portability;

namespace Grimoire.Server.Features.Collection.Internal.Http;

// The browser wire shape of GET /app-api/collection/export/{format}/summary (design, Export
// Summary): camelCase members, as the import envelopes; reason values are snake_case tokens.

/// <summary>
/// The export summary: the format, the owner's copies, the copies the format writes, and the
/// copies it leaves out by reason, only reasons with a copy, in the format's reason order.
/// </summary>
internal sealed record CollectionExportSummaryResponse(
    string Format,
    int Copies,
    int CopiesIncluded,
    IReadOnlyList<CollectionExportLeftOutResponse> LeftOut)
{
    public static CollectionExportSummaryResponse From(string format, CollectionExportSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return new(
            format,
            summary.Copies,
            summary.CopiesIncluded,
            [.. summary.LeftOut.Select(static leftOut => new CollectionExportLeftOutResponse(leftOut.Reason, leftOut.Copies))]);
    }
}

/// <summary>The copies left out for one reason token, such as <c>not_magic</c>.</summary>
internal sealed record CollectionExportLeftOutResponse(string Reason, int Copies);
