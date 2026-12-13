using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProxmoxUserPassAuth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ApiTokenSecret",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "ApiTokenId",
                table: "ProxmoxNodes",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Password",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Username",
                table: "ProxmoxNodes",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Password",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "Username",
                table: "ProxmoxNodes");

            migrationBuilder.UpdateData(
                table: "ProxmoxNodes",
                keyColumn: "ApiTokenSecret",
                keyValue: null,
                column: "ApiTokenSecret",
                value: "");

            migrationBuilder.AlterColumn<string>(
                name: "ApiTokenSecret",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(255)",
                oldMaxLength: 255,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.UpdateData(
                table: "ProxmoxNodes",
                keyColumn: "ApiTokenId",
                keyValue: null,
                column: "ApiTokenId",
                value: "");

            migrationBuilder.AlterColumn<string>(
                name: "ApiTokenId",
                table: "ProxmoxNodes",
                type: "varchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(200)",
                oldMaxLength: 200,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");
        }
    }
}
