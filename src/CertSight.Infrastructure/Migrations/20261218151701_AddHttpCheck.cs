using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHttpCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DomainMonitors_Kind",
                table: "DomainMonitors");

            migrationBuilder.AddColumn<bool>(
                name: "HttpEnabled",
                table: "MonitoringSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ExpectedKeyword",
                table: "MonitoredDomains",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HttpExcluded",
                table: "MonitoredDomains",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "HttpPath",
                table: "MonitoredDomains",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "/");

            migrationBuilder.CreateTable(
                name: "HttpCheckSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    StatusCode = table.Column<int>(type: "integer", nullable: true),
                    ResponseTimeMs = table.Column<int>(type: "integer", nullable: true),
                    FinalUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    HttpsRedirect = table.Column<bool>(type: "boolean", nullable: true),
                    StrictTransportSecurity = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ContentSecurityPolicy = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ContentTypeOptions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReferrerPolicy = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FrameOptions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    KeywordFound = table.Column<bool>(type: "boolean", nullable: true),
                    RemovedHeaders = table.Column<string[]>(type: "text[]", nullable: false),
                    Redirects = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HttpCheckSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HttpCheckSnapshots_MonitoredDomains_MspAccountId_MonitoredD~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_DomainMonitors_Kind",
                table: "DomainMonitors",
                sql: "\"Kind\" IN ('Ssl', 'Dns', 'Registration', 'Http')");

            // Existing domains get a website monitor, disabled like the new account setting until an administrator enables it.
            migrationBuilder.Sql("""
                INSERT INTO "DomainMonitors" ("Id", "MspAccountId", "MonitoredDomainId", "Kind", "IntervalMinutes", "IsEnabled", "NextRunAt")
                SELECT gen_random_uuid(), d."MspAccountId", d."Id", 'Http', COALESCE(s."CheckIntervalMinutes", 360), false, now()
                FROM "MonitoredDomains" d
                LEFT JOIN "MonitoringSettings" s ON s."MspAccountId" = d."MspAccountId"
                WHERE NOT EXISTS (SELECT 1 FROM "DomainMonitors" m WHERE m."MonitoredDomainId" = d."Id" AND m."Kind" = 'Http');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_HttpCheckSnapshots_MonitoredDomainId_CheckedAt",
                table: "HttpCheckSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HttpCheckSnapshots_MspAccountId_MonitoredDomainId",
                table: "HttpCheckSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HttpCheckSnapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DomainMonitors_Kind",
                table: "DomainMonitors");

            migrationBuilder.DropColumn(
                name: "HttpEnabled",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "ExpectedKeyword",
                table: "MonitoredDomains");

            migrationBuilder.DropColumn(
                name: "HttpExcluded",
                table: "MonitoredDomains");

            migrationBuilder.DropColumn(
                name: "HttpPath",
                table: "MonitoredDomains");

            migrationBuilder.Sql("""DELETE FROM "DomainMonitors" WHERE "Kind" = 'Http';""");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DomainMonitors_Kind",
                table: "DomainMonitors",
                sql: "\"Kind\" IN ('Ssl', 'Dns', 'Registration')");
        }
    }
}
