using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ProjectMember
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public ProjectRole Role { get; set; } = ProjectRole.Viewer;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}
