using System.ComponentModel.DataAnnotations.Schema;

namespace EazyHost.Core.Entities;

[Table("DockerAppTemplates")]
public class DockerAppTemplate
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string Description { get; set; } = string.Empty;
    public string IconKey { get; set; } = "docker";
    public string? IconUrl { get; set; }
    public string Version { get; set; } = "latest";
    public string ComposeYaml { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }

    public Guid? DefaultRegistryId { get; set; }
    public DockerRegistry? DefaultRegistry { get; set; }

    public bool SupportsReverseProxy { get; set; } = true;
    public string? DefaultServiceName { get; set; }
    public int? DefaultContainerPort { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<DockerAppVariable> Variables { get; set; } = new List<DockerAppVariable>();
    public ICollection<DockerAppInstance> Instances { get; set; } = new List<DockerAppInstance>();
}

