using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Module.Demo.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_demo_items_Code",
                table: "demo_items");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "demo_items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "demo_items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "demo_items",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "demo_items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_demo_items_Code",
                table: "demo_items",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_demo_items_Code",
                table: "demo_items");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "demo_items");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "demo_items");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "demo_items");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "demo_items");

            migrationBuilder.CreateIndex(
                name: "IX_demo_items_Code",
                table: "demo_items",
                column: "Code",
                unique: true);
        }
    }
}
