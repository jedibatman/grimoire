using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.GameRules.Canonical;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>The request members of the playtest routes, camelCase as the browser sends them.</summary>
internal static class PlaytestRequestFields
{
    public const string Body = "body";
    public const string OpponentDeckIds = "opponentDeckIds";
    public const string CommandId = "commandId";
    public const string ExpectedStateHash = "expectedStateHash";
    public const string ActionId = "actionId";
    public const string Choices = "choices";

    public const string TargetObjectId = "targetObjectId";
    public const string TargetPlayerId = "targetPlayerId";
    public const string ScryBottom = "scryBottom";
    public const string PayLife = "payLife";
    public const string XValue = "xValue";
    public const string ManaColor = "manaColor";
    public const string RevealCardId = "revealCardId";
    public const string LibraryCardId = "libraryCardId";
    public const string Attackers = "attackers";
    public const string Blockers = "blockers";
    public const string ObjectIds = "objectIds";
}

/// <summary>
/// The browser choices and the engine inputs they carry (design Decision 6). Only these eleven
/// keys bind to an engine input; any other key is passed on under a name no legal action
/// declares, so the engine's own bind answers it as <c>unexpected_action_args</c>, after it
/// resolves the action identifier. <c>attackers</c> and <c>blockers</c> carry a list of
/// published option values, each a row the engine reads as a map; <c>objectIds</c> carries a
/// list of published object identifiers, the hand cards a mulligan puts on the bottom.
/// </summary>
internal static class PlaytestChoices
{
    /// <summary>The prefix of an unrecognized choice key; no engine input key contains a colon.</summary>
    private const string UnrecognizedPrefix = "unrecognized_choice:";

    private static readonly ImmutableArray<(string Choice, string Input)> Pairs =
    [
        (PlaytestRequestFields.TargetObjectId, "target_object_id"),
        (PlaytestRequestFields.TargetPlayerId, "target_player_id"),
        (PlaytestRequestFields.ScryBottom, "scry_bottom"),
        (PlaytestRequestFields.PayLife, "pay_life"),
        (PlaytestRequestFields.XValue, "x_value"),
        (PlaytestRequestFields.ManaColor, "color"),
        (PlaytestRequestFields.RevealCardId, "reveal_card_id"),
        (PlaytestRequestFields.LibraryCardId, "library_card_id"),
        (PlaytestRequestFields.Attackers, "attackers"),
        (PlaytestRequestFields.Blockers, "blockers"),
        (PlaytestRequestFields.ObjectIds, "object_ids"),
    ];

    /// <summary>The engine input key a choice carries, or null for any other key.</summary>
    public static string? InputOf(string choice) =>
        Pairs.FirstOrDefault(pair => string.Equals(pair.Choice, choice, StringComparison.Ordinal)).Input;

    /// <summary>The choice that carries an engine input, or null when the browser cannot supply it.</summary>
    public static string? ChoiceOf(string input) =>
        Pairs.FirstOrDefault(pair => string.Equals(pair.Input, input, StringComparison.Ordinal)).Choice;

    /// <summary>
    /// The engine input of a <c>choices</c> object: each recognized key under its engine name,
    /// each other key under a name no action declares, and each value as the rules value of
    /// its JSON. A value of the wrong type is passed on unchanged; it matches no published
    /// option, so the session port rejects it with the engine's own reason.
    /// </summary>
    public static RulesMap Map(JsonElement? choices)
    {
        if (choices is not { ValueKind: JsonValueKind.Object } members)
        {
            return RulesValue.EmptyMap;
        }

        return RulesValue.Map(members.EnumerateObject().Select(static member =>
            KeyValuePair.Create(InputOf(member.Name) ?? UnrecognizedPrefix + member.Name, ValueOf(member.Value))));
    }

    private static RulesValue ValueOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => RulesValue.FromString(value.GetString()!),
        JsonValueKind.True => RulesValue.FromBoolean(true),
        JsonValueKind.False => RulesValue.FromBoolean(false),
        JsonValueKind.Number when value.TryGetInt64(out var integer) => RulesValue.FromInt64(integer),
        JsonValueKind.Number => RulesValue.FromString(value.GetRawText()),
        JsonValueKind.Array => RulesValue.List(value.EnumerateArray().Select(ValueOf)),
        JsonValueKind.Object => RulesValue.Map(value.EnumerateObject().Select(static member =>
            KeyValuePair.Create(member.Name, ValueOf(member.Value)))),
        _ => RulesValue.Null,
    };
}

/// <summary>A start or readiness body: the opponents as sent, unparsed, in request order.</summary>
internal sealed record PlaytestTableBody(ImmutableArray<string> OpponentDeckIds)
{
    /// <summary>Only the type name and the opponent count: the body carries deck identifiers.</summary>
    public override string ToString() => $"{nameof(PlaytestTableBody)} {{ Opponents = {OpponentDeckIds.Length} }}";
}

