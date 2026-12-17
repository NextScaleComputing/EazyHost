using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTemplateNodeReplicas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OsTemplateNodeReplicas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    OsTemplateId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    ProxmoxNodeId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    ProxmoxTemplateVmId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ForceReplace = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    LastError = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SyncedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OsTemplateNodeReplicas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OsTemplateNodeReplicas_OsTemplates_OsTemplateId",
                        column: x => x.OsTemplateId,
                        principalTable: "OsTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OsTemplateNodeReplicas_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplateNodeReplicas_OsTemplateId_ProxmoxNodeId",
                table: "OsTemplateNodeReplicas",
                columns: new[] { "OsTemplateId", "ProxmoxNodeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplateNodeReplicas_ProxmoxNodeId",
                table: "OsTemplateNodeReplicas",
                column: "ProxmoxNodeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OsTemplateNodeReplicas");
        }
    }
}
