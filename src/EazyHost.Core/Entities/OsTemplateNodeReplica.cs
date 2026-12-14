using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("OsTemplateNodeReplicas")]
public class OsTemplateNodeReplica
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OsTemplateId { get; set; }
    public OsTemplate OsTemplate { get; set; } = null!;

    public Guid ProxmoxNodeId { get; set; }
    public ProxmoxNode ProxmoxNode { get; set; } = null!;

    public int? ProxmoxTemplateVmId { get; set; }
    public TemplateReplicaStatus Status { get; set; } = TemplateReplicaStatus.Queued;
    public bool ForceReplace { get; set; } = false;
    public string? LastError { get; set; }
    public DateTime? SyncedAtUtc { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