/// <summary>An action command, with its mapped engine input and its request digest.</summary>
internal sealed record PlaytestActionCommand(
    Guid CommandId,
    string ExpectedStateHash,
    string ActionId,
    RulesMap Input,
    string RequestDigest)
{
    /// <summary>Only the type name: the command carries an action identifier, choice values, and a state hash.</summary>
    public override string ToString() => nameof(PlaytestActionCommand);
}

/// <summary>A continue command and its request digest.</summary>
internal sealed record PlaytestAdvanceCommand(Guid CommandId, string ExpectedStateHash, string RequestDigest)
{
    /// <summary>Only the type name: the command carries a state hash.</summary>
    public override string ToString() => nameof(PlaytestAdvanceCommand);
}

/// <summary>A read body: its root object, the 413, or the field errors of the 400.</summary>
internal sealed record PlaytestBodyRead(bool TooLarge, JsonElement? Root, IReadOnlyDictionary<string, IReadOnlyList<string>> Errors)
{
    /// <summary>Only the outcome: the root is the caller's raw JSON.</summary>
    public override string ToString() =>
        $"{nameof(PlaytestBodyRead)} {{ TooLarge = {TooLarge}, HasRoot = {Root.HasValue}, ErrorCount = {Errors.Count} }}";

    public static PlaytestBodyRead Refused { get; } = new(true, null, new Dictionary<string, IReadOnlyList<string>>());
}

/// <summary>
/// Reads playtest request bodies by hand, up to <see cref="MaxBodyBytes"/>, so the transport
/// decides every syntax failure itself. Nothing here logs, and no caller value reaches an error
/// message.
/// </summary>
internal static class PlaytestRequestBodies
{
    /// <summary>The largest accepted body: 16 KiB (design Decision 6).</summary>
    public const int MaxBodyBytes = 16 * 1024;

    public const string Required = "can't be blank";
    public const string Invalid = "is invalid";
    public const string BodyNotObject = "must be a JSON object";

