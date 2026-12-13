using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LocalizationResources_LanguageId_ResourceName",
                table: "LocalizationResources");

            migrationBuilder.DropIndex(
                name: "IX_LocalizationLanguages_Culture",
                table: "LocalizationLanguages");

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "LocalizationResources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "LocalizationResources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "LocalizationResources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "LocalizationResources",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "LocalizationResources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "LocalizationLanguages",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "LocalizationLanguages",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationResources_LanguageId_ResourceName",
                table: "LocalizationResources",
                columns: new[] { "LanguageId", "ResourceName" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationLanguages_Culture",
                table: "LocalizationLanguages",
                column: "Culture",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LocalizationResources_LanguageId_ResourceName",
                table: "LocalizationResources");

            migrationBuilder.DropIndex(
                name: "IX_LocalizationLanguages_Culture",
                table: "LocalizationLanguages");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "LocalizationResources");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "LocalizationLanguages");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "LocalizationLanguages");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "LocalizationLanguages");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "LocalizationLanguages");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "LocalizationLanguages");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationResources_LanguageId_ResourceName",
                table: "LocalizationResources",
                columns: new[] { "LanguageId", "ResourceName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationLanguages_Culture",
                table: "LocalizationLanguages",
                column: "Culture",
                unique: true);
        }
    }
}
