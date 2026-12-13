using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Files.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnifyAuditDateTimeOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "Files",
                newName: "CreatedAtUtc");

            migrationBuilder.RenameIndex(
                name: "IX_Files_CreatedAt",
                table: "Files",
                newName: "IX_Files_CreatedAtUtc");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "Files",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Files");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "Files",
                newName: "CreatedAt");

            migrationBuilder.RenameIndex(
                name: "IX_Files_CreatedAtUtc",
                table: "Files",
                newName: "IX_Files_CreatedAt");
        }
    }
}
