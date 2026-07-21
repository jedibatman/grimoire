namespace Grimoire.Server.Features.Contracts;

/// <summary>
/// Marks product-policy implementations for architecture enforcement.
/// Implementations must end in <c>ProductRule</c> and live beneath the owning
/// feature's <c>Internal.Rules</c> namespace.
/// </summary>
public interface IProductRule;
