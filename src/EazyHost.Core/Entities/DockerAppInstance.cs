using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("DockerAppInstances")]
public class DockerAppInstance
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public Guid DockerHostNodeId { get; set; }
    public ProxmoxNode DockerHostNode { get; set; } = null!;

    public Guid? TemplateId { get; set; }
    public DockerAppTemplate? Template { get; set; }

    public Guid? RegistryId { get; set; }
    public DockerRegistry? Registry { get; set; }

    public string DeployedByUserId { get; set; } = string.Empty;
    public ApplicationUser DeployedByUser { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public string StackSlug { get; set; } = string.Empty;
    public DockerAppStatus Status { get; set; } = DockerAppStatus.Pending;

    public string ComposeYamlSnapshot { get; set; } = string.Empty;
    public string EncryptedEnvJson { get; set; } = string.Empty;
    public string? ExtraEnvRaw { get; set; }
    public string? AssignedPortsJson { get; set; }

    public bool ProxyEnabled { get; set; } = false;
    public string? DomainName { get; set; }
    public string? LastError { get; set; }

    public DateTime? DeployedAtUtc { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<DockerAppJob> Jobs { get; set; } = new List<DockerAppJob>();
}

