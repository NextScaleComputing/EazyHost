using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IWalletService
{
    Task<decimal> GetBalanceAsync(string userId, CancellationToken ct = default);
    Task<ServiceResult<WalletTransaction>> CreditAsync(string userId, decimal amount, WalletTransactionType type, string description, CancellationToken ct = default);
    Task<ServiceResult<WalletTransaction>> DebitAsync(string userId, decimal amount, WalletTransactionType type, string description, CancellationToken ct = default);
    Task<List<WalletTransaction>> GetTransactionsAsync(string userId, int take = 50, CancellationToken ct = default);
}

public interface IIpamService
{
    Task<IpAddress?> AllocateIpAsync(Guid proxmoxNodeId, Guid virtualMachineId, Guid? ipGroupId = null, Guid? ipAddressId = null, CancellationToken ct = default);
    Task<ServiceResult> AssignIpToVmAsync(Guid ipAddressId, Guid virtualMachineId, CancellationToken ct = default);
    Task<ServiceResult<IpAddress>> AssignOrCreateIpAsync(Guid virtualMachineId, string address, string? gateway = null, int? cidrPrefix = null, CancellationToken ct = default);
    Task ReleaseIpAsync(Guid virtualMachineId, CancellationToken ct = default);
    Task ReleaseIpByIdAsync(Guid ipAddressId, CancellationToken ct = default);
    Task<ServiceResult> ToggleReserveAsync(Guid ipAddressId, CancellationToken ct = default);
    Task<ServiceResult<IpAddress>> AddSingleIpAsync(Guid ipGroupId, string address, bool isReserved = false, string? notes = null, CancellationToken ct = default);
    Task<int> BulkAddIpRangeAsync(Guid? proxmoxNodeId, string startIp, string endIp, int cidrPrefix, string gateway, Guid? proxmoxClusterId = null, string? notes = null, Guid? ipGroupId = null, CancellationToken ct = default);
}

public interface IVmService
{
    Task<ServiceResult<VirtualMachine>> DeployVmAsync(string userId, VmDeployRequest request, CancellationToken ct = default);
    Task<ServiceResult> RebuildVmAsync(string userId, Guid vmId, VmRebuildRequest request, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> ResizeVmAsync(string userId, Guid vmId, Guid newPlanId, bool autoReboot = true, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> MigrateVmAsync(string userId, Guid vmId, VmMigrateRequest request, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> CreateSnapshotAsync(string userId, Guid vmId, string name, string? description, bool includeRam, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> RollbackSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> DeleteSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> CreateBackupAsync(string userId, Guid vmId, string storage, string mode = "snapshot", string? notes = null, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> RestoreBackupAsync(string userId, Guid vmId, string backupVolId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> DeleteVmAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> PowerActionAsync(string userId, Guid vmId, VmPowerAction action, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<ProxmoxVmStats>> GetVmStatsAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<string>> RevealInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> RemoveInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<VirtualMachineShare>> ShareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetEmail, VmSharePermission permission, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> UnshareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetUserId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<int>> ImportExistingVmsFromProxmoxAsync(string adminUserId, Guid? clusterId = null, Guid? nodeId = null, CancellationToken ct = default);
}
