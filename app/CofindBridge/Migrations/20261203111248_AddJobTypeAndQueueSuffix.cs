using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CofindBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddJobTypeAndQueueSuffix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "JobType",
                table: "JobSubmissions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "QueueSuffix",
                table: "JobSubmissions",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JobType",
                table: "JobSubmissions");

            migrationBuilder.DropColumn(
                name: "QueueSuffix",
                table: "JobSubmissions");
        }
    }
}
