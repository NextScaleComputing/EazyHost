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

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(150);
            e.Property(u => u.CreditBalance).HasPrecision(18, 2);
        });

        builder.Entity<ProxmoxCluster>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(100).IsRequired();
            e.Property(c => c.Slug).HasMaxLength(100).IsRequired();
            e.HasIndex(c => c.Slug).IsUnique();
            e.Property(c => c.Location).HasMaxLength(120);
            e.Property(c => c.Description).HasMaxLength(500);
        });

        builder.Entity<ClusterUserAccess>(e =>
        {
            e.HasIndex(a => new { a.ProxmoxClusterId, a.UserId }).IsUnique();

            e.HasOne(a => a.ProxmoxCluster)
                .WithMany(c => c.UserAccesses)
                .HasForeignKey(a => a.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProxmoxNode>(e =>
        {
            e.Property(n => n.Name).HasMaxLength(100).IsRequired();
            e.Property(n => n.Host).HasMaxLength(255).IsRequired();
            e.Property(n => n.NodeName).HasMaxLength(64).IsRequired();
            e.Property(n => n.Username).HasMaxLength(128);
            e.Property(n => n.Password).HasMaxLength(255);
            e.Property(n => n.ApiTokenId).HasMaxLength(200);
            e.Property(n => n.ApiTokenSecret).HasMaxLength(255);
            e.Property(n => n.StoragePool).HasMaxLength(100);
            e.Property(n => n.BridgeName).HasMaxLength(64);
            e.Property(n => n.DockerAgentUrl).HasMaxLength(255);
            e.Property(n => n.DockerStacksPath).HasMaxLength(255);
            e.Property(n => n.DockerBaseDomain).HasMaxLength(255);
            e.Property(n => n.DockerProxyNetwork).HasMaxLength(100);
            e.Property(n => n.SshUsername).HasMaxLength(128);
            e.Property(n => n.MigrationStagingPath).HasMaxLength(500);

            e.HasOne(n => n.ProxmoxCluster)
                .WithMany(c => c.Nodes)
                .HasForeignKey(n => n.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<OsTemplate>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(100).IsRequired();
            e.Property(t => t.Slug).HasMaxLength(100).IsRequired();
            e.HasIndex(t => new { t.ProxmoxClusterId, t.Slug }).IsUnique();
            e.Property(t => t.DefaultUsername).HasMaxLength(64);
            e.Property(t => t.TemplatePath).HasMaxLength(500);
            e.Property(t => t.IconKey).HasMaxLength(64);

            e.HasOne(t => t.ProxmoxCluster)
                .WithMany(c => c.OsTemplates)
                .HasForeignKey(t => t.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<OsTemplateNodeReplica>(e =>
        {
            e.ToTable("OsTemplateNodeReplicas");
            e.HasIndex(r => new { r.OsTemplateId, r.ProxmoxNodeId }).IsUnique();
            e.Property(r => r.LastError).HasMaxLength(2000);

            e.HasOne(r => r.OsTemplate)
                .WithMany(t => t.NodeReplicas)
                .HasForeignKey(r => r.OsTemplateId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.ProxmoxNode)
                .WithMany()
                .HasForeignKey(r => r.ProxmoxNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VmPlan>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(100).IsRequired();
            e.Property(p => p.Slug).HasMaxLength(100).IsRequired();
            e.HasIndex(p => p.Slug).IsUnique();
            e.Property(p => p.MonthlyPrice).HasPrecision(18, 2);
        });

        builder.Entity<IpGroup>(e =>
        {
            e.ToTable("IpGroups");
            e.Property(g => g.Name).HasMaxLength(120).IsRequired();
            e.Property(g => g.NetworkCidr).HasMaxLength(64).IsRequired();
            e.Property(g => g.Gateway).HasMaxLength(45).IsRequired();
            e.Property(g => g.DnsServers).HasMaxLength(200);
            e.Property(g => g.Description).HasMaxLength(500);

            e.HasOne(g => g.ProxmoxCluster)
                .WithMany()
                .HasForeignKey(g => g.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<IpAddress>(e =>
        {
            e.Property(ip => ip.Address).HasMaxLength(45).IsRequired();
            e.Property(ip => ip.Gateway).HasMaxLength(45).IsRequired();
            e.HasIndex(ip => ip.Address).IsUnique();

            e.HasOne(ip => ip.IpGroup)
                .WithMany(g => g.IpAddresses)
                .HasForeignKey(ip => ip.IpGroupId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(ip => ip.ProxmoxCluster)
                .WithMany()
                .HasForeignKey(ip => ip.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(ip => ip.ProxmoxNode)
                .WithMany(n => n.IpAddresses)
                .HasForeignKey(ip => ip.ProxmoxNodeId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(ip => ip.VirtualMachine)
                .WithOne(vm => vm.AssignedIp)
                .HasForeignKey<IpAddress>(ip => ip.VirtualMachineId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<VirtualMachine>(e =>
        {
            e.Property(vm => vm.Hostname).HasMaxLength(128).IsRequired();
            e.Property(vm => vm.ExternalVmId).HasMaxLength(100);
            e.Property(vm => vm.RootUsername).HasMaxLength(64);
            e.Property(vm => vm.EncryptedInitialPassword).HasMaxLength(2000);
            e.Property(vm => vm.LastError).HasMaxLength(1000);

            e.HasOne(vm => vm.User)
                .WithMany(u => u.VirtualMachines)
                .HasForeignKey(vm => vm.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(vm => vm.Project)
                .WithMany(p => p.VirtualMachines)
                .HasForeignKey(vm => vm.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(vm => vm.ProxmoxNode)
                .WithMany(n => n.VirtualMachines)
                .HasForeignKey(vm => vm.ProxmoxNodeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(vm => vm.VmPlan)
                .WithMany()
                .HasForeignKey(vm => vm.VmPlanId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(vm => vm.OsTemplate)
                .WithMany()
                .HasForeignKey(vm => vm.OsTemplateId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<VirtualMachineShare>(e =>
        {
            e.HasIndex(s => new { s.VirtualMachineId, s.SharedWithUserId }).IsUnique();

            e.HasOne(s => s.VirtualMachine)
                .WithMany(vm => vm.Shares)
                .HasForeignKey(s => s.VirtualMachineId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(s => s.SharedWithUser)
                .WithMany()
                .HasForeignKey(s => s.SharedWithUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProvisioningJob>(e =>
        {
            e.Property(j => j.ProxmoxUpid).HasMaxLength(255);
            e.Property(j => j.ErrorMessage).HasMaxLength(2000);

            e.HasOne(j => j.VirtualMachine)
                .WithMany(vm => vm.ProvisioningJobs)
                .HasForeignKey(j => j.VirtualMachineId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WalletTransaction>(e =>
        {
            e.Property(t => t.Amount).HasPrecision(18, 2);
            e.Property(t => t.BalanceAfter).HasPrecision(18, 2);
            e.Property(t => t.Description).HasMaxLength(255);

            e.HasOne(t => t.User)
                .WithMany(u => u.WalletTransactions)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Order>(e =>
        {
            e.Property(o => o.OrderNumber).HasMaxLength(50).IsRequired();
            e.HasIndex(o => o.OrderNumber).IsUnique();
            e.Property(o => o.Amount).HasPrecision(18, 2);

            e.HasOne(o => o.User)
                .WithMany(u => u.Orders)
                .HasForeignKey(o => o.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(o => o.VmPlan)
                .WithMany()
                .HasForeignKey(o => o.VmPlanId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(o => o.VirtualMachine)
                .WithMany()
                .HasForeignKey(o => o.VirtualMachineId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<StorageNas>(e =>
        {
            e.ToTable("StorageNas");
            e.Property(n => n.Name).HasMaxLength(120).IsRequired();
            e.Property(n => n.Host).HasMaxLength(255).IsRequired();
            e.Property(n => n.Username).HasMaxLength(128);
            e.Property(n => n.Password).HasMaxLength(255);
            e.Property(n => n.ApiKey).HasMaxLength(512);
            e.Property(n => n.Location).HasMaxLength(120);
            e.Property(n => n.Description).HasMaxLength(500);
        });

        builder.Entity<ClusterStorageLink>(e =>
        {
            e.ToTable("ClusterStorageLinks");
            e.Property(l => l.StorageName).HasMaxLength(100).IsRequired();
            e.Property(l => l.ExportPath).HasMaxLength(500).IsRequired();
            e.Property(l => l.ContentTypes).HasMaxLength(200);
            e.Property(l => l.ShareUsername).HasMaxLength(128);
            e.Property(l => l.SharePassword).HasMaxLength(255);
            e.Property(l => l.Notes).HasMaxLength(500);

            e.HasOne(l => l.StorageNas)
                .WithMany(n => n.ClusterLinks)
                .HasForeignKey(l => l.StorageNasId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(l => l.ProxmoxCluster)
                .WithMany(c => c.StorageLinks)
                .HasForeignKey(l => l.ProxmoxClusterId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Project>(e =>
        {
            e.ToTable("Projects");
            e.Property(p => p.Name).HasMaxLength(120).IsRequired();
            e.Property(p => p.Slug).HasMaxLength(120).IsRequired();
            e.HasIndex(p => p.Slug).IsUnique();
            e.Property(p => p.Code).HasMaxLength(24);
            e.Property(p => p.Description).HasMaxLength(500);

            e.HasOne(p => p.CreatedByUser)
                .WithMany()
                .HasForeignKey(p => p.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ProjectMember>(e =>
        {
            e.ToTable("ProjectMembers");
            e.HasIndex(m => new { m.ProjectId, m.UserId }).IsUnique();

            e.HasOne(m => m.Project)
                .WithMany(p => p.Members)
                .HasForeignKey(m => m.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SystemLog>(e =>
        {
            e.ToTable("SystemLogs");
            e.Property(l => l.Level).HasMaxLength(16).IsRequired();
            e.Property(l => l.Category).HasMaxLength(32).IsRequired();
            e.Property(l => l.Action).HasMaxLength(120).IsRequired();
            e.Property(l => l.Message).HasMaxLength(1000).IsRequired();
            e.Property(l => l.UserId).HasMaxLength(255);
            e.Property(l => l.UserName).HasMaxLength(150);
            e.Property(l => l.EntityType).HasMaxLength(40);
            e.Property(l => l.EntityId).HasMaxLength(64);
            e.Property(l => l.HttpMethod).HasMaxLength(12);
            e.Property(l => l.RequestPath).HasMaxLength(256);
            e.Property(l => l.IpAddress).HasMaxLength(64);
            e.Property(l => l.Source).HasMaxLength(24).IsRequired();
            e.HasIndex(l => l.CreatedAtUtc);
            e.HasIndex(l => new { l.Level, l.CreatedAtUtc });
            e.HasIndex(l => new { l.Category, l.CreatedAtUtc });
            e.HasIndex(l => new { l.UserId, l.CreatedAtUtc });
        });

        builder.Entity<DockerRegistry>(e =>
        {
            e.ToTable("DockerRegistries");
            e.Property(r => r.Name).HasMaxLength(120).IsRequired();
            e.Property(r => r.ServerUrl).HasMaxLength(255).IsRequired();
            e.Property(r => r.Username).HasMaxLength(128).IsRequired();
            e.Property(r => r.EncryptedPassword).HasMaxLength(2000).IsRequired();
            e.Property(r => r.Description).HasMaxLength(500);
        });

        builder.Entity<DockerAppTemplate>(e =>
        {
            e.ToTable("DockerAppTemplates");
            e.Property(t => t.Name).HasMaxLength(120).IsRequired();
            e.Property(t => t.Slug).HasMaxLength(120).IsRequired();
            e.HasIndex(t => t.Slug).IsUnique();
            e.Property(t => t.Category).HasMaxLength(64).IsRequired();
            e.Property(t => t.Description).HasMaxLength(1000);
            e.Property(t => t.IconKey).HasMaxLength(64);
            e.Property(t => t.IconUrl).HasMaxLength(500);
            e.Property(t => t.Version).HasMaxLength(64);
            e.Property(t => t.SourceUrl).HasMaxLength(500);
            e.Property(t => t.DefaultServiceName).HasMaxLength(120);

            e.HasOne(t => t.DefaultRegistry)
                .WithMany()
                .HasForeignKey(t => t.DefaultRegistryId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<DockerAppVariable>(e =>
        {
            e.ToTable("DockerAppVariables");
            e.Property(v => v.Key).HasMaxLength(120).IsRequired();
            e.Property(v => v.Label).HasMaxLength(150).IsRequired();
            e.Property(v => v.Description).HasMaxLength(500);
            e.Property(v => v.DefaultValue).HasMaxLength(500);
            e.Property(v => v.OptionsJson).HasMaxLength(2000);
            e.HasIndex(v => new { v.DockerAppTemplateId, v.Key }).IsUnique();

            e.HasOne(v => v.Template)
                .WithMany(t => t.Variables)
                .HasForeignKey(v => v.DockerAppTemplateId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DockerAppInstance>(e =>
        {
            e.ToTable("DockerAppInstances");
            e.Property(i => i.Name).HasMaxLength(120).IsRequired();
            e.Property(i => i.StackSlug).HasMaxLength(80).IsRequired();
            e.HasIndex(i => new { i.DockerHostNodeId, i.StackSlug }).IsUnique();
            e.Property(i => i.AssignedPortsJson).HasMaxLength(1000);
            e.Property(i => i.DomainName).HasMaxLength(255);
            e.Property(i => i.LastError).HasMaxLength(2000);

            e.HasOne(i => i.Project)
                .WithMany(p => p.DockerAppInstances)
                .HasForeignKey(i => i.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(i => i.DockerHostNode)
                .WithMany(n => n.DockerAppInstances)
                .HasForeignKey(i => i.DockerHostNodeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(i => i.Template)
                .WithMany(t => t.Instances)
                .HasForeignKey(i => i.TemplateId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(i => i.Registry)
                .WithMany()
                .HasForeignKey(i => i.RegistryId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(i => i.DeployedByUser)
                .WithMany()
                .HasForeignKey(i => i.DeployedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DockerAppJob>(e =>
        {
            e.ToTable("DockerAppJobs");
            e.Property(j => j.TriggeredByUserId).HasMaxLength(255);
            e.Property(j => j.ErrorMessage).HasMaxLength(2000);

            e.HasOne(j => j.Instance)
                .WithMany(i => i.Jobs)
                .HasForeignKey(j => j.DockerAppInstanceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VmProvisioningScript>(e =>
        {
            e.ToTable("VmProvisioningScripts");
            e.Property(s => s.Name).HasMaxLength(150).IsRequired();
            e.Property(s => s.Slug).HasMaxLength(120).IsRequired();
            e.HasIndex(s => s.Slug).IsUnique();
            e.Property(s => s.Category).HasMaxLength(64).IsRequired();
            e.Property(s => s.Description).HasMaxLength(1000);
            e.Property(s => s.IconKey).HasMaxLength(64);
        });

        builder.Entity<VmProvisioningScriptVariant>(e =>
        {
            e.ToTable("VmProvisioningScriptVariants");
            e.Property(v => v.DistroKey).HasMaxLength(32).IsRequired();
            e.HasIndex(v => new { v.ScriptId, v.DistroKey }).IsUnique();

            e.HasOne(v => v.Script)
                .WithMany(s => s.Variants)
                .HasForeignKey(v => v.ScriptId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VmScriptExecution>(e =>
        {
            e.ToTable("VmScriptExecutions");
            e.Property(x => x.ScriptNameSnapshot).HasMaxLength(150).IsRequired();
            e.Property(x => x.DetectedDistro).HasMaxLength(64);
            e.Property(x => x.TargetHost).HasMaxLength(255).IsRequired();
            e.Property(x => x.SshUsername).HasMaxLength(128).IsRequired();
            e.Property(x => x.ErrorMessage).HasMaxLength(2000);
            e.Property(x => x.TriggeredByUserId).HasMaxLength(255);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.VirtualMachineId, x.CreatedAt });

            e.HasOne(x => x.VirtualMachine)
                .WithMany(v => v.ScriptExecutions)
                .HasForeignKey(x => x.VirtualMachineId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.Script)
                .WithMany(s => s.Executions)
                .HasForeignKey(x => x.ScriptId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<VmMigrationJob>(e =>
        {
            e.ToTable("VmMigrationJobs");
            e.Property(j => j.SourceExternalVmId).HasMaxLength(100).IsRequired();
            e.Property(j => j.SourceVmName).HasMaxLength(150).IsRequired();
            e.Property(j => j.TargetVmName).HasMaxLength(150).IsRequired();
            e.Property(j => j.TargetStorage).HasMaxLength(100).IsRequired();
            e.Property(j => j.TargetBridge).HasMaxLength(64).IsRequired();
            e.Property(j => j.StagingPath).HasMaxLength(500).IsRequired();
            e.Property(j => j.StatusMessage).HasMaxLength(500);
            e.Property(j => j.ExportSessionId).HasMaxLength(100);
            e.Property(j => j.TriggeredByUserId).HasMaxLength(255);
            e.Property(j => j.ErrorMessage).HasMaxLength(2000);
            e.HasIndex(j => new { j.Status, j.CreatedAt });
            e.HasIndex(j => new { j.SourceVirtualMachineId, j.CreatedAt });

            e.HasOne(j => j.SourceNode)
                .WithMany()
                .HasForeignKey(j => j.SourceNodeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(j => j.TargetNode)
                .WithMany()
                .HasForeignKey(j => j.TargetNodeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(j => j.SourceVirtualMachine)
                .WithMany()
                .HasForeignKey(j => j.SourceVirtualMachineId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(j => j.TargetVirtualMachine)
                .WithMany()
                .HasForeignKey(j => j.TargetVirtualMachineId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(j => j.TriggeredByUser)
                .WithMany()
                .HasForeignKey(j => j.TriggeredByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<OAuthServer>(e =>
        {
            e.ToTable("OAuthServers");
            e.Property(o => o.Name).HasMaxLength(120).IsRequired();
            e.Property(o => o.Slug).HasMaxLength(100).IsRequired();
            e.HasIndex(o => o.Slug).IsUnique();
            e.Property(o => o.TenantId).HasMaxLength(128);
            e.Property(o => o.ClientId).HasMaxLength(255).IsRequired();
            e.Property(o => o.ClientSecretEncrypted).HasMaxLength(2048).IsRequired();
            e.Property(o => o.DiscoveryUrl).HasMaxLength(512);
            e.Property(o => o.AuthorizationEndpoint).HasMaxLength(512).IsRequired();
            e.Property(o => o.TokenEndpoint).HasMaxLength(512).IsRequired();
            e.Property(o => o.UserInfoEndpoint).HasMaxLength(512);
            e.Property(o => o.Scopes).HasMaxLength(500).IsRequired();
            e.Property(o => o.EmailClaim).HasMaxLength(64).IsRequired();
            e.Property(o => o.NameClaim).HasMaxLength(64).IsRequired();
            e.Property(o => o.SubjectClaim).HasMaxLength(64).IsRequired();
            e.Property(o => o.DefaultRole).HasMaxLength(64).IsRequired();
            e.Property(o => o.AllowedDomains).HasMaxLength(500);
        });
    }
}
