namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// Identifies the Operations feature's explicit public composition boundary: durable
/// execution coordination, the job record, and the Quartz.NET store in the
/// <c>grimoire_operations</c> schema (migrate-catalog-ingestion-operations design
/// Decision 5). Other features use only <see cref="IJobEnqueuer"/>,
/// <see cref="IJobHandler{TArgs}"/>, <see cref="IJobReader"/>, and <see cref="IJobRecovery"/>,
/// and declare their job kinds and schedules through <see cref="OperationsRegistration"/>.
/// </summary>
public static class OperationsFeature;
