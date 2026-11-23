using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMonitoringSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_MonitoredDomains_MspAccountId_Id",
                table: "MonitoredDomains",
                columns: new[] { "MspAccountId", "Id" });

            migrationBuilder.CreateTable(
                name: "DnsRecordSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Records = table.Column<string[]>(type: "text[]", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Changes = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DnsRecordSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DnsRecordSnapshots_MonitoredDomains_MspAccountId_MonitoredD~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SslCertificateSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    MonitoredDomainId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Subject = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Issuer = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    NotBefore = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NotAfter = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Thumbprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SubjectAlternativeNames = table.Column<string[]>(type: "text[]", nullable: false),
                    ChainValid = table.Column<bool>(type: "boolean", nullable: false),
                    ChainStatus = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    HostnameMatches = table.Column<bool>(type: "boolean", nullable: false),
                    CertificateChanged = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SslCertificateSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SslCertificateSnapshots_MonitoredDomains_MspAccountId_Monit~",
                        columns: x => new { x.MspAccountId, x.MonitoredDomainId },
                        principalTable: "MonitoredDomains",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DnsRecordSnapshots_MonitoredDomainId_CheckedAt",
                table: "DnsRecordSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DnsRecordSnapshots_MspAccountId_MonitoredDomainId",
                table: "DnsRecordSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });

            migrationBuilder.CreateIndex(
                name: "IX_SslCertificateSnapshots_MonitoredDomainId_CheckedAt",
                table: "SslCertificateSnapshots",
                columns: new[] { "MonitoredDomainId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SslCertificateSnapshots_MspAccountId_MonitoredDomainId",
                table: "SslCertificateSnapshots",
                columns: new[] { "MspAccountId", "MonitoredDomainId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DnsRecordSnapshots");

            migrationBuilder.DropTable(
                name: "SslCertificateSnapshots");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_MonitoredDomains_MspAccountId_Id",
                table: "MonitoredDomains");
        }
    }
}
