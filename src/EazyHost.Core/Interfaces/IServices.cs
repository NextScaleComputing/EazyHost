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
    Task<IpAddress?> AllocateIpAsync(int proxmoxNodeId, int virtualMachineId, int? ipGroupId = null, CancellationToken ct = default);
    Task<ServiceResult> AssignIpToVmAsync(int ipAddressId, int virtualMachineId, CancellationToken ct = default);
    Task ReleaseIpAsync(int virtualMachineId, CancellationToken ct = default);
    Task ReleaseIpByIdAsync(int ipAddressId, CancellationToken ct = default);
    Task<ServiceResult> ToggleReserveAsync(int ipAddressId, CancellationToken ct = default);
    Task<ServiceResult<IpAddress>> AddSingleIpAsync(int ipGroupId, string address, bool isReserved = false, string? notes = null, CancellationToken ct = default);
    Task<int> BulkAddIpRangeAsync(int? proxmoxNodeId, string startIp, string endIp, int cidrPrefix, string gateway, int? proxmoxClusterId = null, string? notes = null, int? ipGroupId = null, CancellationToken ct = default);
}

public interface IVmService
{
    Task<ServiceResult<VirtualMachine>> DeployVmAsync(string userId, VmDeployRequest request, CancellationToken ct = default);
    Task<ServiceResult> RebuildVmAsync(string userId, int vmId, VmRebuildRequest request, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> ResizeVmAsync(string userId, int vmId, int newPlanId, bool autoReboot = true, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> CreateSnapshotAsync(string userId, int vmId, string name, string? description, bool includeRam, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> RollbackSnapshotAsync(string userId, int vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> DeleteSnapshotAsync(string userId, int vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> CreateBackupAsync(string userId, int vmId, string storage, string mode = "snapshot", string? notes = null, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> RestoreBackupAsync(string userId, int vmId, string backupVolId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> DeleteVmAsync(string userId, int vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> PowerActionAsync(string userId, int vmId, VmPowerAction action, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<ProxmoxVmStats>> GetVmStatsAsync(string userId, int vmId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<VirtualMachineShare>> ShareVmAsync(string ownerOrAdminUserId, int vmId, string targetEmail, VmSharePermission permission, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult> UnshareVmAsync(string ownerOrAdminUserId, int vmId, string targetUserId, bool isAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<int>> ImportExistingVmsFromProxmoxAsync(string adminUserId, int? clusterId = null, CancellationToken ct = default);
}
