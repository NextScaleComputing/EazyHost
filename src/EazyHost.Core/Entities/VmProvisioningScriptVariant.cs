using System.ComponentModel.DataAnnotations.Schema;

namespace EazyHost.Core.Entities;

[Table("VmProvisioningScriptVariants")]
public class VmProvisioningScriptVariant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ScriptId { get; set; }
    public VmProvisioningScript Script { get; set; } = null!;

    public string DistroKey { get; set; } = "default";
    public string ScriptBody { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
