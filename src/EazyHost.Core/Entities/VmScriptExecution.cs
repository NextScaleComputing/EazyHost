using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("VmScriptExecutions")]
public class VmScriptExecution
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid VirtualMachineId { get; set; }
    public VirtualMachine VirtualMachine { get; set; } = null!;

    public Guid? ScriptId { get; set; }
    public VmProvisioningScript? Script { get; set; }

    public string ScriptNameSnapshot { get; set; } = string.Empty;
    public string? DetectedDistro { get; set; }
    public VmScriptTriggerSource TriggerSource { get; set; } = VmScriptTriggerSource.OnDemand;
    public VmScriptExecutionStatus Status { get; set; } = VmScriptExecutionStatus.Queued;

    public string TargetHost { get; set; } = string.Empty;
    public int SshPort { get; set; } = 22;
    public string SshUsername { get; set; } = "root";
    public string? EncryptedCredentialsJson { get; set; }
    public string? VariablesJson { get; set; }

    public string? OutputLog { get; set; }
    public int? ExitCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? TriggeredByUserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
