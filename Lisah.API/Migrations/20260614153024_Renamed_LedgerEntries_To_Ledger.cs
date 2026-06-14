using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class Renamed_LedgerEntries_To_Ledger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LedgerEntries_Wallets_WalletId",
                table: "LedgerEntries");

            migrationBuilder.DropTable(
                name: "Transactions");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LedgerEntries",
                table: "LedgerEntries");

            migrationBuilder.RenameTable(
                name: "LedgerEntries",
                newName: "Ledger");

            migrationBuilder.RenameIndex(
                name: "IX_LedgerEntries_WalletId_Sequence",
                table: "Ledger",
                newName: "IX_Ledger_WalletId_Sequence");

            migrationBuilder.RenameIndex(
                name: "IX_LedgerEntries_Reference",
                table: "Ledger",
                newName: "IX_Ledger_Reference");

            migrationBuilder.RenameIndex(
                name: "IX_LedgerEntries_Provider_ProviderReference",
                table: "Ledger",
                newName: "IX_Ledger_Provider_ProviderReference");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Ledger",
                table: "Ledger",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Ledger_Wallets_WalletId",
                table: "Ledger",
                column: "WalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ledger_Wallets_WalletId",
                table: "Ledger");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Ledger",
                table: "Ledger");

            migrationBuilder.RenameTable(
                name: "Ledger",
                newName: "LedgerEntries");

            migrationBuilder.RenameIndex(
                name: "IX_Ledger_WalletId_Sequence",
                table: "LedgerEntries",
                newName: "IX_LedgerEntries_WalletId_Sequence");

            migrationBuilder.RenameIndex(
                name: "IX_Ledger_Reference",
                table: "LedgerEntries",
                newName: "IX_LedgerEntries_Reference");

            migrationBuilder.RenameIndex(
                name: "IX_Ledger_Provider_ProviderReference",
                table: "LedgerEntries",
                newName: "IX_LedgerEntries_Provider_ProviderReference");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LedgerEntries",
                table: "LedgerEntries",
                column: "Id");

            migrationBuilder.CreateTable(
                name: "Transactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WalletId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reference = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Transactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Transactions_Wallets_WalletId",
                        column: x => x.WalletId,
                        principalTable: "Wallets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_WalletId",
                table: "Transactions",
                column: "WalletId");

            migrationBuilder.AddForeignKey(
                name: "FK_LedgerEntries_Wallets_WalletId",
                table: "LedgerEntries",
                column: "WalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
