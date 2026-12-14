using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IVmMigrationService
{
    Task<ServiceResult<HyperVVmInspection>> InspectHyperVVmAsync(Guid sourceNodeId, string externalVmId, CancellationToken ct = default);
    Task<ServiceResult<VmMigrationJob>> QueueSingleMigrationAsync(string userId, bool isAdmin, CreateVmMigrationRequest request, CancellationToken ct = default);
    Task<ServiceResult<List<VmMigrationJob>>> QueueBatchMigrationAsync(string userId, BatchCreateVmMigrationRequest request, CancellationToken ct = default);
    Task<List<VmMigrationJob>> GetJobsAsync(Guid? sourceVmId = null, int take = 50, CancellationToken ct = default);
    Task<VmMigrationJob?> GetJobAsync(Guid jobId, CancellationToken ct = default);
    Task<ServiceResult> CancelJobAsync(Guid jobId, string userId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult<VmMigrationJob>> RetryJobAsync(Guid jobId, string userId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult<ProxmoxSshTestResult>> TestProxmoxSshAsync(Guid targetNodeId, string? stagingPath = null, CancellationToken ct = default);
    ProxmoxSshConnectionInfo ResolveProxmoxSshCredentials(ProxmoxNode node);
}

public class ProxmoxSshTestResult
{
    public bool Connected { get; set; }
    public string? ProxmoxVersion { get; set; }
    public string StagingPath { get; set; } = string.Empty;
    public long StagingFreeBytes { get; set; }
    public bool HasCurl { get; set; }
    public bool HasQm { get; set; }
    public string? ErrorMessage { get; set; }
}
