using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace CertSight.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeedIdentityRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "AspNetRoles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[,]
                {
                    { new Guid("51cf96d2-0710-4620-b9fb-87b3d8da940e"), "51cf96d2-0710-4620-b9fb-87b3d8da940e", "MspAdmin", "MSPADMIN" },
                    { new Guid("7fd8e184-874f-4d02-a734-e4f142c8c20a"), "7fd8e184-874f-4d02-a734-e4f142c8c20a", "ClientUser", "CLIENTUSER" },
                    { new Guid("90d20775-061f-4796-978f-8a737dcb0939"), "90d20775-061f-4796-978f-8a737dcb0939", "MspOperator", "MSPOPERATOR" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("51cf96d2-0710-4620-b9fb-87b3d8da940e"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("7fd8e184-874f-4d02-a734-e4f142c8c20a"));

            migrationBuilder.DeleteData(
                table: "AspNetRoles",
                keyColumn: "Id",
                keyValue: new Guid("90d20775-061f-4796-978f-8a737dcb0939"));
        }
    }
}
