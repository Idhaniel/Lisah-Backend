using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class bvnencryptionfieldsonuserentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BvnHash",
                table: "Users",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BvnHash",
                table: "Users");
        }
    }
}
