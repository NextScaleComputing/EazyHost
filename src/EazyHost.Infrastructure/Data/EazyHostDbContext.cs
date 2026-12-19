using EazyHost.Core.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Data;

public class EazyHostDbContext : IdentityDbContext<ApplicationUser>
{
    public EazyHostDbContext(DbContextOptions<EazyHostDbContext> options) : base(options)
    {
    }

    public DbSet<ProxmoxCluster> ProxmoxClusters => Set<ProxmoxCluster>();
    public DbSet<ClusterUserAccess> ClusterUserAccesses => Set<ClusterUserAccess>();
    public DbSet<ProxmoxNode> ProxmoxNodes => Set<ProxmoxNode>();
    public DbSet<OsTemplate> OsTemplates => Set<OsTemplate>();
    public DbSet<OsTemplateNodeReplica> OsTemplateNodeReplicas => Set<OsTemplateNodeReplica>();
    public DbSet<VmPlan> VmPlans => Set<VmPlan>();
    public DbSet<IpGroup> IpGroups => Set<IpGroup>();
    public DbSet<IpAddress> IpAddresses => Set<IpAddress>();
    public DbSet<VirtualMachine> VirtualMachines => Set<VirtualMachine>();
    public DbSet<VirtualMachineShare> VirtualMachineShares => Set<VirtualMachineShare>();
    public DbSet<ProvisioningJob> ProvisioningJobs => Set<ProvisioningJob>();
    public DbSet<WalletTransaction> WalletTransactions => Set<WalletTransaction>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<StorageNas> StorageNasAppliances => Set<StorageNas>();
    public DbSet<ClusterStorageLink> ClusterStorageLinks => Set<ClusterStorageLink>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectVmSuffix> ProjectVmSuffixes => Set<ProjectVmSuffix>();
    public DbSet<VmNote> VmNotes => Set<VmNote>();
    public DbSet<SystemLog> SystemLogs => Set<SystemLog>();
    public DbSet<DockerRegistry> DockerRegistries => Set<DockerRegistry>();
    public DbSet<DockerAppTemplate> DockerAppTemplates => Set<DockerAppTemplate>();
    public DbSet<DockerAppVariable> DockerAppVariables => Set<DockerAppVariable>();
    public DbSet<DockerAppInstance> DockerAppInstances => Set<DockerAppInstance>();
    public DbSet<DockerAppJob> DockerAppJobs => Set<DockerAppJob>();
    public DbSet<VmProvisioningScript> VmProvisioningScripts => Set<VmProvisioningScript>();
    public DbSet<VmProvisioningScriptVariant> VmProvisioningScriptVariants => Set<VmProvisioningScriptVariant>();
    public DbSet<VmScriptExecution> VmScriptExecutions => Set<VmScriptExecution>();
    public DbSet<VmMigrationJob> VmMigrationJobs => Set<VmMigrationJob>();
    public DbSet<OAuthServer> OAuthServers => Set<OAuthServer>();
    public DbSet<NodeHealthSnapshot> NodeHealthSnapshots => Set<NodeHealthSnapshot>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertChannel> AlertChannels => Set<AlertChannel>();
    public DbSet<AlertIncident> AlertIncidents => Set<AlertIncident>();
    public DbSet<McpApiKey> McpApiKeys => Set<McpApiKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(EazyHostDbContext).Assembly);
    }
}
