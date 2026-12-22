using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFieldsToIdempotencyKeysTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_idempotencyKeys",
                table: "idempotencyKeys");

            migrationBuilder.RenameTable(
                name: "idempotencyKeys",
                newName: "IdempotencyKeys");

            migrationBuilder.RenameIndex(
                name: "IX_idempotencyKeys_Key_Status",
                table: "IdempotencyKeys",
                newName: "IX_IdempotencyKeys_Key_Status");

            migrationBuilder.RenameIndex(
                name: "IX_idempotencyKeys_Key",
                table: "IdempotencyKeys",
                newName: "IX_IdempotencyKeys_Key");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "IdempotencyKeys",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                table: "IdempotencyKeys",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ResponseBody",
                table: "IdempotencyKeys",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ResponseStatusCode",
                table: "IdempotencyKeys",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_IdempotencyKeys",
                table: "IdempotencyKeys",
                column: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_IdempotencyKeys",
                table: "IdempotencyKeys");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "IdempotencyKeys");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                table: "IdempotencyKeys");

            migrationBuilder.DropColumn(
                name: "ResponseBody",
                table: "IdempotencyKeys");

            migrationBuilder.DropColumn(
                name: "ResponseStatusCode",
                table: "IdempotencyKeys");

            migrationBuilder.RenameTable(
                name: "IdempotencyKeys",
                newName: "idempotencyKeys");

            migrationBuilder.RenameIndex(
                name: "IX_IdempotencyKeys_Key_Status",
                table: "idempotencyKeys",
                newName: "IX_idempotencyKeys_Key_Status");

            migrationBuilder.RenameIndex(
                name: "IX_IdempotencyKeys_Key",
                table: "idempotencyKeys",
                newName: "IX_idempotencyKeys_Key");

            migrationBuilder.AddPrimaryKey(
                name: "PK_idempotencyKeys",
                table: "idempotencyKeys",
                column: "Id");
        }
    }
}
