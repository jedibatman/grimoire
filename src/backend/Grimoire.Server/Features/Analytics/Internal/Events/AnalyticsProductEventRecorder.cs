using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Analytics.Internal.Events;

/// <summary>A submitted body as the transport read it, before any member is bound.</summary>
internal abstract record AnalyticsProductEventPayload
{
    private AnalyticsProductEventPayload()
    {
    }

    /// <summary>The body is larger than the transport accepts.</summary>
    public sealed record TooLarge : AnalyticsProductEventPayload;

    /// <summary>The body is missing, empty, not JSON by media type, not valid JSON, or not a JSON object.</summary>
    public sealed record Unreadable : AnalyticsProductEventPayload;

    /// <summary>A JSON object.</summary>
    public sealed record Document(JsonElement Root) : AnalyticsProductEventPayload;
}

/// <summary>What one submission did.</summary>
internal abstract record AnalyticsProductEventOutcome
{
    private AnalyticsProductEventOutcome()
    {
    }

    /// <summary>The event was stored under the caller.</summary>
    public sealed record Recorded : AnalyticsProductEventOutcome;

    /// <summary>The analytics gate is closed; nothing was read or stored.</summary>
    public sealed record Unavailable(AnalyticsState State) : AnalyticsProductEventOutcome;

    /// <summary>The body is larger than the transport accepts; nothing was stored.</summary>
    public sealed record TooLarge : AnalyticsProductEventOutcome;

    /// <summary>
    /// The event was refused and nothing was stored. <see cref="Errors"/> names each failing
    /// wire member (top-level members by name, metadata members by their bare name, or
    /// <c>body</c> for an unreadable body) in wire order.
    /// </summary>
    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : AnalyticsProductEventOutcome;
}

