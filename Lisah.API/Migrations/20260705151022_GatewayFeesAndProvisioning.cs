using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class GatewayFeesAndProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ConvertFromAmount",
                table: "CryptoTrades",
                type: "numeric(38,18)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FeeAmount",
                table: "CryptoTrades",
                type: "numeric(38,18)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "FeeCurrency",
                table: "CryptoTrades",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FeeAmount",
                table: "CryptoOrders",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConvertFromAmount",
                table: "CryptoTrades");

            migrationBuilder.DropColumn(
                name: "FeeAmount",
                table: "CryptoTrades");

            migrationBuilder.DropColumn(
                name: "FeeCurrency",
                table: "CryptoTrades");

            migrationBuilder.DropColumn(
                name: "FeeAmount",
                table: "CryptoOrders");
        }
    }
}
