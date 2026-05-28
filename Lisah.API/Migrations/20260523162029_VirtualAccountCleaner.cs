using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class VirtualAccountCleaner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPermanent",
                table: "VirtualAccounts");

            migrationBuilder.RenameColumn(
                name: "TxRef",
                table: "VirtualAccounts",
                newName: "Status");

            migrationBuilder.RenameColumn(
                name: "Provider",
                table: "VirtualAccounts",
                newName: "Reference");

            migrationBuilder.RenameColumn(
                name: "BankName",
                table: "VirtualAccounts",
                newName: "FlutterwaveId");

            migrationBuilder.RenameColumn(
                name: "BvnHash",
                table: "Users",
                newName: "FlutterwaveCustomerId");

            migrationBuilder.AddColumn<string>(
                name: "AccountBankName",
                table: "VirtualAccounts",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CustomerReference",
                table: "VirtualAccounts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BVN",
                table: "Users",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccountBankName",
                table: "VirtualAccounts");

            migrationBuilder.DropColumn(
                name: "CustomerReference",
                table: "VirtualAccounts");

            migrationBuilder.DropColumn(
                name: "BVN",
                table: "Users");

            migrationBuilder.RenameColumn(
                name: "Status",
                table: "VirtualAccounts",
                newName: "TxRef");

            migrationBuilder.RenameColumn(
                name: "Reference",
                table: "VirtualAccounts",
                newName: "Provider");

            migrationBuilder.RenameColumn(
                name: "FlutterwaveId",
                table: "VirtualAccounts",
                newName: "BankName");

            migrationBuilder.RenameColumn(
                name: "FlutterwaveCustomerId",
                table: "Users",
                newName: "BvnHash");

            migrationBuilder.AddColumn<bool>(
                name: "IsPermanent",
                table: "VirtualAccounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
