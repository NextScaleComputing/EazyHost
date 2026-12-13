using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class UnifiedIpam : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId",
                table: "IpAddresses");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_ProxmoxNodeId_Address",
                table: "IpAddresses");

            migrationBuilder.AlterColumn<int>(
                name: "ProxmoxNodeId",
                table: "IpAddresses",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "ProxmoxClusterId",
                table: "IpAddresses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_Address",
                table: "IpAddresses",
                column: "Address",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxClusterId",
                table: "IpAddresses",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxNodeId",
                table: "IpAddresses",
                column: "ProxmoxNodeId");

            migrationBuilder.AddForeignKey(
                name: "FK_IpAddresses_ProxmoxClusters_ProxmoxClusterId",
                table: "IpAddresses",
                column: "ProxmoxClusterId",
                principalTable: "ProxmoxClusters",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId",
                table: "IpAddresses",
                column: "ProxmoxNodeId",
                principalTable: "ProxmoxNodes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IpAddresses_ProxmoxClusters_ProxmoxClusterId",
                table: "IpAddresses");

            migrationBuilder.DropForeignKey(
                name: "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId",
                table: "IpAddresses");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_Address",
                table: "IpAddresses");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_ProxmoxClusterId",
                table: "IpAddresses");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_ProxmoxNodeId",
                table: "IpAddresses");

            migrationBuilder.DropColumn(
                name: "ProxmoxClusterId",
                table: "IpAddresses");

            migrationBuilder.AlterColumn<int>(
                name: "ProxmoxNodeId",
                table: "IpAddresses",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxNodeId_Address",
                table: "IpAddresses",
                columns: new[] { "ProxmoxNodeId", "Address" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId",
                table: "IpAddresses",
                column: "ProxmoxNodeId",
                principalTable: "ProxmoxNodes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
