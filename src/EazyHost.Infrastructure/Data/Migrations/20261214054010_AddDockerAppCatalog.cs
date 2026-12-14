using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDockerAppCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DockerAgentUrl",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DockerBaseDomain",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "DockerPortRangeEnd",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 19999);

            migrationBuilder.AddColumn<int>(
                name: "DockerPortRangeStart",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 10000);

            migrationBuilder.AddColumn<string>(
                name: "DockerProxyNetwork",
                table: "ProxmoxNodes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                defaultValue: "proxy")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "DockerReverseProxy",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DockerStacksPath",
                table: "ProxmoxNodes",
                type: "varchar(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "/opt/eazyhost/stacks")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DockerRegistries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ServerUrl = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Username = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EncryptedPassword = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Description = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerRegistries", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DockerAppTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Slug = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Category = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IconKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IconUrl = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Version = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ComposeYaml = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SourceUrl = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    DefaultRegistryId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    SupportsReverseProxy = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    DefaultServiceName = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    DefaultContainerPort = table.Column<int>(type: "int", nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppTemplates_DockerRegistries_DefaultRegistryId",
                        column: x => x.DefaultRegistryId,
                        principalTable: "DockerRegistries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DockerAppInstances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    ProjectId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    DockerHostNodeId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    TemplateId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    RegistryId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    DeployedByUserId = table.Column<string>(type: "varchar(255)", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    StackSlug = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ComposeYamlSnapshot = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EncryptedEnvJson = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ExtraEnvRaw = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    AssignedPortsJson = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ProxyEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    DomainName = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    LastError = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    DeployedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppInstances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_AspNetUsers_DeployedByUserId",
                        column: x => x.DeployedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_DockerAppTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalTable: "DockerAppTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_DockerRegistries_RegistryId",
                        column: x => x.RegistryId,
                        principalTable: "DockerRegistries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_ProxmoxNodes_DockerHostNodeId",
                        column: x => x.DockerHostNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DockerAppVariables",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    DockerAppTemplateId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Key = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Label = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Description = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Type = table.Column<int>(type: "int", nullable: false),
                    DefaultValue = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    OptionsJson = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsRequired = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AutoGenerate = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppVariables", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppVariables_DockerAppTemplates_DockerAppTemplateId",
                        column: x => x.DockerAppTemplateId,
                        principalTable: "DockerAppTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DockerAppJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    DockerAppInstanceId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Action = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TriggeredByUserId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    OutputLog = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ErrorMessage = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppJobs_DockerAppInstances_DockerAppInstanceId",
                        column: x => x.DockerAppInstanceId,
                        principalTable: "DockerAppInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_DeployedByUserId",
                table: "DockerAppInstances",
                column: "DeployedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_DockerHostNodeId_StackSlug",
                table: "DockerAppInstances",
                columns: new[] { "DockerHostNodeId", "StackSlug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_ProjectId",
                table: "DockerAppInstances",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_RegistryId",
                table: "DockerAppInstances",
                column: "RegistryId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_TemplateId",
                table: "DockerAppInstances",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppJobs_DockerAppInstanceId",
                table: "DockerAppJobs",
                column: "DockerAppInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppTemplates_DefaultRegistryId",
                table: "DockerAppTemplates",
                column: "DefaultRegistryId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppTemplates_Slug",
                table: "DockerAppTemplates",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppVariables_DockerAppTemplateId_Key",
                table: "DockerAppVariables",
                columns: new[] { "DockerAppTemplateId", "Key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DockerAppJobs");

            migrationBuilder.DropTable(
                name: "DockerAppVariables");

            migrationBuilder.DropTable(
                name: "DockerAppInstances");

            migrationBuilder.DropTable(
                name: "DockerAppTemplates");

            migrationBuilder.DropTable(
                name: "DockerRegistries");

            migrationBuilder.DropColumn(
                name: "DockerAgentUrl",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerBaseDomain",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerPortRangeEnd",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerPortRangeStart",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerProxyNetwork",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerReverseProxy",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "DockerStacksPath",
                table: "ProxmoxNodes");
        }
    }
}
