using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>
/// The fields of a collection entry: a new entry's schema defaults, or an existing group's
/// stored fields with its copy count as <see cref="Quantity"/>.
/// </summary>
internal sealed record CollectionCardFields(
    Guid? CatalogPrintId,
    string? Game,
    string? Name,
    string? SetCode,
    string? CollectorNumber,
    long? Quantity,
    string? Finish,
    string? Condition,
    string? Notes)
{
    /// <summary>The <c>%Card{}</c> defaults: <c>mtg</c>, <c>unknown</c>, and <c>near_mint</c>.</summary>
    public static CollectionCardFields New { get; } =
        new(null, CollectionTokens.Mtg, null, null, null, null, CollectionTokens.UnknownFinish, CollectionTokens.NearMint, null);
}

/// <summary>What the print lookup must resolve before validation (Phoenix <c>resolve_catalog_print/2</c>).</summary>
internal enum CollectionPrintRequestKind
{
    /// <summary>No reference: Phoenix's <c>:missing</c>.</summary>
    None,

    /// <summary>Resolve <see cref="CollectionPrintRequest.Id"/> with the key-share lock.</summary>
    Lookup,

    /// <summary>A malformed supplied reference; nothing is looked up.</summary>
    Malformed
}

internal readonly record struct CollectionPrintRequest(CollectionPrintRequestKind Kind, Guid Id)
{
    public static CollectionPrintRequest None => new(CollectionPrintRequestKind.None, Guid.Empty);
}

/// <summary>The outcome of resolving a <see cref="CollectionPrintRequest"/>.</summary>
internal enum CollectionPrintResolutionKind
{
    None,
    Found,
    NotFound,
    Malformed
}

internal sealed record CollectionPrintResolution(CollectionPrintResolutionKind Kind, CatalogPrintReference? Print)
{
    public static CollectionPrintResolution None { get; } = new(CollectionPrintResolutionKind.None, null);

    public static CollectionPrintResolution NotFound { get; } = new(CollectionPrintResolutionKind.NotFound, null);

    public static CollectionPrintResolution Malformed { get; } = new(CollectionPrintResolutionKind.Malformed, null);

    public static CollectionPrintResolution Found(CatalogPrintReference print) => new(CollectionPrintResolutionKind.Found, print);
}

/// <summary>A valid resulting entry, ready to write.</summary>
internal sealed record CollectionCardDraft(
    Guid? CatalogPrintId,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    int Quantity,
    string Finish,
    string Condition,
    string? Notes);

/// <summary>
/// The changeset outcome: the resulting fields and the field errors, each field's messages
/// in Phoenix's <c>ChangesetJSON</c> order (the most recently added first).
/// </summary>
internal sealed record CollectionChangesetResult(
    CollectionCardFields Fields,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Errors)
{
    public bool IsValid => Errors.Count == 0;

    public CollectionCardDraft ToDraft()
    {
        if (!IsValid)
        {
            throw new InvalidOperationException("An invalid changeset has no draft.");
        }

        return new CollectionCardDraft(
            Fields.CatalogPrintId,
            Fields.Game!,
            Fields.Name!,
            Fields.SetCode,
            Fields.CollectorNumber,
            checked((int)Fields.Quantity!.Value),
            Fields.Finish!,
            Fields.Condition!,
            Fields.Notes);
    }
}

/// <summary>
/// Phoenix <c>Card.changeset/4</c> after casting: catalog identity, the required fields, the
/// MTG catalog requirement, the quantity check, and the finish requirements, in that order,
/// with Ecto 3.13's semantics (migrate-collection design Decision 4):
/// <list type="bullet">
/// <item>A raw cast value equal to the current one is no change, so it is neither
/// normalized nor rechecked by <c>validate_number</c>: a legacy <c>set_code</c> of
/// <c>neo</c> restated as <c>neo</c> stays <c>neo</c>. A changed value is normalized, and a
/// normalized value equal to the current one is no change either (<c>update_change</c>
/// through <c>put_change</c>).</item>
/// <item><c>validate_required</c> skips a field that already has an error, and drops the
/// change of a field it flags, so later checks see the current value again (a <c>null</c>
/// game falls back to <c>mtg</c> on a new entry).</item>
/// <item>Each field's messages read newest first, as <c>traverse_errors/2</c> builds them.</item>
/// </list>
/// The target adds three bounds (design Decision 11, the Target Collection Input Bounds
/// requirement): <c>catalog_print_id</c> <c>is invalid</c> where Phoenix's lookup raises,
/// <c>quantity</c> at most 5,000, and text at most 255 characters.
/// </summary>
internal sealed class CollectionChangesetProductRule : IProductRule
{
    public const int MaximumQuantity = 5000;
    public const int MaximumTextLength = 255;

