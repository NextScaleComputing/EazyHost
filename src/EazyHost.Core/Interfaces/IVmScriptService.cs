using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IVmScriptService
{
    Task<List<VmProvisioningScript>> GetScriptsAsync(bool activeOnly = false, CancellationToken ct = default);
    Task<VmProvisioningScript?> GetScriptAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<VmProvisioningScript>> SaveScriptAsync(SaveVmScriptRequest request, CancellationToken ct = default);
    Task<ServiceResult> ToggleScriptAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult> DeleteScriptAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult> ResetSystemScriptAsync(Guid id, CancellationToken ct = default);
    Task<List<VmScriptExecution>> GetExecutionsAsync(Guid vmId, int take = 30, CancellationToken ct = default);
    Task<ServiceResult<VmScriptExecution>> QueueOnDemandExecutionAsync(string userId, Guid vmId, RunVmScriptRequest request, bool isAdmin = false, CancellationToken ct = default);
    Task QueueDeployExecutionsAsync(VirtualMachine vm, string triggeredByUserId, string rootPassword, List<VmDeployScriptSelection> selections, CancellationToken ct = default);
}

public interface ISshScriptRunner
{
    Task<bool> WaitForSshReadyAsync(string host, int port, string username, SshExecutionCredentials creds, TimeSpan maxWait, CancellationToken ct = default);
    Task<string?> DetectDistroAsync(string host, int port, string username, SshExecutionCredentials creds, CancellationToken ct = default);
    Task<SshScriptRunResult> ExecuteScriptAsync(string host, int port, string username, SshExecutionCredentials creds, string scriptBody, int timeoutSeconds, CancellationToken ct = default);
}
