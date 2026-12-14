using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("DockerAppJobs")]
public class DockerAppJob
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DockerAppInstanceId { get; set; }
    public DockerAppInstance Instance { get; set; } = null!;

    public DockerAppJobAction Action { get; set; } = DockerAppJobAction.Deploy;
    public ProvisioningJobStatus Status { get; set; } = ProvisioningJobStatus.Running;
    public string? TriggeredByUserId { get; set; }
    public string? OutputLog { get; set; }
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