    public const string Invalid = "is invalid";
    public const string Blank = "can't be blank";
    public const string UnknownPrint = "does not reference a known catalog print";
    public const string MagicNeedsPrint = "must reference a catalog print for Magic entries";
    public const string QuantityPositive = "must be greater than 0";
    public const string QuantityBound = "must be less than or equal to 5000";
    public const string FinishNewEntry = "must be selected for new collection entries";
    public const string FinishExistingEntry = "must be selected for collection entries";
    public const string FinishUnavailable = "is not available for the selected print";
    public const string TextTooLong = "should be at most 255 character(s)";

    /// <summary>
    /// Phoenix <c>requested_catalog_print_id/2</c>: the supplied reference when the member is
    /// present (<c>null</c> or blank meaning none), otherwise the existing group's.
    /// </summary>
    public static CollectionPrintRequest RequestedPrint(CollectionCardParams parameters, CollectionCardFields current)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(current);

        return parameters.CatalogPrintId.State switch
        {
            CollectionPrintParamState.Absent => current.CatalogPrintId is { } existing
                ? new CollectionPrintRequest(CollectionPrintRequestKind.Lookup, existing)
                : CollectionPrintRequest.None,
            CollectionPrintParamState.None => CollectionPrintRequest.None,
            CollectionPrintParamState.Valid => new CollectionPrintRequest(CollectionPrintRequestKind.Lookup, parameters.CatalogPrintId.Id),
            _ => new CollectionPrintRequest(CollectionPrintRequestKind.Malformed, Guid.Empty)
        };
    }

    /// <param name="current">The entry's current fields: <see cref="CollectionCardFields.New"/> on create.</param>
    /// <param name="isNew">Whether this is a create (Phoenix's <c>is_nil(card.id)</c>).</param>
    /// <param name="parameters">The cast <c>card</c> members.</param>
    /// <param name="resolution">The resolved print reference.</param>
    public static CollectionChangesetResult Apply(
        CollectionCardFields current,
        bool isNew,
        CollectionCardParams parameters,
        CollectionPrintResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(resolution);

        var changeset = new Changeset(current);

        // cast/4, in the permitted order.
        changeset.CastPrint(parameters.CatalogPrintId);
        changeset.Cast(CollectionFieldNames.Game, parameters.Game);
        changeset.Cast(CollectionFieldNames.Name, parameters.Name);
        changeset.Cast(CollectionFieldNames.SetCode, parameters.SetCode);
        changeset.Cast(CollectionFieldNames.CollectorNumber, parameters.CollectorNumber);
        changeset.CastQuantity(parameters.Quantity);
        changeset.Cast(CollectionFieldNames.Finish, parameters.Finish);
        changeset.Cast(CollectionFieldNames.Condition, parameters.Condition);
        changeset.Cast(CollectionFieldNames.Notes, parameters.Notes);

        // apply_catalog_identity/2.
        switch (resolution.Kind)
        {
            case CollectionPrintResolutionKind.Found:
                var print = resolution.Print!;
                changeset.Put(CollectionFieldNames.CatalogPrintId, print.Id);
                changeset.Put(CollectionFieldNames.Game, CollectionTokens.Mtg);
                changeset.Put(CollectionFieldNames.Name, print.Name);
                changeset.Put(CollectionFieldNames.SetCode, print.SetCode);
                changeset.Put(CollectionFieldNames.CollectorNumber, print.CollectorNumber);
                break;
            case CollectionPrintResolutionKind.NotFound:
                changeset.AddError(CollectionFieldNames.CatalogPrintId, UnknownPrint);
                break;
            case CollectionPrintResolutionKind.Malformed:
                changeset.AddError(CollectionFieldNames.CatalogPrintId, Invalid);
                break;
        }

        changeset.ValidateRequired(
            CollectionFieldNames.Game,
            CollectionFieldNames.Quantity,
            CollectionFieldNames.Finish,
            CollectionFieldNames.Condition);

        // validate_identity_requirements/1.
        if (changeset.Text(CollectionFieldNames.Game) == CollectionTokens.Mtg)
        {
            changeset.ValidateRequired(CollectionFieldNames.Name, CollectionFieldNames.SetCode, CollectionFieldNames.CollectorNumber);
            if (!changeset.HasPrintValue)
            {
                changeset.AddError(CollectionFieldNames.CatalogPrintId, MagicNeedsPrint);
            }
        }
        else
        {
            changeset.ValidateRequired(CollectionFieldNames.Name);
        }

        // validate_number(:quantity, greater_than: 0), plus the target's upper bound.
        if (changeset.QuantityChange is { } quantity)
        {
            if (quantity <= 0)
            {
                changeset.AddError(CollectionFieldNames.Quantity, QuantityPositive);
            }
            else if (quantity > MaximumQuantity)
            {
                changeset.AddError(CollectionFieldNames.Quantity, QuantityBound);
            }
        }

        ValidateFinish(changeset, current, isNew, resolution);

        // The target's storable-length bound, on the resulting text.
        foreach (var field in TextFields)
        {
            if (changeset.Text(field) is { } text && CodePoints(text) > MaximumTextLength)
            {
                changeset.AddError(field, TextTooLong);
            }
        }

        return changeset.Result();
    }

    private static readonly string[] TextFields =
    [
        CollectionFieldNames.Name,
        CollectionFieldNames.SetCode,
        CollectionFieldNames.CollectorNumber,
        CollectionFieldNames.Notes
    ];

    /// <summary>validate_finish_requirements/3 and validate_catalog_finish/3.</summary>
    private static void ValidateFinish(
        Changeset changeset,
        CollectionCardFields current,
        bool isNew,
        CollectionPrintResolution resolution)
    {
        var finish = changeset.Text(CollectionFieldNames.Finish);
        if (finish == CollectionTokens.UnknownFinish)
        {
            if (isNew)
            {
                changeset.AddError(CollectionFieldNames.Finish, FinishNewEntry);
            }
            else if (current.Finish != CollectionTokens.UnknownFinish)
            {
                changeset.AddError(CollectionFieldNames.Finish, FinishExistingEntry);
            }

            return;
        }

        if (changeset.Text(CollectionFieldNames.Game) != CollectionTokens.Mtg || !changeset.HasPrintValue)
        {
            return;
        }

        // catalog_print_for_validation/2: only a print resolved by this request is checked.
        if (resolution is { Kind: CollectionPrintResolutionKind.Found, Print: { } print } &&
            !CollectionFinishProductRule.IsAvailable(finish, print.IsNonfoilAvailable, print.IsFoilAvailable, print.IsEtchedAvailable))
        {
            changeset.AddError(CollectionFieldNames.Finish, FinishUnavailable);
        }
    }

    private static int CodePoints(string text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    /// <summary>A small model of an Ecto changeset over the nine fields.</summary>
    private sealed class Changeset(CollectionCardFields current)
    {
        private readonly Dictionary<string, object?> _changes = new(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, string>> _errors = [];
        private bool _printMalformedChange;

        public long? QuantityChange =>
            _changes.TryGetValue(CollectionFieldNames.Quantity, out var value) ? (long?)value : null;

        /// <summary>Whether <c>get_field(:catalog_print_id)</c> holds a value, malformed ones included.</summary>
        public bool HasPrintValue => _printMalformedChange || PrintId is not null;

        private Guid? PrintId => _changes.TryGetValue(CollectionFieldNames.CatalogPrintId, out var value)
            ? (Guid?)value
            : current.CatalogPrintId;

        public void CastPrint(CollectionPrintParam parameter)
        {
            switch (parameter.State)
            {
                case CollectionPrintParamState.None:
                    Change(CollectionFieldNames.CatalogPrintId, null);
                    break;
                case CollectionPrintParamState.Valid:
                    Change(CollectionFieldNames.CatalogPrintId, parameter.Id);
                    break;
                case CollectionPrintParamState.Malformed:
                    // The value is present but unusable; its error is added where Phoenix's
                    // lookup would have raised.
                    _changes.Remove(CollectionFieldNames.CatalogPrintId);
                    _printMalformedChange = true;
                    break;
            }
        }

        public void Cast(string field, CollectionParam<string?> parameter)
        {
            switch (parameter.State)
            {
                // cast/4 compares the raw value; update_change normalizes only a change.
                case CollectionParamState.Cast when Equals(Current(field), parameter.Raw):
                    _changes.Remove(field);
                    break;
                case CollectionParamState.Cast:
                    Change(field, parameter.Value);
                    break;
                case CollectionParamState.Invalid:
                    AddError(field, Invalid);
                    break;
            }
        }

        public void CastQuantity(CollectionParam<long?> parameter)
        {
            switch (parameter.State)
            {
                case CollectionParamState.Cast:
                    Change(CollectionFieldNames.Quantity, parameter.Value);
                    break;
                case CollectionParamState.Invalid:
                    AddError(CollectionFieldNames.Quantity, Invalid);
                    break;
            }
        }

        /// <summary><c>put_change/3</c>.</summary>
        public void Put(string field, object? value)
        {
            if (field == CollectionFieldNames.CatalogPrintId)
            {
                _printMalformedChange = false;
            }

            Change(field, value);
        }

        public void AddError(string field, string message) => _errors.Add(new(field, message));

        public void ValidateRequired(params string[] fields)
        {
            foreach (var field in fields)
            {
                if (IsMissing(field) && !_errors.Any(error => error.Key == field))
                {
                    AddError(field, Blank);
                    _changes.Remove(field);
                }
            }
        }

        public string? Text(string field) =>
            _changes.TryGetValue(field, out var value) ? (string?)value : Current(field) as string;

        public CollectionChangesetResult Result()
        {
            var fields = new CollectionCardFields(
                PrintId,
                Text(CollectionFieldNames.Game),
                Text(CollectionFieldNames.Name),
                Text(CollectionFieldNames.SetCode),
                Text(CollectionFieldNames.CollectorNumber),
                _changes.TryGetValue(CollectionFieldNames.Quantity, out var quantity) ? (long?)quantity : current.Quantity,
                Text(CollectionFieldNames.Finish),
                Text(CollectionFieldNames.Condition),
                Text(CollectionFieldNames.Notes));

            // traverse_errors/2 prepends each message, so a field's newest error comes first.
            var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var group in _errors.GroupBy(static error => error.Key, StringComparer.Ordinal))
            {
                errors[group.Key] = [.. group.Select(static error => error.Value).Reverse()];
            }

            return new CollectionChangesetResult(fields, errors);
        }

        private bool IsMissing(string field)
        {
            var value = _changes.TryGetValue(field, out var changed) ? changed : Current(field);
            return value is null || (value is string text && text.Length == 0);
        }

        /// <summary>A value equal to the current one is no change, as <c>put_change/3</c> decides.</summary>
        private void Change(string field, object? value)
        {
            if (Equals(Current(field), value))
            {
                _changes.Remove(field);
            }
            else
            {
                _changes[field] = value;
            }
        }

        private object? Current(string field) => field switch
        {
            CollectionFieldNames.CatalogPrintId => current.CatalogPrintId,
            CollectionFieldNames.Game => current.Game,
            CollectionFieldNames.Name => current.Name,
            CollectionFieldNames.SetCode => current.SetCode,
            CollectionFieldNames.CollectorNumber => current.CollectorNumber,
            CollectionFieldNames.Quantity => current.Quantity,
            CollectionFieldNames.Finish => current.Finish,
            CollectionFieldNames.Condition => current.Condition,
            CollectionFieldNames.Notes => current.Notes,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null)
        };
    }
}
