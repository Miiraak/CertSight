using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMonitoringSettingsAndRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CheckRequestedAt",
                table: "MonitoredDomains",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DomainRegistrationSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Registrar = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RegisteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Statuses = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DomainRegistrationSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DomainRegistrationSnapshots_MonitoredDomains_MspAccountId_M~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MonitoringSettings",
                columns: table => new
                {
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckIntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    SslEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    DnsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    RegistrationEnabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringSettings", x => x.MspAccountId);
                    table.ForeignKey(
                        name: "FK_MonitoringSettings_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DomainRegistrationSnapshots_MonitoredDomainId_CheckedAt",
                table: "DomainRegistrationSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DomainRegistrationSnapshots_MspAccountId_MonitoredDomainId",
                table: "DomainRegistrationSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DomainRegistrationSnapshots");

            migrationBuilder.DropTable(
                name: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "CheckRequestedAt",
                table: "MonitoredDomains");
        }
    }
}
