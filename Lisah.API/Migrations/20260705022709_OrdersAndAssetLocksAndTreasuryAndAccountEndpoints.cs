using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class OrdersAndAssetLocksAndTreasuryAndAccountEndpoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Wallets_AccountReference",
                table: "Wallets");

            migrationBuilder.DropIndex(
                name: "IX_Wallets_Nuban",
                table: "Wallets");

            migrationBuilder.DropIndex(
                name: "IX_CryptoTrades_SwapId",
                table: "CryptoTrades");

            migrationBuilder.AddColumn<int>(
                name: "LockDays",
                table: "CryptoTrades",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SettlementTransferId",
                table: "CryptoTrades",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AssetLocks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    AssetType = table.Column<int>(type: "integer", nullable: false),
                    Symbol = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(38,18)", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    SourceReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    LockedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UnlockAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReleasedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IdempotencyKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Note = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetLocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CryptoOrders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    QuidaxUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Market = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    BaseUnit = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    QuoteUnit = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Side = table.Column<int>(type: "integer", nullable: false),
                    OrderType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(38,18)", nullable: true),
                    Volume = table.Column<decimal>(type: "numeric(38,18)", nullable: false),
                    ExecutedVolume = table.Column<decimal>(type: "numeric(38,18)", nullable: false),
                    AvgPrice = table.Column<decimal>(type: "numeric(38,18)", nullable: true),
                    FiatHold = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    LockDays = table.Column<int>(type: "integer", nullable: true),
                    OrderId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SettlementTransferId = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DoneAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CryptoOrders", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Wallets_AccountReference",
                table: "Wallets",
                column: "AccountReference",
                unique: true,
                filter: "\"AccountReference\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Wallets_Nuban",
                table: "Wallets",
                column: "Nuban",
                unique: true,
                filter: "\"Nuban\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_SwapId",
                table: "CryptoTrades",
                column: "SwapId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssetLocks_IdempotencyKey",
                table: "AssetLocks",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssetLocks_UserId_AssetType_Symbol_Status",
                table: "AssetLocks",
                columns: new[] { "UserId", "AssetType", "Symbol", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CryptoOrders_OrderId",
                table: "CryptoOrders",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CryptoOrders_Reference",
                table: "CryptoOrders",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CryptoOrders_UserId",
                table: "CryptoOrders",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetLocks");

            migrationBuilder.DropTable(
                name: "CryptoOrders");

            migrationBuilder.DropIndex(
                name: "IX_Wallets_AccountReference",
                table: "Wallets");

            migrationBuilder.DropIndex(
                name: "IX_Wallets_Nuban",
                table: "Wallets");

            migrationBuilder.DropIndex(
                name: "IX_CryptoTrades_SwapId",
                table: "CryptoTrades");

            migrationBuilder.DropColumn(
                name: "LockDays",
                table: "CryptoTrades");

            migrationBuilder.DropColumn(
                name: "SettlementTransferId",
                table: "CryptoTrades");

            migrationBuilder.CreateIndex(
                name: "IX_Wallets_AccountReference",
                table: "Wallets",
                column: "AccountReference",
                unique: true,
                filter: "[AccountReference] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Wallets_Nuban",
                table: "Wallets",
                column: "Nuban",
                unique: true,
                filter: "[Nuban] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_SwapId",
                table: "CryptoTrades",
                column: "SwapId",
                unique: true,
                filter: "[SwapId] IS NOT NULL");
        }
    }
}
