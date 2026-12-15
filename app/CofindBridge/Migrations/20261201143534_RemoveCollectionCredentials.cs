using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CofindBridge.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCollectionCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EncryptedPassword",
                table: "Collections");

            migrationBuilder.DropColumn(
                name: "Username",
                table: "Collections");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EncryptedPassword",
                table: "Collections",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Username",
                table: "Collections",
                type: "text",
                nullable: true);
        }
    }
}
