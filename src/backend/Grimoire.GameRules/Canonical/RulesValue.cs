using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Grimoire.GameRules.Canonical;

/// <summary>
/// A closed union of text, 64-bit integer, boolean, null, list, and string-keyed map. It carries
/// event details, error details, caller action arguments, and the values callers hash with
/// <see cref="CanonicalHash"/> or rank with <see cref="SeededRank"/>; every other library value is typed.
/// </summary>
/// <remarks>
/// Lists and maps compare by content: element by element, with ordinal keys, recursively. Records
/// that hold other immutable collections still compare those by reference.
/// </remarks>
public abstract record RulesValue
{
    private protected RulesValue()
    {
    }

    /// <summary>The null value.</summary>
    public static RulesNull Null => new();

    /// <summary>An empty map.</summary>
    public static RulesMap EmptyMap => new(SortedKeyed.Empty<RulesValue>());

    public static implicit operator RulesValue(string? value) => value is null ? Null : FromString(value);

    public static implicit operator RulesValue(long value) => FromInt64(value);

    public static implicit operator RulesValue(bool value) => FromBoolean(value);

    /// <summary>A text value.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static RulesText FromString(string value) => new(value ?? throw new ArgumentNullException(nameof(value)));

    /// <summary>A 64-bit integer value.</summary>
    public static RulesInteger FromInt64(long value) => new(value);

    /// <summary>A boolean value.</summary>
    public static RulesBoolean FromBoolean(bool value) => new(value);

    /// <summary>A list of values, in the given order.</summary>
    /// <exception cref="ArgumentException">An item is null.</exception>
    public static RulesList List(params IEnumerable<RulesValue> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToImmutableArray();
        if (list.Any(static item => item is null))
        {
            throw new ArgumentException("A list item is null; use RulesValue.Null.", nameof(items));
        }

        return new RulesList(list);
    }

    /// <summary>A map whose entries are held in ordinal key order.</summary>
    /// <exception cref="ArgumentException">Two entries share a key, or a key or value is null.</exception>
    public static RulesMap Map(params IEnumerable<KeyValuePair<string, RulesValue>> entries) =>
        TryCreateMap(entries, out var map, out var problem)
            ? map
            : throw new ArgumentException(problem, nameof(entries));

    /// <summary>A map whose entries are held in ordinal key order.</summary>
    /// <exception cref="ArgumentException">Two entries share a key, or a key or value is null.</exception>
    public static RulesMap Map(params IEnumerable<(string Key, RulesValue Value)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Map(entries.Select(static entry => KeyValuePair.Create(entry.Key, entry.Value)));
    }

    /// <summary>
    /// Builds a map, returning false instead of throwing when two entries share a key or a key or
    /// value is null. Nested maps were checked when they were built, so a map is never duplicate-keyed
    /// at any depth.
    /// </summary>
    public static bool TryCreateMap(IEnumerable<KeyValuePair<string, RulesValue>> entries, [NotNullWhen(true)] out RulesMap? map) =>
        TryCreateMap(entries, out map, out _);

    /// <inheritdoc cref="TryCreateMap(IEnumerable{KeyValuePair{string, RulesValue}}, out RulesMap?)"/>
    public static bool TryCreateMap(IEnumerable<(string Key, RulesValue Value)> entries, [NotNullWhen(true)] out RulesMap? map)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return TryCreateMap(entries.Select(static entry => KeyValuePair.Create(entry.Key, entry.Value)), out map, out _);
    }

    internal abstract void WriteTo(CanonicalWriter writer);

    private static bool TryCreateMap(
        IEnumerable<KeyValuePair<string, RulesValue>> entries,
        [NotNullWhen(true)] out RulesMap? map,
        out string problem)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var builder = SortedKeyed.Builder<RulesValue>();
        foreach (var entry in entries)
        {
            if (entry.Key is null || entry.Value is null)
            {
                (map, problem) = (null, "A map key or value is null; use RulesValue.Null for a null value.");
                return false;
            }

            if (builder.ContainsKey(entry.Key))
            {
                (map, problem) = (null, "The map has more than one entry for the key \"" + entry.Key + "\".");
                return false;
            }

            builder.Add(entry.Key, entry.Value);
        }

        (map, problem) = (new RulesMap(builder.ToImmutable()), string.Empty);
        return true;
    }
}

/// <summary>A text value.</summary>
public sealed record RulesText : RulesValue
{
    internal RulesText(string value) => Value = value;

    public string Value { get; }

    internal override void WriteTo(CanonicalWriter writer) => writer.WriteString(Value);
}

/// <summary>A 64-bit integer value.</summary>
public sealed record RulesInteger : RulesValue
{
    internal RulesInteger(long value) => Value = value;

    public long Value { get; }

    internal override void WriteTo(CanonicalWriter writer) => writer.WriteInteger(Value);
}

/// <summary>A boolean value.</summary>
public sealed record RulesBoolean : RulesValue
{
    internal RulesBoolean(bool value) => Value = value;

    public bool Value { get; }

    internal override void WriteTo(CanonicalWriter writer) => writer.WriteBoolean(Value);
}

/// <summary>The null value.</summary>
public sealed record RulesNull : RulesValue
{
    internal RulesNull()
    {
    }

    internal override void WriteTo(CanonicalWriter writer) => writer.WriteNull();
}

/// <summary>An ordered list of values.</summary>
public sealed record RulesList : RulesValue
{
    internal RulesList(ImmutableArray<RulesValue> items) => Items = items;

    public ImmutableArray<RulesValue> Items { get; }

    /// <summary>Element-wise, recursive equality.</summary>
    public bool Equals(RulesList? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || Items.Length != other.Items.Length)
        {
            return false;
        }

        for (var index = 0; index < Items.Length; index++)
        {
            if (!Equals(Items[index], other.Items[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The item count; equal lists have equal counts.</summary>
    public override int GetHashCode() => Items.Length;

    internal override void WriteTo(CanonicalWriter writer)
    {
        writer.BeginArray();
        foreach (var item in Items)
        {
            item.WriteTo(writer);
        }

        writer.EndArray();
    }
}

/// <summary>A map with unique string keys, held and written in ordinal key order.</summary>
public sealed record RulesMap : RulesValue
{
    internal RulesMap(ImmutableSortedDictionary<string, RulesValue> entries) => Entries = entries;

    public ImmutableSortedDictionary<string, RulesValue> Entries { get; }

    /// <summary>Equality by ordinal key and recursive value.</summary>
    public bool Equals(RulesMap? other) =>
        ReferenceEquals(this, other) ||
        (other is not null &&
         Entries.Count == other.Entries.Count &&
         Entries.All(entry => other.Entries.TryGetValue(entry.Key, out var value) && Equals(entry.Value, value)));

    /// <summary>The entry count; equal maps have equal counts.</summary>
    public override int GetHashCode() => Entries.Count;

    internal override void WriteTo(CanonicalWriter writer) => writer.WriteMap(Entries, static (inner, value) => value.WriteTo(inner));
}