    private const int UuidLength = 36;
    private const string ActionKind = "action";
    private const string AdvanceKind = "advance";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 16,
    };

    /// <summary>
    /// The body's root object, or <see cref="PlaytestBodyRead.TooLarge"/> when its declared length
    /// or what is read exceeds the limit, or a <c>body</c> error when it is not one JSON object or
    /// a property name or string value cannot be decoded. A present <c>Content-Type</c> that is
    /// not JSON is not an object; a missing one is read as JSON.
    /// </summary>
    public static async Task<PlaytestBodyRead> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ContentLength > MaxBodyBytes)
        {
            return PlaytestBodyRead.Refused;
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        try
        {
            while (length < buffer.Length)
            {
                var read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return PlaytestBodyRead.Refused;
        }

        if (length > MaxBodyBytes)
        {
            return PlaytestBodyRead.Refused;
        }

        if ((!string.IsNullOrEmpty(request.ContentType) && !request.HasJsonContentType()) || length == 0)
        {
            return NotAnObject();
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length), DocumentOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return NotAnObject();
            }

            DecodeStrings(document.RootElement);
            return new PlaytestBodyRead(false, document.RootElement.Clone(), new Dictionary<string, IReadOnlyList<string>>());
        }
        catch (JsonException)
        {
            return NotAnObject();
        }
        catch (InvalidOperationException)
        {
            // A lone surrogate escape inside a property name or string value.
            return Undecodable();
        }
    }

    /// <summary>
    /// Decodes every property name and string value once. <see cref="JsonDocument"/> decodes
    /// strings only when read, so a string that cannot become UTF-16 would otherwise throw
    /// later, outside the body read, and answer 500.
    /// </summary>
    private static void DecodeStrings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    DecodeStrings(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    DecodeStrings(item);
                }

                break;
            case JsonValueKind.String:
                _ = element.GetString();
                break;
        }
    }

    /// <summary>
    /// <c>opponentDeckIds</c> must be an array. Each element goes on as sent: a string as its
    /// value and any other JSON value as its raw text, so readiness answers a malformed
    /// identifier with its own message, in its own order.
    /// </summary>
    public static PlaytestTableBody? Table(JsonElement root, Dictionary<string, List<string>> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (!root.TryGetProperty(PlaytestRequestFields.OpponentDeckIds, out var opponents) || opponents.ValueKind == JsonValueKind.Null)
        {
            Add(errors, PlaytestRequestFields.OpponentDeckIds, Required);
            return null;
        }

        if (opponents.ValueKind != JsonValueKind.Array)
        {
            Add(errors, PlaytestRequestFields.OpponentDeckIds, Invalid);
            return null;
        }

        return new PlaytestTableBody([.. opponents.EnumerateArray().Select(static item =>
            item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText())]);
    }

    /// <summary>
    /// An action command: <c>commandId</c> (a UUID), <c>expectedStateHash</c>, <c>actionId</c>,
    /// and an optional <c>choices</c> object. Unknown top-level members are ignored and do not
    /// count toward the digest.
    /// </summary>
    public static PlaytestActionCommand? Action(JsonElement root, Dictionary<string, List<string>> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var commandId = CommandId(root, errors);
        var expected = RequiredString(root, PlaytestRequestFields.ExpectedStateHash, errors);
        var actionId = RequiredString(root, PlaytestRequestFields.ActionId, errors);
        JsonElement? choices = null;
        if (root.TryGetProperty(PlaytestRequestFields.Choices, out var sent) && sent.ValueKind != JsonValueKind.Null)
        {
            if (sent.ValueKind == JsonValueKind.Object)
            {
                choices = sent;
            }
            else
            {
                Add(errors, PlaytestRequestFields.Choices, Invalid);
            }
        }

        if (errors.Count > 0 || commandId is not { } id || expected is null || actionId is null)
        {
            return null;
        }

        var digest = Digest(writer =>
        {
            writer.WritePropertyName(PlaytestRequestFields.ActionId);
            writer.WriteStringValue(actionId);
            writer.WritePropertyName(PlaytestRequestFields.Choices);
            if (choices is { } values)
            {
                WriteCanonical(writer, values);
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }

            writer.WritePropertyName(PlaytestRequestFields.CommandId);
            writer.WriteStringValue(id.ToString("D", CultureInfo.InvariantCulture));
            writer.WritePropertyName(PlaytestRequestFields.ExpectedStateHash);
            writer.WriteStringValue(expected);
            writer.WritePropertyName("kind");
            writer.WriteStringValue(ActionKind);
        });

        return new PlaytestActionCommand(id, expected, actionId, PlaytestChoices.Map(choices), digest);
    }

    /// <summary>A continue command: <c>commandId</c> (a UUID) and <c>expectedStateHash</c>.</summary>
    public static PlaytestAdvanceCommand? Advance(JsonElement root, Dictionary<string, List<string>> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var commandId = CommandId(root, errors);
        var expected = RequiredString(root, PlaytestRequestFields.ExpectedStateHash, errors);
        if (errors.Count > 0 || commandId is not { } id || expected is null)
        {
            return null;
        }

        var digest = Digest(writer =>
        {
            writer.WritePropertyName(PlaytestRequestFields.CommandId);
            writer.WriteStringValue(id.ToString("D", CultureInfo.InvariantCulture));
            writer.WritePropertyName(PlaytestRequestFields.ExpectedStateHash);
            writer.WriteStringValue(expected);
            writer.WritePropertyName("kind");
            writer.WriteStringValue(AdvanceKind);
        });

        return new PlaytestAdvanceCommand(id, expected, digest);
    }

    /// <summary>Only the 36-character hyphenated UUID form, in either case.</summary>
    public static Guid? Identifier(string? value) =>
        value is { Length: UuidLength } && Guid.TryParseExact(value, "D", out var id) ? id : null;

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Freeze(Dictionary<string, List<string>> errors) =>
        errors.ToDictionary(static entry => entry.Key, static entry => (IReadOnlyList<string>)entry.Value, StringComparer.Ordinal);

    private static PlaytestBodyRead Undecodable() =>
        new(false, null, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [PlaytestRequestFields.Body] = [Invalid],
        });

    private static PlaytestBodyRead NotAnObject() =>
        new(false, null, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [PlaytestRequestFields.Body] = [BodyNotObject],
        });

    private static Guid? CommandId(JsonElement root, Dictionary<string, List<string>> errors)
    {
        if (!root.TryGetProperty(PlaytestRequestFields.CommandId, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            Add(errors, PlaytestRequestFields.CommandId, Required);
            return null;
        }

        if (value.ValueKind != JsonValueKind.String || Identifier(value.GetString()) is not { } id)
        {
            Add(errors, PlaytestRequestFields.CommandId, Invalid);
            return null;
        }

        return id;
    }

    private static string? RequiredString(JsonElement root, string member, Dictionary<string, List<string>> errors)
    {
        if (!root.TryGetProperty(member, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            Add(errors, member, Required);
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            Add(errors, member, Invalid);
            return null;
        }

        var text = value.GetString()!;
        if (text.Length == 0)
        {
            Add(errors, member, Required);
            return null;
        }

        return text;
    }

    private static void Add(Dictionary<string, List<string>> errors, string member, string message)
    {
        if (!errors.TryGetValue(member, out var messages))
        {
            errors[member] = messages = [];
        }

        messages.Add(message);
    }

    /// <summary>
    /// The SHA-256, as lowercase hexadecimal, of one JSON object whose members
    /// <paramref name="members"/> writes in ordinal key order.
    /// </summary>
    private static string Digest(Action<Utf8JsonWriter> members)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    /// <summary>A JSON value with every object's members in ordinal key order and numbers as sent.</summary>
    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var member in value.EnumerateObject().OrderBy(static member => member.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(member.Name);
                    WriteCanonical(writer, member.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(value.GetRawText(), skipInputValidation: true);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
