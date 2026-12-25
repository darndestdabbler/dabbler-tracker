using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignmentDeployment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DeploymentId",
                table: "FormAssignments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FormAssignments_DeploymentId",
                table: "FormAssignments",
                column: "DeploymentId");

            migrationBuilder.AddForeignKey(
                name: "FK_FormAssignments_Deployments_DeploymentId",
                table: "FormAssignments",
                column: "DeploymentId",
                principalTable: "Deployments",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FormAssignments_Deployments_DeploymentId",
                table: "FormAssignments");

            migrationBuilder.DropIndex(
                name: "IX_FormAssignments_DeploymentId",
                table: "FormAssignments");

            migrationBuilder.DropColumn(
                name: "DeploymentId",
                table: "FormAssignments");
        }
    }
}
