namespace EazyHost.Core.Entities;

public class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Description { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;
    public ApplicationUser CreatedByUser { get; set; } = null!;

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ProjectMember> Members { get; set; } = new List<ProjectMember>();
    public ICollection<ProjectVmSuffix> VmSuffixes { get; set; } = new List<ProjectVmSuffix>();
    public ICollection<VirtualMachine> VirtualMachines { get; set; } = new List<VirtualMachine>();
    public ICollection<DockerAppInstance> DockerAppInstances { get; set; } = new List<DockerAppInstance>();
}
