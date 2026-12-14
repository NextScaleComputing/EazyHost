using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class VmScriptVariableDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string DefaultValue { get; set; } = string.Empty;
    public bool IsSecret { get; set; } = false;
}

public class VmDeployScriptSelection
{
    public Guid ScriptId { get; set; }
    public Dictionary<string, string>? Variables { get; set; }
}

public class RunVmScriptRequest
{
    public Guid ScriptId { get; set; }
    public string? SshUsername { get; set; }
    public int SshPort { get; set; } = 22;
    public string? SshPassword { get; set; }
    public string? SshPrivateKey { get; set; }
    public string? SshPrivateKeyPassphrase { get; set; }
    public Dictionary<string, string>? Variables { get; set; }
}

public class SaveVmScriptRequest
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Category { get; set; } = "Runtime";
    public string Description { get; set; } = string.Empty;
    public string IconKey { get; set; } = "docker";
    public int TimeoutSeconds { get; set; } = 600;
    public VmScriptPostActionType PostActionType { get; set; } = VmScriptPostActionType.None;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;
    public List<VmScriptVariableDefinition> Variables { get; set; } = new();
    public Dictionary<string, string> Variants { get; set; } = new();
}

public class SshExecutionCredentials
{
    public string? Password { get; set; }
    public string? PrivateKey { get; set; }
    public string? PrivateKeyPassphrase { get; set; }
    public Dictionary<string, string>? SecretVariables { get; set; }
}

public class SshScriptRunResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string? DetectedDistro { get; set; }
    public string OutputLog { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}
