using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lisah.Migrations
{
    /// <inheritdoc />
    public partial class AddAttemptLimitsToEmaiVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Token",
                table: "EmailVerifications",
                newName: "VerificationCode");

            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "EmailVerifications",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsLocked",
                table: "EmailVerifications",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "EmailVerifications");

            migrationBuilder.DropColumn(
                name: "IsLocked",
                table: "EmailVerifications");

            migrationBuilder.RenameColumn(
                name: "VerificationCode",
                table: "EmailVerifications",
                newName: "Token");
        }
    }
}
