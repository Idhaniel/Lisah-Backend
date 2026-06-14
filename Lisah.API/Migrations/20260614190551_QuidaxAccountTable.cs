using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class QuidaxAccountTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VirtualAccounts");

            migrationBuilder.DropTable(
                name: "WebhookEvents");

            migrationBuilder.CreateTable(
                name: "CryptoTrades",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    QuidaxUserId = table.Column<string>(type: "text", nullable: false),
                    Side = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    FromCurrency = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    ToCurrency = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    FiatAmount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    CryptoAmount = table.Column<decimal>(type: "numeric(38,18)", nullable: false),
                    QuotedPrice = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    QuotationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SwapId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CryptoTrades", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QuidaxAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    QuidaxUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Sn = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuidaxAccounts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_QuotationId",
                table: "CryptoTrades",
                column: "QuotationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_Reference",
                table: "CryptoTrades",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_SwapId",
                table: "CryptoTrades",
                column: "SwapId",
                unique: true,
                filter: "\"SwapId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CryptoTrades_UserId",
                table: "CryptoTrades",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_QuidaxAccounts_QuidaxUserId",
                table: "QuidaxAccounts",
                column: "QuidaxUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuidaxAccounts_UserId",
                table: "QuidaxAccounts",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CryptoTrades");

            migrationBuilder.DropTable(
                name: "QuidaxAccounts");

            migrationBuilder.CreateTable(
                name: "VirtualAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    AccountBankName = table.Column<string>(type: "text", nullable: false),
                    AccountNumber = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CustomerReference = table.Column<string>(type: "text", nullable: true),
                    FlutterwaveId = table.Column<string>(type: "text", nullable: false),
                    Reference = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VirtualAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VirtualAccounts_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WebhookEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false),
                    WebhookId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WebhookEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VirtualAccounts_UserId",
                table: "VirtualAccounts",
                column: "UserId");
        }
    }
}
