using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Grimoire.Server.Features.Accounts.Internal.Persistence.Migrations;

/// <summary>
/// Adds the session reissue lineage. An existing row starts its own lineage, so the
/// column is filled from <c>id</c> before it becomes <c>NOT NULL</c>; it has no default,
/// so every insert must name its lineage.
/// </summary>
public partial class BrowserSessionLineage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("ALTER TABLE grimoire_identity.browser_sessions ADD COLUMN lineage_id uuid;");
        migrationBuilder.Sql("UPDATE grimoire_identity.browser_sessions SET lineage_id = id;");
        migrationBuilder.Sql("ALTER TABLE grimoire_identity.browser_sessions ALTER COLUMN lineage_id SET NOT NULL;");

        migrationBuilder.CreateIndex(
            name: "ix_browser_sessions_lineage_id",
            schema: "grimoire_identity",
            table: "browser_sessions",
            column: "lineage_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "ix_browser_sessions_lineage_id",
            schema: "grimoire_identity",
            table: "browser_sessions");

        migrationBuilder.DropColumn(
            name: "lineage_id",
            schema: "grimoire_identity",
            table: "browser_sessions");
    }
}
