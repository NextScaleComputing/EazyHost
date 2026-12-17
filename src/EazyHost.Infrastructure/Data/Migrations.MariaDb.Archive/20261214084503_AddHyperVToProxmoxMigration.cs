using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHyperVToProxmoxMigration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EncryptedSshPassword",
                table: "ProxmoxNodes",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "EncryptedSshPrivateKey",
                table: "ProxmoxNodes",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "MigrationStagingPath",
                table: "ProxmoxNodes",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "SshPort",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 22);

            migrationBuilder.AddColumn<string>(
                name: "SshUsername",
                table: "ProxmoxNodes",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "VmMigrationJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    SourceNodeId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    SourceVirtualMachineId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    SourceExternalVmId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SourceVmName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetNodeId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    TargetVirtualMachineId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    TargetProxmoxVmId = table.Column<int>(type: "int", nullable: true),
                    TargetVmName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetStorage = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetBridge = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetVlanTag = table.Column<int>(type: "int", nullable: true),
                    StagingPath = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GuestProfile = table.Column<int>(type: "int", nullable: false),
                    PreserveMacAddress = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AutoStartTarget = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ProjectId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    OverrideCpuCores = table.Column<int>(type: "int", nullable: true),
                    OverrideMemoryMb = table.Column<int>(type: "int", nullable: true),
                    SourceGeneration = table.Column<int>(type: "int", nullable: false),
                    ResolvedCpuCores = table.Column<int>(type: "int", nullable: false),
                    ResolvedMemoryMb = table.Column<int>(type: "int", nullable: false),
                    SourceSecureBoot = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SourceTpmEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<int>(type: "int", nullable: false),
                    StatusMessage = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ProgressPercent = table.Column<int>(type: "int", nullable: false),
                    CurrentDiskIndex = table.Column<int>(type: "int", nullable: false),
                    TotalDiskCount = table.Column<int>(type: "int", nullable: false),
                    BytesTransferred = table.Column<long>(type: "bigint", nullable: false),
                    TotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    TransferRateMbps = table.Column<double>(type: "double", nullable: false),
                    CancelRequested = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ExportSessionId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TriggeredByUserId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    LogOutput = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ErrorMessage = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmMigrationJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_AspNetUsers_TriggeredByUserId",
                        column: x => x.TriggeredByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_ProxmoxNodes_SourceNodeId",
                        column: x => x.SourceNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_ProxmoxNodes_TargetNodeId",
                        column: x => x.TargetNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_VirtualMachines_SourceVirtualMachineId",
                        column: x => x.SourceVirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_VirtualMachines_TargetVirtualMachineId",
                        column: x => x.TargetVirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_SourceNodeId",
                table: "VmMigrationJobs",
                column: "SourceNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_SourceVirtualMachineId_CreatedAt",
                table: "VmMigrationJobs",
                columns: new[] { "SourceVirtualMachineId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_Status_CreatedAt",
                table: "VmMigrationJobs",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TargetNodeId",
                table: "VmMigrationJobs",
                column: "TargetNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TargetVirtualMachineId",
                table: "VmMigrationJobs",
                column: "TargetVirtualMachineId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TriggeredByUserId",
                table: "VmMigrationJobs",
                column: "TriggeredByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VmMigrationJobs");

            migrationBuilder.DropColumn(
                name: "EncryptedSshPassword",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "EncryptedSshPrivateKey",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "MigrationStagingPath",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "SshPort",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "SshUsername",
                table: "ProxmoxNodes");
        }
    }
}
