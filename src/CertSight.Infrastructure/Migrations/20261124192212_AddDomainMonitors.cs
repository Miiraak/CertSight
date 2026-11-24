using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDomainMonitors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DomainMonitors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    IntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DomainMonitors", x => x.Id);
                    table.CheckConstraint("CK_DomainMonitors_Interval", "\"IntervalMinutes\" BETWEEN 15 AND 10080");
                    table.CheckConstraint("CK_DomainMonitors_Kind", "\"Kind\" IN ('Ssl', 'Dns', 'Registration')");
                    table.CheckConstraint("CK_DomainMonitors_Lease", "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_DomainMonitors_MonitoredDomains_MspAccountId_MonitoredDomai~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_IsEnabled_NextRunAt",
                table: "DomainMonitors",
                columns: new[] { "IsEnabled", "NextRunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_MonitoredDomainId_Kind",
                table: "DomainMonitors",
                columns: new[] { "MonitoredDomainId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DomainMonitors_MspAccountId_MonitoredDomainId",
                table: "DomainMonitors",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.Sql("""
                INSERT INTO "DomainMonitors"
                    ("Id", "MspAccountId", "MonitoredDomainId", "Kind", "IntervalMinutes", "IsEnabled", "NextRunAt")
                SELECT gen_random_uuid(), d."MspAccountId", d."Id", checks.kind, checks.interval_minutes, checks.enabled,
                    CASE WHEN d."CheckRequestedAt" IS NOT NULL THEN now()
                         ELSE COALESCE(checks.last_checked + make_interval(mins => checks.interval_minutes), now()) END
                FROM "MonitoredDomains" AS d
                LEFT JOIN "MonitoringSettings" AS s ON s."MspAccountId" = d."MspAccountId"
                CROSS JOIN LATERAL (
                    VALUES
                        ('Ssl', COALESCE(s."CheckIntervalMinutes", 360), COALESCE(s."SslEnabled", true),
                            (SELECT max(x."CheckedAt") FROM "SslCertificateSnapshots" AS x WHERE x."MonitoredDomainId" = d."Id")),
                        ('Dns', COALESCE(s."CheckIntervalMinutes", 360), COALESCE(s."DnsEnabled", true),
                            (SELECT max(x."CheckedAt") FROM "DnsRecordSnapshots" AS x WHERE x."MonitoredDomainId" = d."Id")),
                        ('Registration', GREATEST(COALESCE(s."CheckIntervalMinutes", 360), 1440), COALESCE(s."RegistrationEnabled", true),
                            (SELECT max(x."CheckedAt") FROM "DomainRegistrationSnapshots" AS x WHERE x."MonitoredDomainId" = d."Id"))
                ) AS checks(kind, interval_minutes, enabled, last_checked);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DomainMonitors");
        }
    }
}
