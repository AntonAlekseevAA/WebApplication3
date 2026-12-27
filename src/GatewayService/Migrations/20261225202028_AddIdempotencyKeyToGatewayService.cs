using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GatewayService.Migrations
{
    /// <inheritdoc />
    public partial class AddIdempotencyKeyToGatewayService : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "IntakeRequests",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntakeRequests_IdempotencyKey",
                table: "IntakeRequests",
                column: "IdempotencyKey",
                unique: true,
                filter: "\"IdempotencyKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IntakeRequests_IdempotencyKey",
                table: "IntakeRequests");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "IntakeRequests");
        }
    }
}
