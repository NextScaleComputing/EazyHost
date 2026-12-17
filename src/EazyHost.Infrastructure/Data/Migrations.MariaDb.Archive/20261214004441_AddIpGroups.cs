using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIpGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "IpGroupId",
                table: "IpAddresses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IpGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    NetworkCidr = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CidrPrefix = table.Column<int>(type: "int", nullable: false),
                    Gateway = table.Column<string>(type: "varchar(45)", maxLength: 45, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    VlanId = table.Column<int>(type: "int", nullable: true),
                    DnsServers = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ProxmoxClusterId = table.Column<int>(type: "int", nullable: true),
                    Description = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IpGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IpGroups_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_IpGroupId",
                table: "IpAddresses",
                column: "IpGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_IpGroups_ProxmoxClusterId",
                table: "IpGroups",
                column: "ProxmoxClusterId");

            migrationBuilder.AddForeignKey(
                name: "FK_IpAddresses_IpGroups_IpGroupId",
                table: "IpAddresses",
                column: "IpGroupId",
                principalTable: "IpGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IpAddresses_IpGroups_IpGroupId",
                table: "IpAddresses");

            migrationBuilder.DropTable(
                name: "IpGroups");

            migrationBuilder.DropIndex(
                name: "IX_IpAddresses_IpGroupId",
                table: "IpAddresses");

            migrationBuilder.DropColumn(
                name: "IpGroupId",
                table: "IpAddresses");
        }
    }
}
