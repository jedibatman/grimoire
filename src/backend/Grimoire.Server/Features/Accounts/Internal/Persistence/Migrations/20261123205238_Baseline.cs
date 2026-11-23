using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Grimoire.Server.Features.Accounts.Internal.Persistence.Migrations;

/// <inheritdoc />
public partial class Baseline : Migration
{
    private static readonly string[] ApplicationStatusSubjectTypeColumns =
        ["ApplicationId", "Status", "Subject", "Type"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "grimoire_identity");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:citext", ",,");

        migrationBuilder.CreateTable(
            name: "browser_sessions",
            schema: "grimoire_identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                key_digest = table.Column<byte[]>(type: "bytea", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                authenticated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                authentication_method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                remember = table.Column<bool>(type: "boolean", nullable: false),
                reissued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lineage_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_browser_sessions", x => x.id);
                table.CheckConstraint("ck_browser_sessions_key_digest_length", "octet_length(key_digest) = 32");
                table.ForeignKey(
                    name: "fk_browser_sessions_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "public",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "credentials",
            schema: "grimoire_identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                purpose = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                key_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                algorithm = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                protected_material = table.Column<string>(type: "text", nullable: false),
                public_material = table.Column<string>(type: "text", nullable: true),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_credentials", x => x.id);
                table.CheckConstraint("ck_credentials_purpose", "purpose IN ('signing', 'encryption')");
                table.CheckConstraint("ck_credentials_status", "status IN ('active', 'retired')");
            });

        migrationBuilder.CreateTable(
            name: "one_time_tokens",
            schema: "grimoire_identity",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                token_digest = table.Column<byte[]>(type: "bytea", nullable: false),
                purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                bound_email = table.Column<string>(type: "citext", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                payload = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_one_time_tokens", x => x.id);
                table.CheckConstraint("ck_one_time_tokens_payload_size", "payload IS NULL OR octet_length(payload::text) <= 2048");
                table.CheckConstraint("ck_one_time_tokens_token_digest_length", "octet_length(token_digest) = 32");
                table.ForeignKey(
                    name: "fk_one_time_tokens_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "public",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "openiddict_applications",
            schema: "grimoire_identity",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                ApplicationType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ClientId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ClientSecret = table.Column<string>(type: "text", nullable: true),
                ClientType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ConcurrencyToken = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                ConsentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                DisplayName = table.Column<string>(type: "text", nullable: true),
                DisplayNames = table.Column<string>(type: "text", nullable: true),
                JsonWebKeySet = table.Column<string>(type: "text", nullable: true),
                Permissions = table.Column<string>(type: "text", nullable: true),
                PostLogoutRedirectUris = table.Column<string>(type: "text", nullable: true),
                Properties = table.Column<string>(type: "text", nullable: true),
                RedirectUris = table.Column<string>(type: "text", nullable: true),
                Requirements = table.Column<string>(type: "text", nullable: true),
                Settings = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_openiddict_applications", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "openiddict_scopes",
            schema: "grimoire_identity",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                ConcurrencyToken = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Description = table.Column<string>(type: "text", nullable: true),
                Descriptions = table.Column<string>(type: "text", nullable: true),
                DisplayName = table.Column<string>(type: "text", nullable: true),
                DisplayNames = table.Column<string>(type: "text", nullable: true),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Properties = table.Column<string>(type: "text", nullable: true),
                Resources = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_openiddict_scopes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "openiddict_authorizations",
            schema: "grimoire_identity",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                ApplicationId = table.Column<string>(type: "text", nullable: true),
                ConcurrencyToken = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                CreationDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Properties = table.Column<string>(type: "text", nullable: true),
                Scopes = table.Column<string>(type: "text", nullable: true),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                Type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_openiddict_authorizations", x => x.Id);
                table.ForeignKey(
                    name: "FK_openiddict_authorizations_openiddict_applications_Applicati~",
                    column: x => x.ApplicationId,
                    principalSchema: "grimoire_identity",
                    principalTable: "openiddict_applications",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "openiddict_tokens",
            schema: "grimoire_identity",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                ApplicationId = table.Column<string>(type: "text", nullable: true),
                AuthorizationId = table.Column<string>(type: "text", nullable: true),
                ConcurrencyToken = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                CreationDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ExpirationDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Payload = table.Column<string>(type: "text", nullable: true),
                Properties = table.Column<string>(type: "text", nullable: true),
                RedemptionDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ReferenceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Subject = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                Type = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_openiddict_tokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_openiddict_tokens_openiddict_applications_ApplicationId",
                    column: x => x.ApplicationId,
                    principalSchema: "grimoire_identity",
                    principalTable: "openiddict_applications",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_openiddict_tokens_openiddict_authorizations_AuthorizationId",
                    column: x => x.AuthorizationId,
                    principalSchema: "grimoire_identity",
                    principalTable: "openiddict_authorizations",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_browser_sessions_expires_at",
            schema: "grimoire_identity",
            table: "browser_sessions",
            column: "expires_at");

        migrationBuilder.CreateIndex(
            name: "ix_browser_sessions_key_digest",
            schema: "grimoire_identity",
            table: "browser_sessions",
            column: "key_digest",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_browser_sessions_lineage_id",
            schema: "grimoire_identity",
            table: "browser_sessions",
            column: "lineage_id");

        migrationBuilder.CreateIndex(
            name: "ix_browser_sessions_user_id",
            schema: "grimoire_identity",
            table: "browser_sessions",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_credentials_key_id",
            schema: "grimoire_identity",
            table: "credentials",
            column: "key_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_credentials_one_active_per_purpose",
            schema: "grimoire_identity",
            table: "credentials",
            column: "purpose",
            unique: true,
            filter: "status = 'active'");

        migrationBuilder.CreateIndex(
            name: "ix_one_time_tokens_expires_at",
            schema: "grimoire_identity",
            table: "one_time_tokens",
            column: "expires_at");

        migrationBuilder.CreateIndex(
            name: "ix_one_time_tokens_token_digest",
            schema: "grimoire_identity",
            table: "one_time_tokens",
            column: "token_digest",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_one_time_tokens_user_id",
            schema: "grimoire_identity",
            table: "one_time_tokens",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_applications_ClientId",
            schema: "grimoire_identity",
            table: "openiddict_applications",
            column: "ClientId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_authorizations_ApplicationId_Status_Subject_Type",
            schema: "grimoire_identity",
            table: "openiddict_authorizations",
            columns: ApplicationStatusSubjectTypeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_scopes_Name",
            schema: "grimoire_identity",
            table: "openiddict_scopes",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_tokens_ApplicationId_Status_Subject_Type",
            schema: "grimoire_identity",
            table: "openiddict_tokens",
            columns: ApplicationStatusSubjectTypeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_tokens_AuthorizationId",
            schema: "grimoire_identity",
            table: "openiddict_tokens",
            column: "AuthorizationId");

        migrationBuilder.CreateIndex(
            name: "IX_openiddict_tokens_ReferenceId",
            schema: "grimoire_identity",
            table: "openiddict_tokens",
            column: "ReferenceId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "browser_sessions",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "credentials",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "one_time_tokens",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "openiddict_scopes",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "openiddict_tokens",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "openiddict_authorizations",
            schema: "grimoire_identity");

        migrationBuilder.DropTable(
            name: "openiddict_applications",
            schema: "grimoire_identity");
    }
}
