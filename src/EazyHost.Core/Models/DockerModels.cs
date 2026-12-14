namespace EazyHost.Core.Models;

public class DockerHostOverview
{
    public bool IsOnline { get; set; }
    public string? ErrorMessage { get; set; }
    public bool IsPortainer { get; set; }
    public int PortainerEndpointId { get; set; } = 1;
    public string ServerName { get; set; } = string.Empty;
    public string DockerVersion { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string KernelVersion { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public int CpuCores { get; set; }
    public long MemoryTotalBytes { get; set; }
    public int ContainersRunning { get; set; }
    public int ContainersPaused { get; set; }
    public int ContainersStopped { get; set; }
    public int ImagesCount { get; set; }
    public List<DockerContainerInfo> Containers { get; set; } = new();
    public List<DockerImageInfo> Images { get; set; } = new();
    public List<DockerStackInfo> Stacks { get; set; } = new();
}

public class DockerContainerInfo
{
    public string Id { get; set; } = string.Empty;
    public string ShortId => Id.Length > 12 ? Id[..12] : Id;
    public string Name { get; set; } = string.Empty;
    public string Image { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Ports { get; set; } = string.Empty;
    public string? StackName { get; set; }
    public string? ServiceName { get; set; }
    public DateTime? CreatedUtc { get; set; }
}

public class DockerImageInfo
{
    public string Id { get; set; } = string.Empty;
    public string ShortId => Id.Replace("sha256:", "").Length > 12 ? Id.Replace("sha256:", "")[..12] : Id;
    public List<string> RepoTags { get; set; } = new();
    public long SizeBytes { get; set; }
    public DateTime? CreatedUtc { get; set; }
    public bool InUse { get; set; }
}

public class DockerStackInfo
{
    public string Name { get; set; } = string.Empty;
    public int? PortainerStackId { get; set; }
    public string Source { get; set; } = "Compose";
    public int TotalContainers { get; set; }
    public int RunningContainers { get; set; }
    public List<string> ContainerIds { get; set; } = new();
    public string Status => RunningContainers == TotalContainers && TotalContainers > 0
        ? "Running"
        : RunningContainers > 0 ? "Partial" : "Stopped";
}
