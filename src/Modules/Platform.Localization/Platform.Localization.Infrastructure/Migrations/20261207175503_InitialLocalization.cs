using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialLocalization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LocalizationLanguages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Culture = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UniqueSeoCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    FlagCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Rtl = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    Published = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalizationLanguages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LocalizationResources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LanguageId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ModuleId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ResourceName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ResourceValue = table.Column<string>(type: "TEXT", nullable: false),
                    IsFromModule = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsTouched = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalizationResources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocalizationResources_LocalizationLanguages_LanguageId",
                        column: x => x.LanguageId,
                        principalTable: "LocalizationLanguages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationLanguages_Culture",
                table: "LocalizationLanguages",
                column: "Culture",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationLanguages_DisplayOrder",
                table: "LocalizationLanguages",
                column: "DisplayOrder");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationResources_LanguageId_ModuleId",
                table: "LocalizationResources",
                columns: new[] { "LanguageId", "ModuleId" });

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationResources_LanguageId_ResourceName",
                table: "LocalizationResources",
                columns: new[] { "LanguageId", "ResourceName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocalizationResources");

            migrationBuilder.DropTable(
                name: "LocalizationLanguages");
        }
    }
}
