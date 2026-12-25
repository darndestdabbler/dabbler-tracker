using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dabbler.Tracker.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRequirementVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Evidence",
                table: "WorkItems",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Origin",
                table: "WorkItems",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VerifiedRevisionNumber",
                table: "WorkItems",
                type: "int",
                nullable: true);

            // In EXEC, because the SQL script of the migrations adds the column in
            // the same batch, which SQL Server compiles as a whole before that.
            migrationBuilder.Sql(
                "EXEC(N'UPDATE WorkItems SET Origin = ''Stated'' WHERE Type = ''Requirement''');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Evidence",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "WorkItems");

            migrationBuilder.DropColumn(
                name: "VerifiedRevisionNumber",
                table: "WorkItems");
        }
    }
}
