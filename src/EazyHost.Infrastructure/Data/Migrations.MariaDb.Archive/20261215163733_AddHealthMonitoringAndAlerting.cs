using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHealthMonitoringAndAlerting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AlertsMutedUntilUtc",
                table: "VirtualMachines",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastStatusSyncUtc",
                table: "VirtualMachines",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AlertsMutedUntilUtc",
                table: "ProxmoxNodes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConsecutiveHealthFailures",
                table: "ProxmoxNodes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<double>(
                name: "LastCpuUsagePercent",
                table: "ProxmoxNodes",
                type: "double",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastHealthCheckUtc",
                table: "ProxmoxNodes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastHealthError",
                table: "ProxmoxNodes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "LastKnownOnline",
                table: "ProxmoxNodes",
                type: "tinyint(1)",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LastMemoryUsagePercent",
                table: "ProxmoxNodes",
                type: "double",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LastStorageUsagePercent",
                table: "ProxmoxNodes",
                type: "double",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AlertChannels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ChannelType = table.Column<int>(type: "int", nullable: false),
                    EncryptedWebhookUrl = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EncryptedSigningSecret = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    MinSeverity = table.Column<int>(type: "int", nullable: false),
                    NotifyOnResolved = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    IsEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    LastDeliveredAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertChannels", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AlertRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    Name = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RuleType = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<int>(type: "int", nullable: false),
                    ThresholdPercent = table.Column<double>(type: "double", nullable: true),
                    HysteresisPercent = table.Column<double>(type: "double", nullable: false),
                    ConsecutiveFailuresRequired = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertRules", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "NodeHealthSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    ProxmoxNodeId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    IsOnline = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CpuUsagePercent = table.Column<double>(type: "double", nullable: false),
                    MemoryUsagePercent = table.Column<double>(type: "double", nullable: false),
                    MemoryUsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    MemoryTotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageUsagePercent = table.Column<double>(type: "double", nullable: false),
                    StorageUsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageTotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    UptimeSeconds = table.Column<long>(type: "bigint", nullable: false),
                    ErrorMessage = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NodeHealthSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NodeHealthSnapshots_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AlertIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    AlertRuleId = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    RuleType = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TargetType = table.Column<int>(type: "int", nullable: false),
                    TargetId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    TargetName = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    TargetUserId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Message = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CurrentValue = table.Column<double>(type: "double", nullable: true),
                    ThresholdValue = table.Column<double>(type: "double", nullable: true),
                    DeduplicationKey = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    OpenedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AcknowledgedBy = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ResolvedBy = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    OpenNotificationSent = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ResolvedNotificationSent = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertIncidents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertIncidents_AlertRules_AlertRuleId",
                        column: x => x.AlertRuleId,
                        principalTable: "AlertRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_AlertRuleId",
                table: "AlertIncidents",
                column: "AlertRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_DeduplicationKey_Status",
                table: "AlertIncidents",
                columns: new[] { "DeduplicationKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_Status_OpenedAtUtc",
                table: "AlertIncidents",
                columns: new[] { "Status", "OpenedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_TargetType_TargetId",
                table: "AlertIncidents",
                columns: new[] { "TargetType", "TargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_TargetUserId",
                table: "AlertIncidents",
                column: "TargetUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertRules_RuleType",
                table: "AlertRules",
                column: "RuleType");

            migrationBuilder.CreateIndex(
                name: "IX_NodeHealthSnapshots_ProxmoxNodeId_RecordedAtUtc",
                table: "NodeHealthSnapshots",
                columns: new[] { "ProxmoxNodeId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_NodeHealthSnapshots_RecordedAtUtc",
                table: "NodeHealthSnapshots",
                column: "RecordedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertChannels");

            migrationBuilder.DropTable(
                name: "AlertIncidents");

            migrationBuilder.DropTable(
                name: "NodeHealthSnapshots");

            migrationBuilder.DropTable(
                name: "AlertRules");

            migrationBuilder.DropColumn(
                name: "AlertsMutedUntilUtc",
                table: "VirtualMachines");

            migrationBuilder.DropColumn(
                name: "LastStatusSyncUtc",
                table: "VirtualMachines");

            migrationBuilder.DropColumn(
                name: "AlertsMutedUntilUtc",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "ConsecutiveHealthFailures",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastCpuUsagePercent",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastHealthCheckUtc",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastHealthError",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastKnownOnline",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastMemoryUsagePercent",
                table: "ProxmoxNodes");

            migrationBuilder.DropColumn(
                name: "LastStorageUsagePercent",
                table: "ProxmoxNodes");
        }
    }
}
