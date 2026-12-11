using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CofindBridge.Migrations
{
    /// <inheritdoc />
    public partial class PersistJobOnCdtPickup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SubmittedAt",
                table: "JobSubmissions",
                newName: "CreatedAt");

            migrationBuilder.AlterColumn<string>(
                name: "TesTaskId",
                table: "JobSubmissions",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<int>(
                name: "TesSubmissionId",
                table: "JobSubmissions",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "JobPayload",
                table: "JobSubmissions",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JobPayload",
                table: "JobSubmissions");

            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                table: "JobSubmissions",
                newName: "SubmittedAt");

            migrationBuilder.AlterColumn<string>(
                name: "TesTaskId",
                table: "JobSubmissions",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TesSubmissionId",
                table: "JobSubmissions",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
