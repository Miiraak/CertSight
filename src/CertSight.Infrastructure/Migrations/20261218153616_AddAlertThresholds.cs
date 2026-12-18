using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertThresholds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExpirationCriticalDays",
                table: "MonitoringSettings",
                type: "integer",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<int>(
                name: "ExpirationNoticeDays",
                table: "MonitoringSettings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "ExpirationWarningDays",
                table: "MonitoringSettings",
                type: "integer",
                nullable: false,
                defaultValue: 14);

            migrationBuilder.AddColumn<int>(
                name: "FailureThreshold",
                table: "MonitoringSettings",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "FailureThreshold",
                table: "MonitoredDomains",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExpirationCriticalDays",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "ExpirationNoticeDays",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "ExpirationWarningDays",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "FailureThreshold",
                table: "MonitoringSettings");

            migrationBuilder.DropColumn(
                name: "FailureThreshold",
                table: "MonitoredDomains");
        }
    }
}
