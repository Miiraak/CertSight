using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NotificationMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MspAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastAttemptFailed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationMessages", x => x.Id);
                    table.CheckConstraint("CK_NotificationMessages_Lease", "(\"LeaseId\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR (\"LeaseId\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_NotificationMessages_MspAccounts_MspAccountId",
                        column: x => x.MspAccountId,
                        principalTable: "MspAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NotificationMessages_Organizations_MspAccountId_Organizatio~",
                        columns: x => new { x.MspAccountId, x.OrganizationId },
                        principalTable: "Organizations",
                        principalColumns: new[] { "MspAccountId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationMessages_MspAccountId_OrganizationId",
                table: "NotificationMessages",
                columns: new[] { "MspAccountId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationMessages_SentAt_NextAttemptAt",
                table: "NotificationMessages",
                columns: new[] { "SentAt", "NextAttemptAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NotificationMessages");
        }
    }
}
