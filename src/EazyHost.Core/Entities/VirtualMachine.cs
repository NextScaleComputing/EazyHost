using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class VirtualMachine
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }

    public Guid ProxmoxNodeId { get; set; }
    public ProxmoxNode ProxmoxNode { get; set; } = null!;

    public Guid VmPlanId { get; set; }
    public VmPlan VmPlan { get; set; } = null!;

    public Guid OsTemplateId { get; set; }
    public OsTemplate OsTemplate { get; set; } = null!;

    public int? ProxmoxVmId { get; set; }
    public string? ExternalVmId { get; set; }
    public string Hostname { get; set; } = string.Empty;
    public VmStatus Status { get; set; } = VmStatus.Pending;
    public string RootUsername { get; set; } = "root";
    public string? EncryptedInitialPassword { get; set; }
    public DateTime? InitialPasswordClearedAt { get; set; }
    public string? SshPublicKey { get; set; }
    public string? LastError { get; set; }

    public IpAddress? AssignedIp { get; set; }
    public ICollection<ProvisioningJob> ProvisioningJobs { get; set; } = new List<ProvisioningJob>();
    public ICollection<VirtualMachineShare> Shares { get; set; } = new List<VirtualMachineShare>();
    public ICollection<VmScriptExecution> ScriptExecutions { get; set; } = new List<VmScriptExecution>();
    public ICollection<VmNote> Notes { get; set; } = new List<VmNote>();

    public bool IsImported { get; set; } = false;
    public DateTime? AlertsMutedUntilUtc { get; set; }
    public DateTime? LastStatusSyncUtc { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
