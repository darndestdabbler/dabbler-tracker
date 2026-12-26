using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckedRun : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DevelopmentRunId",
                table: "RefinementRounds",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefinementRounds_DevelopmentRunId",
                table: "RefinementRounds",
                column: "DevelopmentRunId");

            migrationBuilder.AddForeignKey(
                name: "FK_RefinementRounds_DevelopmentRuns_DevelopmentRunId",
                table: "RefinementRounds",
                column: "DevelopmentRunId",
                principalTable: "DevelopmentRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RefinementRounds_DevelopmentRuns_DevelopmentRunId",
                table: "RefinementRounds");

            migrationBuilder.DropIndex(
                name: "IX_RefinementRounds_DevelopmentRunId",
                table: "RefinementRounds");

            migrationBuilder.DropColumn(
                name: "DevelopmentRunId",
                table: "RefinementRounds");
        }
    }
}
