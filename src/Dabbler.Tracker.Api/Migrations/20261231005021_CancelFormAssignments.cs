using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class CancelFormAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "FormAssignments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAtUtc",
                table: "FormAssignments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CancelledByUserId",
                table: "FormAssignments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RowVersion",
                table: "FormAssignments",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "FormAssignments");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "FormAssignments");

            migrationBuilder.DropColumn(
                name: "CancelledByUserId",
                table: "FormAssignments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "FormAssignments");
        }
    }
}
