using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Grimoire.Server.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class Baseline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "grimoire_platform");

        migrationBuilder.CreateTable(
            name: "data_protection_keys",
            schema: "grimoire_platform",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                friendly_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                xml = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_data_protection_keys", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "database_marker",
            schema: "grimoire_platform",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                marker_id = table.Column<Guid>(type: "uuid", nullable: false),
                database_name = table.Column<string>(type: "text", nullable: false),
                server_identity = table.Column<string>(type: "text", nullable: false),
                manifest_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                stamped_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                previous_server_identity = table.Column<string>(type: "text", nullable: true),
                previous_database_name = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_database_marker", x => x.id);
                table.CheckConstraint("ck_database_marker_singleton", "id = 1");
            });

        migrationBuilder.CreateTable(
            name: "shape_versions",
            schema: "grimoire_platform",
            columns: table => new
            {
                shape = table.Column<string>(type: "text", nullable: false),
                manifest_version = table.Column<string>(type: "text", nullable: false),
                stamped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shape_versions", x => x.shape);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "data_protection_keys",
            schema: "grimoire_platform");

        migrationBuilder.DropTable(
            name: "database_marker",
            schema: "grimoire_platform");

        migrationBuilder.DropTable(
            name: "shape_versions",
            schema: "grimoire_platform");
    }
}
