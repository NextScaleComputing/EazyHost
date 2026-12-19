using System.ComponentModel.DataAnnotations;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;

namespace EazyHost.Web.Models;

public class VmListViewModel
{
    public List<VirtualMachine> OwnedVms { get; set; } = new();
    public List<VirtualMachineShare> SharedWithMe { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<Project> Projects { get; set; } = new();
    public Dictionary<Guid, EazyHost.Core.Models.ProxmoxClusterVmInfo> LiveSpecs { get; set; } = new();
    public DateTime? LiveSpecsSyncedAtUtc { get; set; }
}

public class WalletViewModel
{
    public decimal Balance { get; set; }
    public List<WalletTransaction> Transactions { get; set; } = new();
    public List<Order> Orders { get; set; } = new();
}

public class VmDeployViewModel
{
    [Required]
    public Guid ClusterId { get; set; }

    public Guid? ProxmoxNodeId { get; set; }
    public Guid? ProjectId { get; set; }
    public string? HostnameSuffix { get; set; }
    public Guid? IpGroupId { get; set; }
    public Guid? IpAddressId { get; set; }

    [Required]
    public Guid VmPlanId { get; set; }

    [Required]
    public Guid OsTemplateId { get; set; }

    [Required, StringLength(63, MinimumLength = 3)]
    [RegularExpression(@"^[a-zA-Z0-9][a-zA-Z0-9\-\.]*[a-zA-Z0-9]$", ErrorMessage = "Hostname may contain letters, numbers, dots, and hyphens.")]
    public string Hostname { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Notes { get; set; }

    [StringLength(32)]
    [RegularExpression(@"^[a-zA-Z_][a-zA-Z0-9._-]{0,31}$", ErrorMessage = "Username must start with a letter or underscore and contain only letters, numbers, dots, hyphens, or underscores.")]
    public string? RootUsername { get; set; }

    [Required, StringLength(64, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string RootPassword { get; set; } = string.Empty;

    public string? SshPublicKey { get; set; }

    public decimal UserBalance { get; set; }
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<Project> Projects { get; set; } = new();
    public List<IpGroup> IpGroups { get; set; } = new();
    public List<VmPlan> Plans { get; set; } = new();
    public List<OsTemplate> Templates { get; set; } = new();
}

public class VmDetailsViewModel
{
    public VirtualMachine Vm { get; set; } = null!;
    public bool IsOwnerOrAdmin { get; set; }
    public VmSharePermission? MySharePermission { get; set; }
    public ProjectRole? MyProjectRole { get; set; }
    public List<Project> AssignableProjects { get; set; } = new();
    public List<VirtualMachineShare> Shares { get; set; } = new();
    public List<OsTemplate> Templates { get; set; } = new();
    public List<VmPlan> Plans { get; set; } = new();
    public List<ProvisioningJob> RecentJobs { get; set; } = new();
    public EazyHost.Core.Models.ProxmoxVmHardwareConfig? HardwareConfig { get; set; }
    public string? HardwareError { get; set; }
    public List<EazyHost.Core.Models.ProxmoxVmSnapshotInfo> Snapshots { get; set; } = new();
    public List<EazyHost.Core.Models.ProxmoxVmBackupInfo> Backups { get; set; } = new();
    public List<EazyHost.Core.Models.ProxmoxBackupStorageInfo> BackupStorages { get; set; } = new();
    public string? SnapshotBackupError { get; set; }
    public List<VmProvisioningScript> ProvisioningScripts { get; set; } = new();
    public List<VmScriptExecution> ScriptExecutions { get; set; } = new();
    public List<VmNote> Notes { get; set; } = new();
    public List<ProjectVmSuffix> ProjectSuffixes { get; set; } = new();
    public List<ProxmoxNode> MigrationTargetNodes { get; set; } = new();
    public List<ProxmoxNode> ProxmoxTargetNodes { get; set; } = new();
    public List<VmMigrationJob> MigrationJobs { get; set; } = new();
}
