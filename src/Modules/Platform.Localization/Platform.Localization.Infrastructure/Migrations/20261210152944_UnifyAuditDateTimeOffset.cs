using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnifyAuditDateTimeOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "LocalizationLanguages");

            migrationBuilder.RenameColumn(
                name: "UpdatedAt",
                table: "LocalizationResources",
                newName: "CreatedAtUtc");

            migrationBuilder.RenameColumn(
                name: "UpdatedAt",
                table: "LocalizationLanguages",
                newName: "CreatedAtUtc");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "LocalizationResources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "LocalizationLanguages");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "LocalizationResources",
                newName: "UpdatedAt");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "LocalizationLanguages",
                newName: "UpdatedAt");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));
        }
    }
}
