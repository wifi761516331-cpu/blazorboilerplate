using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnifyAuditDateTimeOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IdentityUserRoles",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityUserRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "IdentityUserRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityUserRoles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IdentityUserProfiles",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityUserProfiles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "IdentityUserProfiles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityUserProfiles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IdentityUserOrganizations",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityUserOrganizations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "IdentityUserOrganizations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityUserOrganizations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IdentityRolePermissions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityRolePermissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "IdentityRolePermissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityRolePermissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IdentityOrganizationPermissions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "IdentityOrganizationPermissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "IdentityOrganizationPermissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "IdentityOrganizationPermissions",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityUserRoles");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityUserRoles");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityUserRoles");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityUserRoles");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityUserProfiles");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityUserProfiles");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityUserProfiles");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityUserProfiles");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityUserOrganizations");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityUserOrganizations");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityUserOrganizations");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityUserOrganizations");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityRolePermissions");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityRolePermissions");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityRolePermissions");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityRolePermissions");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IdentityOrganizationPermissions");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "IdentityOrganizationPermissions");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "IdentityOrganizationPermissions");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "IdentityOrganizationPermissions");
        }
    }
}
