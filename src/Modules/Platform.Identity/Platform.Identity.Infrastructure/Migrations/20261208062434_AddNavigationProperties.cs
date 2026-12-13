using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNavigationProperties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddForeignKey(
                name: "FK_IdentityRolePermissions_IdentityRoles_RoleId",
                table: "IdentityRolePermissions",
                column: "RoleId",
                principalTable: "IdentityRoles",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_IdentityUserRoles_IdentityRoles_RoleId",
                table: "IdentityUserRoles",
                column: "RoleId",
                principalTable: "IdentityRoles",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_IdentityUserRoles_IdentityUsers_UserId",
                table: "IdentityUserRoles",
                column: "UserId",
                principalTable: "IdentityUsers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IdentityRolePermissions_IdentityRoles_RoleId",
                table: "IdentityRolePermissions");

            migrationBuilder.DropForeignKey(
                name: "FK_IdentityUserRoles_IdentityRoles_RoleId",
                table: "IdentityUserRoles");

            migrationBuilder.DropForeignKey(
                name: "FK_IdentityUserRoles_IdentityUsers_UserId",
                table: "IdentityUserRoles");
        }
    }
}
