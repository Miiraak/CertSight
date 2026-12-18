using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDnsAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "DkimSelectors",
                table: "MonitoredDomains",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<bool>(
                name: "IgnoreAddressChanges",
                table: "MonitoredDomains",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DanglingCnameTarget",
                table: "DnsRecordSnapshots",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Dnssec",
                table: "DnsRecordSnapshots",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.AddColumn<string[]>(
                name: "FailedTypes",
                table: "DnsRecordSnapshots",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<string>(
                name: "Mail",
                table: "DnsRecordSnapshots",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameServers",
                table: "DnsRecordSnapshots",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SoaSerial",
                table: "DnsRecordSnapshots",
                type: "bigint",
                nullable: true);

            // Snapshots taken before this migration have no name server list.
            // Older snapshots read fewer record types: they become a baseline instead of producing a change on the next check.
            migrationBuilder.Sql("""UPDATE "DnsRecordSnapshots" SET "NameServers" = '[]', "Fingerprint" = NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DkimSelectors",
                table: "MonitoredDomains");

            migrationBuilder.DropColumn(
                name: "IgnoreAddressChanges",
                table: "MonitoredDomains");

            migrationBuilder.DropColumn(
                name: "DanglingCnameTarget",
                table: "DnsRecordSnapshots");

            migrationBuilder.DropColumn(
                name: "Dnssec",
                table: "DnsRecordSnapshots");

            migrationBuilder.DropColumn(
                name: "FailedTypes",
                table: "DnsRecordSnapshots");

            migrationBuilder.DropColumn(
                name: "Mail",
                table: "DnsRecordSnapshots");

            migrationBuilder.DropColumn(
                name: "NameServers",
                table: "DnsRecordSnapshots");

            migrationBuilder.DropColumn(
                name: "SoaSerial",
                table: "DnsRecordSnapshots");
        }
    }
}
