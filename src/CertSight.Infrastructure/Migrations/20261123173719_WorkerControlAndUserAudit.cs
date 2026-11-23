using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WorkerControlAndUserAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "LastCycleAt",
                table: "WorkerHeartbeats",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<int>(
                name: "BeatIntervalSeconds",
                table: "WorkerHeartbeats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Host",
                table: "WorkerHeartbeats",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsBusy",
                table: "WorkerHeartbeats",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LastCycleDurationMs",
                table: "WorkerHeartbeats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastPruneAt",
                table: "WorkerHeartbeats",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastPruneDeleted",
                table: "WorkerHeartbeats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSeenAt",
                table: "WorkerHeartbeats",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<int>(
                name: "PollIntervalSeconds",
                table: "WorkerHeartbeats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StartedAt",
                table: "WorkerHeartbeats",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "Version",
                table: "WorkerHeartbeats",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // The existing row comes from the previous Worker, which only reported at the end of each cycle.
            migrationBuilder.Sql(
                """
                UPDATE "WorkerHeartbeats"
                SET "StartedAt" = "LastCycleAt", "LastSeenAt" = "LastCycleAt", "BeatIntervalSeconds" = 10, "PollIntervalSeconds" = 60;
                """);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSignInAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WorkerControls",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PausedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RestartRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CycleRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PruneRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerControls", x => x.Name);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkerControls");

            migrationBuilder.DropColumn(
                name: "BeatIntervalSeconds",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "Host",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "IsBusy",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "LastCycleDurationMs",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "LastPruneAt",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "LastPruneDeleted",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "LastSeenAt",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "PollIntervalSeconds",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "WorkerHeartbeats");

            migrationBuilder.DropColumn(
                name: "LastSignInAt",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "LastCycleAt",
                table: "WorkerHeartbeats",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }
    }
}
