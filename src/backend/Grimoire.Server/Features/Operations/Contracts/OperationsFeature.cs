namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// Identifies the Operations feature's explicit public composition boundary: durable
/// execution coordination, the job record, and the Quartz.NET store in the
/// <c>grimoire_operations</c> schema (migrate-catalog-ingestion-operations design
/// Decision 5). Its published job contracts arrive with the job runner.
/// </summary>
public static class OperationsFeature;
