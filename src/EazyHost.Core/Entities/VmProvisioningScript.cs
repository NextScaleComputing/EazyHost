using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("VmProvisioningScripts")]
public class VmProvisioningScript
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Category { get; set; } = "Runtime";
    public string Description { get; set; } = string.Empty;
    public string IconKey { get; set; } = "docker";
    public int TimeoutSeconds { get; set; } = 600;
    public VmScriptPostActionType PostActionType { get; set; } = VmScriptPostActionType.None;
    public string VariablesJson { get; set; } = "[]";
    public bool IsActive { get; set; } = true;
    public bool IsSystemSeeded { get; set; } = false;
    public int SortOrder { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<VmProvisioningScriptVariant> Variants { get; set; } = new List<VmProvisioningScriptVariant>();
    public ICollection<VmScriptExecution> Executions { get; set; } = new List<VmScriptExecution>();
}
