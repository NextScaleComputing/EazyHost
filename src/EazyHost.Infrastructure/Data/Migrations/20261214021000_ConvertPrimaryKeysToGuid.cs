using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConvertPrimaryKeysToGuid : Migration
    {
        private static readonly string[] Tables =
        [
            "ProxmoxClusters",
            "ProxmoxNodes",
            "StorageNas",
            "ClusterStorageLinks",
            "ClusterUserAccesses",
            "VmPlans",
            "OsTemplates",
            "Projects",
            "ProjectMembers",
            "IpGroups",
            "VirtualMachines",
            "VirtualMachineShares",
            "IpAddresses",
            "ProvisioningJobs",
            "Orders",
            "WalletTransactions",
            "SystemLogs"
        ];

        private static readonly (string Table, string Constraint, string Column, string RefTable, bool Nullable, string OnDelete)[] ForeignKeys =
        [
            ("ClusterStorageLinks", "FK_ClusterStorageLinks_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", false, "CASCADE"),
            ("ClusterStorageLinks", "FK_ClusterStorageLinks_StorageNas_StorageNasId", "StorageNasId", "StorageNas", false, "CASCADE"),
            ("ClusterUserAccesses", "FK_ClusterUserAccesses_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", false, "CASCADE"),
            ("IpAddresses", "FK_IpAddresses_IpGroups_IpGroupId", "IpGroupId", "IpGroups", true, "SET NULL"),
            ("IpAddresses", "FK_IpAddresses_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", true, "SET NULL"),
            ("IpAddresses", "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId", "ProxmoxNodeId", "ProxmoxNodes", true, "SET NULL"),
            ("IpAddresses", "FK_IpAddresses_VirtualMachines_VirtualMachineId", "VirtualMachineId", "VirtualMachines", true, "SET NULL"),
            ("IpGroups", "FK_IpGroups_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", true, "SET NULL"),
            ("Orders", "FK_Orders_VirtualMachines_VirtualMachineId", "VirtualMachineId", "VirtualMachines", true, "SET NULL"),
            ("Orders", "FK_Orders_VmPlans_VmPlanId", "VmPlanId", "VmPlans", false, "RESTRICT"),
            ("OsTemplates", "FK_OsTemplates_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", true, "CASCADE"),
            ("ProjectMembers", "FK_ProjectMembers_Projects_ProjectId", "ProjectId", "Projects", false, "CASCADE"),
            ("ProvisioningJobs", "FK_ProvisioningJobs_VirtualMachines_VirtualMachineId", "VirtualMachineId", "VirtualMachines", false, "CASCADE"),
            ("ProxmoxNodes", "FK_ProxmoxNodes_ProxmoxClusters_ProxmoxClusterId", "ProxmoxClusterId", "ProxmoxClusters", true, "RESTRICT"),
            ("VirtualMachines", "FK_VirtualMachines_OsTemplates_OsTemplateId", "OsTemplateId", "OsTemplates", false, "RESTRICT"),
            ("VirtualMachines", "FK_VirtualMachines_Projects_ProjectId", "ProjectId", "Projects", true, "SET NULL"),
            ("VirtualMachines", "FK_VirtualMachines_ProxmoxNodes_ProxmoxNodeId", "ProxmoxNodeId", "ProxmoxNodes", false, "RESTRICT"),
            ("VirtualMachines", "FK_VirtualMachines_VmPlans_VmPlanId", "VmPlanId", "VmPlans", false, "RESTRICT"),
            ("VirtualMachineShares", "FK_VirtualMachineShares_VirtualMachines_VirtualMachineId", "VirtualMachineId", "VirtualMachines", false, "CASCADE")
        ];

        private static readonly (string Table, string IndexName, bool Unique, string Columns)[] SwappedIndexes =
        [
            ("ClusterStorageLinks", "IX_ClusterStorageLinks_ProxmoxClusterId", false, "`ProxmoxClusterId`"),
            ("ClusterStorageLinks", "IX_ClusterStorageLinks_StorageNasId", false, "`StorageNasId`"),
            ("ClusterUserAccesses", "IX_ClusterUserAccesses_ProxmoxClusterId_UserId", true, "`ProxmoxClusterId`, `UserId`"),
            ("IpAddresses", "IX_IpAddresses_IpGroupId", false, "`IpGroupId`"),
            ("IpAddresses", "IX_IpAddresses_ProxmoxClusterId", false, "`ProxmoxClusterId`"),
            ("IpAddresses", "IX_IpAddresses_ProxmoxNodeId", false, "`ProxmoxNodeId`"),
            ("IpAddresses", "IX_IpAddresses_VirtualMachineId", true, "`VirtualMachineId`"),
            ("IpGroups", "IX_IpGroups_ProxmoxClusterId", false, "`ProxmoxClusterId`"),
            ("Orders", "IX_Orders_VirtualMachineId", false, "`VirtualMachineId`"),
            ("Orders", "IX_Orders_VmPlanId", false, "`VmPlanId`"),
            ("OsTemplates", "IX_OsTemplates_ProxmoxClusterId_Slug", true, "`ProxmoxClusterId`, `Slug`"),
            ("ProjectMembers", "IX_ProjectMembers_ProjectId_UserId", true, "`ProjectId`, `UserId`"),
            ("ProvisioningJobs", "IX_ProvisioningJobs_VirtualMachineId", false, "`VirtualMachineId`"),
            ("ProxmoxNodes", "IX_ProxmoxNodes_ProxmoxClusterId", false, "`ProxmoxClusterId`"),
            ("VirtualMachines", "IX_VirtualMachines_OsTemplateId", false, "`OsTemplateId`"),
            ("VirtualMachines", "IX_VirtualMachines_ProjectId", false, "`ProjectId`"),
            ("VirtualMachines", "IX_VirtualMachines_ProxmoxNodeId", false, "`ProxmoxNodeId`"),
            ("VirtualMachines", "IX_VirtualMachines_VmPlanId", false, "`VmPlanId`"),
            ("VirtualMachineShares", "IX_VirtualMachineShares_VirtualMachineId_SharedWithUserId", true, "`VirtualMachineId`, `SharedWithUserId`")
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET FOREIGN_KEY_CHECKS = 0;");

            // 1. Drop all FKs referencing domain int PKs
            foreach (var fk in ForeignKeys)
                migrationBuilder.Sql($"ALTER TABLE `{fk.Table}` DROP FOREIGN KEY `{fk.Constraint}`;");

            // 2. Drop indexes on FK columns being swapped
            foreach (var ix in SwappedIndexes)
                migrationBuilder.Sql($"ALTER TABLE `{ix.Table}` DROP INDEX `{ix.IndexName}`;");

            // 3. Add temporary GUID PK column to every domain table and backfill with UUID()
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"ALTER TABLE `{table}` ADD COLUMN `_guid_id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL DEFAULT '';");
                migrationBuilder.Sql($"UPDATE `{table}` SET `_guid_id` = UUID();");
            }

            // 4. Add temporary GUID FK columns and backfill by joining old int PKs
            foreach (var fk in ForeignKeys)
            {
                var tmpCol = $"_guid_{fk.Column}";
                migrationBuilder.Sql($"ALTER TABLE `{fk.Table}` ADD COLUMN `{tmpCol}` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NULL;");
                migrationBuilder.Sql($"UPDATE `{fk.Table}` c INNER JOIN `{fk.RefTable}` p ON c.`{fk.Column}` = p.`Id` SET c.`{tmpCol}` = p.`_guid_id`;");
            }

            // 5. Swap primary keys on all 17 tables
            foreach (var table in Tables)
            {
                var oldType = table == "SystemLogs" ? "bigint" : "int";
                migrationBuilder.Sql($"ALTER TABLE `{table}` MODIFY COLUMN `Id` {oldType} NOT NULL;");
                migrationBuilder.Sql($"ALTER TABLE `{table}` DROP PRIMARY KEY, DROP COLUMN `Id`;");
                migrationBuilder.Sql($"ALTER TABLE `{table}` CHANGE COLUMN `_guid_id` `Id` char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL, ADD PRIMARY KEY (`Id`);");
            }

            // 6. Swap FK columns on all child tables
            foreach (var fk in ForeignKeys)
            {
                var tmpCol = $"_guid_{fk.Column}";
                var nullSql = fk.Nullable ? "NULL" : "NOT NULL";
                migrationBuilder.Sql($"ALTER TABLE `{fk.Table}` DROP COLUMN `{fk.Column}`;");
                migrationBuilder.Sql($"ALTER TABLE `{fk.Table}` CHANGE COLUMN `{tmpCol}` `{fk.Column}` char(36) CHARACTER SET ascii COLLATE ascii_general_ci {nullSql};");
            }

            // 7. Recreate indexes on the new GUID FK columns
            foreach (var ix in SwappedIndexes)
            {
                var uniqueSql = ix.Unique ? "UNIQUE " : "";
                migrationBuilder.Sql($"CREATE {uniqueSql}INDEX `{ix.IndexName}` ON `{ix.Table}` ({ix.Columns});");
            }

            // 8. Recreate all foreign keys with original ON DELETE rules
            foreach (var fk in ForeignKeys)
                migrationBuilder.Sql($"ALTER TABLE `{fk.Table}` ADD CONSTRAINT `{fk.Constraint}` FOREIGN KEY (`{fk.Column}`) REFERENCES `{fk.RefTable}` (`Id`) ON DELETE {fk.OnDelete};");

            migrationBuilder.Sql("SET FOREIGN_KEY_CHECKS = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Reverting GUID primary keys back to integer IDs is not supported.");
        }
    }
}
