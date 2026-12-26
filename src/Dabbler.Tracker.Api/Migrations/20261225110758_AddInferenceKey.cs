using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddInferenceKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImportedTextHash",
                table: "WorkItems",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InferenceKey",
                table: "WorkItems",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItems_ProjectId_InferenceKey",
                table: "WorkItems",
                columns: new[] { "ProjectId", "InferenceKey" },
                unique: true,
                filter: "[InferenceKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkItems_ProjectId_InferenceKey",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "ImportedTextHash",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "InferenceKey",
                table: "WorkItems");
        }
    }
}
