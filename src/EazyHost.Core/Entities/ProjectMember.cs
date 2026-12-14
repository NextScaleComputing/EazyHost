using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ProjectMember
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public ProjectRole Role { get; set; } = ProjectRole.Viewer;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}
