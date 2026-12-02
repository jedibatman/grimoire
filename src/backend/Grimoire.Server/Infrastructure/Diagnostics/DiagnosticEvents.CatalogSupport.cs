using System.Text.RegularExpressions;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog support events, in the <c>1500</c>–<c>1509</c> sub-block of the catalog operations
/// block: the rules support manifest's load and its unavailability. Each process that loads the
/// manifest writes exactly one of them. They carry the file's base name, fixed tokens, the
/// header's format, parser version, and grammar digest reduced to safe tokens, counts, and
/// elapsed time: never card data or a directory.
/// </summary>
internal static partial class DiagnosticEvents
{
    private const string CatalogSupportTraceId = "catalog";
    private const string CatalogSupportRoute = "catalog_support_manifest";

    private static readonly string[] SupportManifestFileNames = ["rules_support_manifest.jsonl"];
    private static readonly string[] SupportManifestFormats = ["rules-support-manifest-v2"];
    private static readonly string[] SupportManifestUnavailableReasons =
        ["manifest_missing", "manifest_malformed", "manifest_version_mismatch"];

    public static void SupportManifestLoaded(
        ILogger logger,
        string fileName,
        string format,
        string parserVersion,
        long cardCount,
        long rowCount,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeFileName = OneOf(fileName, SupportManifestFileNames);
        var safeFormat = OneOf(format, SupportManifestFormats);
        var safeParserVersion = SafeParserVersion(parserVersion);
        LogSupportManifestLoaded(
            logger,
            CatalogSupportTraceId,
            CatalogSupportRoute,
            "loaded",
            safeFileName,
            safeFormat,
            safeParserVersion,
            cardCount,
            rowCount,
            elapsedMs);
    }

    /// <summary>
    /// The manifest is unavailable for <paramref name="reason"/>. The parser version and grammar
    /// digest are the header's when the file has one, and <c>none</c> otherwise.
    /// </summary>
    public static void SupportManifestUnavailable(
        ILogger logger,
        string fileName,
        string reason,
        string? parserVersion,
        string? grammarDigest,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeFileName = OneOf(fileName, SupportManifestFileNames);
        var safeReason = OneOf(reason, SupportManifestUnavailableReasons);
        var safeParserVersion = parserVersion is null ? "none" : SafeParserVersion(parserVersion);
        var safeGrammarDigest = grammarDigest is null ? "none" : SafeDigest(grammarDigest);
        LogSupportManifestUnavailable(
            logger,
            CatalogSupportTraceId,
            CatalogSupportRoute,
            "unavailable",
            safeFileName,
            safeReason,
            safeParserVersion,
            safeGrammarDigest,
            elapsedMs);
    }

    /// <summary>A parser version such as <c>oracle-parser-2</c>; anything else is <c>unknown</c>.</summary>
    private static string SafeParserVersion(string value) =>
        ParserVersionPattern().IsMatch(value) ? value : "unknown";

    /// <summary>Exactly 64 lowercase hexadecimal digits; anything else is <c>unknown</c>.</summary>
    private static string SafeDigest(string value) =>
        LowercaseDigestPattern().IsMatch(value) ? value : "unknown";

    [GeneratedRegex("^[a-z][a-z0-9-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex ParserVersionPattern();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex LowercaseDigestPattern();

    [LoggerMessage(EventId = 1500, EventName = "SupportManifestLoaded", Level = LogLevel.Information,
        Message = "Support manifest loaded traceId={traceId} route={route} outcome={outcome} fileName={fileName} format={format} parserVersion={parserVersion} cardCount={cardCount} rowCount={rowCount} elapsedMs={elapsedMs}")]
    private static partial void LogSupportManifestLoaded(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string fileName,
        string format,
        string parserVersion,
        long cardCount,
        long rowCount,
        double elapsedMs);

    [LoggerMessage(EventId = 1501, EventName = "SupportManifestUnavailable", Level = LogLevel.Warning,
        Message = "Support manifest unavailable traceId={traceId} route={route} outcome={outcome} fileName={fileName} reason={reason} parserVersion={parserVersion} grammarDigest={grammarDigest} elapsedMs={elapsedMs}")]
    private static partial void LogSupportManifestUnavailable(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string fileName,
        string reason,
        string parserVersion,
        string grammarDigest,
        double elapsedMs);
}
