using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Grimoire.Server.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class TargetShapeVersionsAndLegacyCatalogRetirement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "legacy_catalog_verifications",
            schema: "grimoire_platform");

        migrationBuilder.CreateTable(
            name: "target_shape_versions",
            schema: "grimoire_platform",
            columns: table => new
            {
                shape = table.Column<string>(type: "text", nullable: false),
                manifest_version = table.Column<string>(type: "text", nullable: false),
                origin = table.Column<string>(type: "text", nullable: false),
                stamped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_target_shape_versions", x => x.shape);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "target_shape_versions",
            schema: "grimoire_platform");

        migrationBuilder.CreateTable(
            name: "legacy_catalog_verifications",
            schema: "grimoire_platform",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                connection_identity_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                fingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                manifest_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                verified_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_legacy_catalog_verifications", x => x.id);
                table.CheckConstraint("ck_legacy_catalog_verifications_singleton", "id = 1");
            });
    }
}
