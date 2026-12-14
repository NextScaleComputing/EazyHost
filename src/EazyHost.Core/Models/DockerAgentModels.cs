using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class DockerAgentHostStatus
{
    public bool IsOnline { get; set; }
    public string? ErrorMessage { get; set; }
    public string AgentVersion { get; set; } = "1.0.0";
    public string DockerVersion { get; set; } = string.Empty;
    public string ComposeVersion { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public int CpuCores { get; set; }
    public long MemoryTotalBytes { get; set; }
    public long DiskFreeBytes { get; set; }
    public string StacksBasePath { get; set; } = "/opt/eazyhost/stacks";
    public List<int> BoundPorts { get; set; } = new();
}

public class DockerAgentRegistryAuth
{
    public string ServerUrl { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class DockerAgentDeployRequest
{
    public string StackSlug { get; set; } = string.Empty;
    public string ComposeYaml { get; set; } = string.Empty;
    public Dictionary<string, string> EnvVars { get; set; } = new();
    public string? ExtraEnvRaw { get; set; }
    public string? StacksBasePath { get; set; }
    public List<DockerAgentRegistryAuth> Registries { get; set; } = new();
    public bool PullImages { get; set; } = true;
}

public class DockerAgentStackActionRequest
{
    public string Action { get; set; } = "restart";
    public string? StacksBasePath { get; set; }
    public List<DockerAgentRegistryAuth> Registries { get; set; } = new();
}

public class DockerAgentContainerInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Service { get; set; } = string.Empty;
    public string Image { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Health { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Ports { get; set; } = string.Empty;
}

public class DockerAgentStackInfo
{
    public string Slug { get; set; } = string.Empty;
    public string Status { get; set; } = "Stopped";
    public int RunningContainers { get; set; }
    public int TotalContainers { get; set; }
    public List<int> BoundPorts { get; set; } = new();
    public List<DockerAgentContainerInfo> Containers { get; set; } = new();
}

public class DockerAgentCommandResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string Output { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public DockerAgentStackInfo? Stack { get; set; }
}

public class DockerAgentLogsResponse
{
    public string Slug { get; set; } = string.Empty;
    public string? Service { get; set; }
    public string Logs { get; set; } = string.Empty;
}

public class ParsedComposeResult
{
    public string ComposeYaml { get; set; } = string.Empty;
    public string? SuggestedName { get; set; }
    public string? PrimaryServiceName { get; set; }
    public int? PrimaryContainerPort { get; set; }
    public List<ParsedComposeVariable> Variables { get; set; } = new();
}

public class ParsedComposeVariable
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public DockerAppVariableType Type { get; set; } = DockerAppVariableType.String;
    public string? DefaultValue { get; set; }
    public bool IsRequired { get; set; } = true;
    public bool AutoGenerate { get; set; } = false;
}

public class DeployDockerAppRequest
{
    public Guid ProjectId { get; set; }
    public Guid DockerHostNodeId { get; set; }
    public Guid? TemplateId { get; set; }
    public Guid? RegistryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? StackSlug { get; set; }
    public string? CustomComposeYaml { get; set; }
    public Dictionary<string, string> EnvVars { get; set; } = new();
    public string? ExtraEnvRaw { get; set; }
    public bool ProxyEnabled { get; set; } = false;
    public string? DomainName { get; set; }
}

public class UpdateDockerAppConfigRequest
{
    public Dictionary<string, string> EnvVars { get; set; } = new();
    public string? ExtraEnvRaw { get; set; }
    public string? ComposeYaml { get; set; }
    public bool ProxyEnabled { get; set; } = false;
    public string? DomainName { get; set; }
    public Guid? RegistryId { get; set; }
}

