using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAssigneeAndDueDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AssigneeUserId",
                table: "WorkItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DueDate",
                table: "WorkItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AssigneeUserId",
                table: "WorkItemEvents",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssigneeUserId",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "AssigneeUserId",
                table: "WorkItemEvents");
        }
    }
}
