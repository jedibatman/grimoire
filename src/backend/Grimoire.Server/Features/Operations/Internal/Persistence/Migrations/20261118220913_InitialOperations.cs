using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Grimoire.Server.Features.Operations.Internal.Persistence.Migrations;

/// <summary>
/// The <c>grimoire_operations</c> schema and the operator-visible <c>jobs</c> table
/// (migrate-catalog-ingestion-operations design Decision 5).
/// </summary>
public partial class InitialOperations : Migration
{
    private static readonly string[] QueueUniqueKeyColumns = ["queue", "unique_key"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "grimoire_operations");

        migrationBuilder.CreateTable(
            name: "jobs",
            schema: "grimoire_operations",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                kind = table.Column<string>(type: "text", nullable: false),
                queue = table.Column<string>(type: "text", nullable: false),
                args = table.Column<string>(type: "jsonb", nullable: false),
                args_version = table.Column<int>(type: "integer", nullable: false),
                state = table.Column<string>(type: "text", nullable: false),
                attempt = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                max_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 5),
                unique_key = table.Column<string>(type: "text", nullable: true),
                errors = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                inserted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                attempted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                discarded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempted_by = table.Column<string>(type: "text", nullable: true),
                fire_instance_id = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_jobs", x => x.id);
                table.CheckConstraint("ck_jobs_state", "state IN ('available', 'scheduled', 'executing', 'retryable', 'completed', 'discarded', 'cancelled')");
                table.CheckConstraint("ck_jobs_max_attempts", "max_attempts >= 1");
            });

        migrationBuilder.CreateIndex(
            name: "ux_jobs_queue_unique_key_incomplete",
            schema: "grimoire_operations",
            table: "jobs",
            columns: QueueUniqueKeyColumns,
            unique: true,
            filter: "state IN ('available', 'scheduled', 'executing', 'retryable')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "jobs",
            schema: "grimoire_operations");
    }
}
