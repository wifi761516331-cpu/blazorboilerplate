using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Tasks.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UnifyAuditDateTimeOffset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "Tasks",
                newName: "CreatedAtUtc");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "Tasks",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "TaskRuns",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "TaskRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModifiedAtUtc",
                table: "TaskRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModifiedBy",
                table: "TaskRuns",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "TaskRuns");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "TaskRuns");

            migrationBuilder.DropColumn(
                name: "ModifiedAtUtc",
                table: "TaskRuns");

            migrationBuilder.DropColumn(
                name: "ModifiedBy",
                table: "TaskRuns");

            migrationBuilder.RenameColumn(
                name: "CreatedAtUtc",
                table: "Tasks",
                newName: "CreatedAt");
        }
    }
}
