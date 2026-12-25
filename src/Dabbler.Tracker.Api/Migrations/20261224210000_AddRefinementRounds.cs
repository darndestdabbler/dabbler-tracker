using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRefinementRounds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RefinementRoundId",
                table: "FormAssignments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RefinementRounds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    WorkItemId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RoundNumber = table.Column<int>(type: "int", nullable: false),
                    BaseRevisionId = table.Column<int>(type: "int", nullable: false),
                    RecipientUserIds = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProposedRevisionId = table.Column<int>(type: "int", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DecidedByUserId = table.Column<int>(type: "int", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SysEnd = table.Column<DateTime>(type: "datetime2", nullable: false)
                        .Annotation("SqlServer:TemporalIsPeriodEndColumn", true),
                    SysStart = table.Column<DateTime>(type: "datetime2", nullable: false)
                        .Annotation("SqlServer:TemporalIsPeriodStartColumn", true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefinementRounds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RefinementRounds_WorkItemRevisions_BaseRevisionId",
                        column: x => x.BaseRevisionId,
                        principalTable: "WorkItemRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RefinementRounds_WorkItemRevisions_ProposedRevisionId",
                        column: x => x.ProposedRevisionId,
                        principalTable: "WorkItemRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RefinementRounds_WorkItems_WorkItemId",
                        column: x => x.WorkItemId,
                        principalTable: "WorkItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "RefinementRounds")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "history")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "SysEnd")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "SysStart");

            migrationBuilder.CreateIndex(
                name: "IX_FormAssignments_RefinementRoundId",
                table: "FormAssignments",
                column: "RefinementRoundId");

            migrationBuilder.CreateIndex(
                name: "IX_RefinementRounds_BaseRevisionId",
                table: "RefinementRounds",
                column: "BaseRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_RefinementRounds_OrganizationId",
                table: "RefinementRounds",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_RefinementRounds_ProposedRevisionId",
                table: "RefinementRounds",
                column: "ProposedRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_RefinementRounds_WorkItemId_Kind_RoundNumber",
                table: "RefinementRounds",
                columns: new[] { "WorkItemId", "Kind", "RoundNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FormAssignments_RefinementRounds_RefinementRoundId",
                table: "FormAssignments",
                column: "RefinementRoundId",
                principalTable: "RefinementRounds",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FormAssignments_RefinementRounds_RefinementRoundId",
                table: "FormAssignments");

            migrationBuilder.DropTable(
                name: "RefinementRounds")
                .Annotation("SqlServer:IsTemporal", true)
                .Annotation("SqlServer:TemporalHistoryTableName", "RefinementRounds")
                .Annotation("SqlServer:TemporalHistoryTableSchema", "history")
                .Annotation("SqlServer:TemporalPeriodEndColumnName", "SysEnd")
                .Annotation("SqlServer:TemporalPeriodStartColumnName", "SysStart");

            migrationBuilder.DropIndex(
                name: "IX_FormAssignments_RefinementRoundId",
                table: "FormAssignments");

            migrationBuilder.DropColumn(
                name: "RefinementRoundId",
                table: "FormAssignments");
        }
    }
}
