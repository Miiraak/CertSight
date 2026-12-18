using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTlsAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Chain",
                table: "SslCertificateSnapshots",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CipherSuite",
                table: "SslCertificateSnapshots",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Endpoints",
                table: "SslCertificateSnapshots",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IssuerChanged",
                table: "SslCertificateSnapshots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "KeyAlgorithm",
                table: "SslCertificateSnapshots",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "KeySize",
                table: "SslCertificateSnapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "LegacyProtocols",
                table: "SslCertificateSnapshots",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SctCount",
                table: "SslCertificateSnapshots",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "SelfSigned",
                table: "SslCertificateSnapshots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SignatureAlgorithm",
                table: "SslCertificateSnapshots",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TlsProtocol",
                table: "SslCertificateSnapshots",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Analyses",
                table: "MonitoringSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ExcludedAnalyses",
                table: "MonitoredDomains",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TlsMode",
                table: "MonitoredDomains",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Direct");

            // Snapshots taken before this migration have no chain or endpoint list.
            migrationBuilder.Sql("""UPDATE "SslCertificateSnapshots" SET "Chain" = '[]', "Endpoints" = '[]';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Chain",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "CipherSuite",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "Endpoints",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "IssuerChanged",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "KeyAlgorithm",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "KeySize",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "LegacyProtocols",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "SctCount",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "SelfSigned",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "SignatureAlgorithm",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "TlsProtocol",
                table: "SslCertificateSnapshots");

            migrationBuilder.DropColumn(
                name: "Analyses",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "ExcludedAnalyses",
                table: "MonitoredDomains");

            migrationBuilder.DropColumn(
                name: "TlsMode",
                table: "MonitoredDomains");
        }
    }
}
