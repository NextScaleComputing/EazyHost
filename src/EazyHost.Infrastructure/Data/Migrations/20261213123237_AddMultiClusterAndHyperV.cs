using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiClusterAndHyperV : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OsTemplates_Slug",
                table: "OsTemplates");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_Address",
                table: "IpAddresses");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxNodeId_Address",
                table: "IpAddresses",
                columns: new[] { "ProxmoxNodeId", "Address" },
                unique: true);

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_ProxmoxNodeId",
                table: "IpAddresses");

            migrationBuilder.AddColumn<string>(
                name: "ExternalVmId",
                table: "VirtualMachines",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "HypervisorType",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ProxmoxClusterId",
                table: "ProxmoxNodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProxmoxClusterId",
                table: "OsTemplates",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TemplatePath",
                table: "OsTemplates",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ProxmoxClusters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Slug = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    HypervisorType = table.Column<int>(type: "int", nullable: false),
                    Location = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Description = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxmoxClusters", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ClusterUserAccesses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    ProxmoxClusterId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "varchar(255)", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClusterUserAccesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClusterUserAccesses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClusterUserAccesses_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ProxmoxNodes_ProxmoxClusterId",
                table: "ProxmoxNodes",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplates_ProxmoxClusterId_Slug",
                table: "OsTemplates",
                columns: new[] { "ProxmoxClusterId", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClusterUserAccesses_ProxmoxClusterId_UserId",
                table: "ClusterUserAccesses",
                columns: new[] { "ProxmoxClusterId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClusterUserAccesses_UserId",
                table: "ClusterUserAccesses",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProxmoxClusters_Slug",
                table: "ProxmoxClusters",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OsTemplates_ProxmoxClusters_ProxmoxClusterId",
                table: "OsTemplates",
                column: "ProxmoxClusterId",
                principalTable: "ProxmoxClusters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProxmoxNodes_ProxmoxClusters_ProxmoxClusterId",
                table: "ProxmoxNodes",
                column: "ProxmoxClusterId",
                principalTable: "ProxmoxClusters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OsTemplates_ProxmoxClusters_ProxmoxClusterId",
                table: "OsTemplates");

            migrationBuilder.DropForeignKey(
                name: "FK_ProxmoxNodes_ProxmoxClusters_ProxmoxClusterId",
                table: "ProxmoxNodes");

            migrationBuilder.DropTable(
                name: "ClusterUserAccesses");

            migrationBuilder.DropTable(
                name: "ProxmoxClusters");

            migrationBuilder.DropIndex(
                name: "IX_ProxmoxNodes_ProxmoxClusterId",
                table: "ProxmoxNodes");

            migrationBuilder.DropIndex(
                name: "IX_OsTemplates_ProxmoxClusterId_Slug",
                table: "OsTemplates");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_ProxmoxNodeId_Address",
                table: "IpAddresses");

            migrationBuilder.DropColumn(
                name: "ExternalVmId",
                table: "VirtualMachines");

            migrationBuilder.DropColumn(
                name: "HypervisorType",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "ProxmoxClusterId",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "ProxmoxClusterId",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "TemplatePath",
                table: "OsTemplates");

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplates_Slug",
                table: "OsTemplates",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_Address",
                table: "IpAddresses",
                column: "Address",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxNodeId",
                table: "IpAddresses",
                column: "ProxmoxNodeId");
        }
    }
}
