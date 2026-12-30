using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Relay.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkflowVersions_Name_Version",
                table: "WorkflowVersions");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "WorkflowVersions",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowVersions_OwnerId_Name_Version",
                table: "WorkflowVersions",
                columns: new[] { "OwnerId", "Name", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkflowVersions_OwnerId_Name_Version",
                table: "WorkflowVersions");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "WorkflowVersions");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowVersions_Name_Version",
                table: "WorkflowVersions",
                columns: new[] { "Name", "Version" },
                unique: true);
        }
    }
}
