using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IdentityUsers_Email",
                table: "IdentityUsers");

            migrationBuilder.DropIndex(
                name: "IX_IdentityRoles_Name",
                table: "IdentityRoles");

            migrationBuilder.DropIndex(
                name: "IX_IdentityOrganizationUnits_Code",
                table: "IdentityOrganizationUnits");

            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "IdentityUsers",
                newName: "CreatedAtUtc");

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "IdentityUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "IdentityUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "IdentityUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "IdentityUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityUsers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAtUtc",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "IdentityRoles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityOrganizationUnits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "IdentityOrganizationUnits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeletedBy",
                table: "IdentityOrganizationUnits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "IdentityOrganizationUnits",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ModifiedAtUtc",
                table: "IdentityOrganizationUnits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityOrganizationUnits",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IdentityUsers_Email",
                table: "IdentityUsers",
                column: "Email",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityRoles_Name",
                table: "IdentityRoles",
                column: "Name",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityOrganizationUnits_Code",
                table: "IdentityOrganizationUnits",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IdentityUsers_Email",
                table: "IdentityUsers");

            migrationBuilder.DropIndex(
                name: "IX_IdentityRoles_Name",
                table: "IdentityRoles");

            migrationBuilder.DropIndex(
                name: "IX_IdentityOrganizationUnits_Code",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityUsers");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityRoles");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "DeletedBy",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityOrganizationUnits");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityOrganizationUnits");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "IdentityUsers",
                newName: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityUsers_Email",
                table: "IdentityUsers",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IdentityRoles_Name",
                table: "IdentityRoles",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IdentityOrganizationUnits_Code",
                table: "IdentityOrganizationUnits",
                column: "Code",
                unique: true);
        }
    }
}
