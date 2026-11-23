using System.Diagnostics.CodeAnalysis;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// A rules failure: a code from <see cref="RulesErrorCodes"/>, an optional detail (the designation
/// identifier, the unmet condition, the missing color, or the seat count), and, for a replay, the
/// zero-based index of the action that failed.
/// </summary>
public sealed record RulesError
{
    internal RulesError(string code, RulesValue? detail = null, long? actionIndex = null)
    {
        Code = code;
        Detail = detail;
        ActionIndex = actionIndex;
    }

    /// <summary>The snake_case failure code.</summary>
    public string Code { get; }

    /// <summary>The value that explains the failure, when the code carries one.</summary>
    public RulesValue? Detail { get; }

    /// <summary>The zero-based index of the replay action that failed; null outside a replay.</summary>
    public long? ActionIndex { get; internal init; }
}

/// <summary>Factories for <see cref="RulesResult{T}"/>.</summary>
public static class RulesResult
{
    /// <summary>A successful result.</summary>
    public static RulesResult<T> Success<T>(T value) => new(value, null);

    /// <summary>A failed result.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is null.</exception>
    public static RulesResult<T> Failure<T>(RulesError error) =>
        new(default, error ?? throw new ArgumentNullException(nameof(error)));

    /// <summary>A failure with a code and an optional detail.</summary>
    internal static RulesResult<T> Failure<T>(string code, RulesValue? detail = null) => Failure<T>(new RulesError(code, detail));
}

/// <summary>
/// The outcome of a rules operation: a value, or a <see cref="RulesError"/>. Rules outcomes are
/// never thrown.
/// </summary>
public sealed record RulesResult<T>
{
    internal RulesResult(T? value, RulesError? error)
    {
        Value = value;
        Error = error;
    }

    /// <summary>True when the operation succeeded and <see cref="Value"/> holds its result.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    /// <summary>The result; the type's default when the operation failed.</summary>
    public T? Value { get; }

    /// <summary>The failure; null when the operation succeeded.</summary>
    public RulesError? Error { get; }

    /// <summary>Continues with <paramref name="next"/> when this succeeded; otherwise carries the failure.</summary>
    internal RulesResult<TNext> Then<TNext>(Func<T, RulesResult<TNext>> next) =>
        IsSuccess ? next(Value) : RulesResult.Failure<TNext>(Error);
}
