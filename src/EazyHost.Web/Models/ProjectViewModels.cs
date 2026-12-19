using EazyHost.Core.Entities;
using EazyHost.Core.Enums;

namespace EazyHost.Web.Models;

public class ProjectListItemViewModel
{
    public Project Project { get; set; } = null!;
    public ProjectRole? MyRole { get; set; }
    public int VmCount { get; set; }
    public int RunningVmCount { get; set; }
    public int MemberCount { get; set; }
}

public class ProjectDetailsViewModel
{
    public Project Project { get; set; } = null!;
    public ProjectRole? MyRole { get; set; }
    public bool IsSystemAdmin { get; set; }
    public bool CanManageMembers => IsSystemAdmin || MyRole is ProjectRole.Owner or ProjectRole.Admin;
    public bool CanManageVms => IsSystemAdmin || MyRole is ProjectRole.Owner or ProjectRole.Admin;
    public bool CanDeployVm => IsSystemAdmin || MyRole is ProjectRole.Owner or ProjectRole.Admin or ProjectRole.Operator;
    public bool CanDeleteProject => IsSystemAdmin || MyRole == ProjectRole.Owner;
    public List<VirtualMachine> Vms { get; set; } = new();
    public List<DockerAppInstance> DockerApps { get; set; } = new();
    public List<ProjectMember> Members { get; set; } = new();
    public List<ProjectVmSuffix> VmSuffixes { get; set; } = new();
    public List<VirtualMachine> AssignableVms { get; set; } = new();
}
