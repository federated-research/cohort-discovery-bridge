using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CofindBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionHostTaskApiCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TaskApiClientId",
                table: "Collections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaskApiClientSecret",
                table: "Collections",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TaskApiClientId",
                table: "Collections");

            migrationBuilder.DropColumn(
                name: "TaskApiClientSecret",
                table: "Collections");
        }
    }
}
