using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnifyAuditDateTimeOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "Notifications",
                newName: "CreatedAtUtc");

            migrationBuilder.RenameIndex(
                name: "IX_Notifications_CreatedAt",
                table: "Notifications",
                newName: "IX_Notifications_CreatedAtUtc");

            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "NotificationChannels",
                newName: "CreatedAtUtc");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "Notifications",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "NotificationChannels",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "NotificationChannels");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "Notifications",
                newName: "CreatedAt");

            migrationBuilder.RenameIndex(
                name: "IX_Notifications_CreatedAtUtc",
                table: "Notifications",
                newName: "IX_Notifications_CreatedAt");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "NotificationChannels",
                newName: "CreatedAt");
        }
    }
}