/// <summary>
/// Records a browser-submitted product event under the current user:
/// <list type="number">
/// <item>the analytics gate, so a closed gate answers before the body is read;</item>
/// <item>the body, read by the transport: a body over the limit or one that is not a JSON
/// object refuses under <c>body</c>;</item>
/// <item>the members: a top-level member that is not a string reads as none, so a
/// <c>deviceClass</c> of another JSON type is stored as <c>unknown</c>, an optional context or
/// intent of another type is none, and a required member of another type is refused by the
/// vocabulary rule as missing (answered <c>is invalid</c>, since a value was sent).
/// <c>metadata</c> must be an object or <see langword="null"/>, or it refuses under its own
/// name. The vocabulary rule decides the rest. Unknown members anywhere are ignored, so the
/// body can never name the owner;</item>
/// <item>one insert, then one recorded event with the categorical fields only.</item>
/// </list>
/// A refusal logs its reason and failing field keys only, never a value.
/// </summary>
internal sealed class AnalyticsProductEventRecorder(
    IAnalyticsStateProbe probe,
    IDbContextFactory<AnalyticsDbContext> contexts,
    TimeProvider time,
    ILogger<AnalyticsProductEventRecorder> logger)
{
    public const string BodyField = "body";
    public const string DeviceClassField = "deviceClass";
    public const string MetadataField = "metadata";

    public const string BlankMessage = "can't be blank";
    public const string InvalidMessage = "is invalid";

    private const string ValidationReason = "validation";
    private const string MalformedReason = "malformed";
    private const string TooLargeReason = "too_large";

    /// <summary>The top-level members in wire order; metadata members follow them.</summary>
    private static readonly string[] TopLevelFields =
    [
        AnalyticsProductEventProductRule.EventNameField,
        AnalyticsProductEventProductRule.SurfaceField,
        DeviceClassField,
        AnalyticsProductEventProductRule.AcquisitionContextField,
        AnalyticsProductEventProductRule.ValueIntentField,
        MetadataField
    ];

    /// <param name="ownerId">The current user; the body never chooses the owner.</param>
    /// <param name="readPayload">Reads the body; called only once the gate is open.</param>
    /// <param name="cancellationToken">The request's token.</param>
    public async Task<AnalyticsProductEventOutcome> RecordAsync(
        Guid ownerId,
        Func<CancellationToken, Task<AnalyticsProductEventPayload>> readPayload,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readPayload);

        var started = time.GetTimestamp();
        var state = await probe.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            DiagnosticEvents.AnalyticsProductEventsUnavailable(logger, StateToken(state.State), Elapsed(started));
            return new AnalyticsProductEventOutcome.Unavailable(state.State);
        }

        switch (await readPayload(cancellationToken))
        {
            case AnalyticsProductEventPayload.TooLarge:
                DiagnosticEvents.AnalyticsProductEventRejected(logger, TooLargeReason, [BodyField], Elapsed(started));
                return new AnalyticsProductEventOutcome.TooLarge();

            case AnalyticsProductEventPayload.Document { Root: var root }:
                return await RecordDocumentAsync(ownerId, root, started, cancellationToken);

            default:
                DiagnosticEvents.AnalyticsProductEventRejected(logger, MalformedReason, [BodyField], Elapsed(started));
                return new AnalyticsProductEventOutcome.Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    [BodyField] = [InvalidMessage]
                });
        }
    }

    private async Task<AnalyticsProductEventOutcome> RecordDocumentAsync(
        Guid ownerId,
        JsonElement root,
        long started,
        CancellationToken cancellationToken)
    {
        var sent = new HashSet<string>(StringComparer.Ordinal);
        var body = new AnalyticsProductEventBody(
            Text(root, AnalyticsProductEventProductRule.EventNameField, sent),
            Text(root, AnalyticsProductEventProductRule.SurfaceField, sent),
            Text(root, DeviceClassField, sent),
            Text(root, AnalyticsProductEventProductRule.AcquisitionContextField, sent),
            Text(root, AnalyticsProductEventProductRule.ValueIntentField, sent),
            Metadata(root, out var metadataRefused));

        var result = AnalyticsProductEventProductRule.Normalize(body);
        if (result is AnalyticsProductEventResult.Accepted { Event: var accepted } && !metadataRefused)
        {
            await InsertAsync(ownerId, accepted, cancellationToken);
            DiagnosticEvents.AnalyticsProductEventRecorded(
                logger,
                accepted.EventName,
                accepted.Surface,
                accepted.DeviceClass,
                accepted.AcquisitionContext,
                accepted.ValueIntent,
                Elapsed(started));
            return new AnalyticsProductEventOutcome.Recorded();
        }

        var ruleFields = result is AnalyticsProductEventResult.Rejected { FieldKeys: var keys } ? keys : [];
        var errors = Errors(sent, metadataRefused, ruleFields);
        DiagnosticEvents.AnalyticsProductEventRejected(logger, ValidationReason, errors.Keys, Elapsed(started));
        return new AnalyticsProductEventOutcome.Invalid(errors);
    }

    private async Task InsertAsync(Guid ownerId, AnalyticsNormalizedProductEvent accepted, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.ProductEvents.Add(new ProductEventRow
        {
            Id = Guid.NewGuid(),
            EventName = accepted.EventName,
            Surface = accepted.Surface,
            DeviceClass = accepted.DeviceClass,
            AcquisitionContext = accepted.AcquisitionContext,
            ValueIntent = accepted.ValueIntent,
            Metadata = JsonSerializer.Serialize(accepted.Metadata),
            UserId = ownerId,
            InsertedAt = StoredNow()
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Every failing member in wire order, each with one message: <see cref="BlankMessage"/>
    /// when a required member was absent or <see langword="null"/>, otherwise
    /// <see cref="InvalidMessage"/>.
    /// </summary>
    private static Dictionary<string, string[]> Errors(
        HashSet<string> sent,
        bool metadataRefused,
        IReadOnlyList<string> ruleFields)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var field in TopLevelFields)
        {
            if (field == MetadataField ? metadataRefused : ruleFields.Contains(field))
            {
                errors[field] = [field == MetadataField || sent.Contains(field) ? InvalidMessage : BlankMessage];
            }
        }

        foreach (var field in ruleFields)
        {
            errors.TryAdd(field, [InvalidMessage]);
        }

        return errors;
    }

    /// <summary>
    /// A string member's value, or none for an absent, <see langword="null"/>, or non-string
    /// member. Every member present with a value other than <see langword="null"/> is added to
    /// <paramref name="sent"/>.
    /// </summary>
    private static string? Text(JsonElement root, string name, HashSet<string> sent)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        sent.Add(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// The metadata members as raw JSON, a repeated member keeping its last value; absent or
    /// <see langword="null"/> is none, and any other JSON type than an object is refused.
    /// </summary>
    private static Dictionary<string, JsonElement>? Metadata(JsonElement root, out bool refused)
    {
        refused = false;
        if (!root.TryGetProperty(MetadataField, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            refused = true;
            return null;
        }

        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var member in value.EnumerateObject())
        {
            members[member.Name] = member.Value;
        }

        return members;
    }

    /// <summary>UTC now in whole seconds, as <c>timestamp(0) without time zone</c> holds it.</summary>
    private DateTime StoredNow()
    {
        var ticks = time.GetUtcNow().UtcTicks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;

    private static string StateToken(AnalyticsState state) =>
        state == AnalyticsState.Absent ? "absent" : "incompatible";
}
