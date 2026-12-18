using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrationAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "NameServers",
                table: "DomainRegistrationSnapshots",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<bool>(
                name: "NameServersChanged",
                table: "DomainRegistrationSnapshots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RegistrarChanged",
                table: "DomainRegistrationSnapshots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "DomainRegistrationSnapshots",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Rdap");

            migrationBuilder.AddColumn<bool>(
                name: "TransferLocked",
                table: "DomainRegistrationSnapshots",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NameServers",
                table: "DomainRegistrationSnapshots");

            migrationBuilder.DropColumn(
                name: "NameServersChanged",
                table: "DomainRegistrationSnapshots");

            migrationBuilder.DropColumn(
                name: "RegistrarChanged",
                table: "DomainRegistrationSnapshots");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "DomainRegistrationSnapshots");

            migrationBuilder.DropColumn(
                name: "TransferLocked",
                table: "DomainRegistrationSnapshots");
        }
    }
}
