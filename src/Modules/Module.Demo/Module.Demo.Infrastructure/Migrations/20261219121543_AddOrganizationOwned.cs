using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Module.Demo.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationOwned : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 组织隔离接入示范：历史示例数据 OrganizationId 留空（Guid.Empty），
            // 有组织的用户按可见集合过滤将看不到这些旧数据；管理员 bypass 或"无组织用户只看自己创建的"仍可访问。
            // 真实业务模块接入时应按自身语义回填历史归属组织。
            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "demo_items",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_demo_items_OrganizationId",
                table: "demo_items",
                column: "OrganizationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_demo_items_OrganizationId",
                table: "demo_items");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "demo_items");
        }
    }
}
