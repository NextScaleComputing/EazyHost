using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EazyHost.UnitTests;

public class VmServiceTests
{
    [Fact]
    public async Task DeployVmAsync_AllocatesIpAndQueuesProvisioningJob()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, node, plan, template, user) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "App-Server-01",
            RootPassword = "Password123!"
        });

        Assert.True(result.Success);
        Assert.Equal("app-server-01", result.Data!.Hostname);
        Assert.Equal("ubuntu", result.Data.RootUsername);
        Assert.Equal(VmStatus.Pending, result.Data.Status);
        Assert.Single(db.ProvisioningJobs);
        Assert.Equal(result.Data.Id, db.IpAddresses.Single().VirtualMachineId);
    }

    [Fact]
    public async Task DeployVmAsync_AppliesCustomRootUsername()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, template, user) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "custom-user-vm",
            RootUsername = "  devops_admin  ",
            RootPassword = "Password123!"
        });

        Assert.True(result.Success);
        Assert.Equal("devops_admin", result.Data!.RootUsername);
    }

    [Theory]
    [InlineData("123invalid")]
    [InlineData("bad user")]
    [InlineData("root;rm")]
    public async Task DeployVmAsync_RejectsInvalidRootUsername(string badUsername)
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, template, user) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "invalid-user-vm",
            RootUsername = badUsername,
            RootPassword = "Password123!"
        });

        Assert.False(result.Success);
        Assert.Contains("Username must be", result.Error);
        Assert.Empty(db.VirtualMachines);
    }

    [Fact]
    public async Task DeployVmAsync_RejectsHyperVCluster()
    {
        await using var db = TestDbFactory.Create();
        var (_, _, plan, _, user) = await SeedBaseTopologyAsync(db, addFreeIp: false);
        var hvCluster = new ProxmoxCluster { Name = "HyperV-Legacy", Slug = "hyperv-legacy", HypervisorType = HypervisorType.HyperV, IsActive = true };
        var hvNode = new ProxmoxNode { Name = "hv-01", Host = "10.0.0.20", NodeName = "hv01", ProxmoxClusterId = hvCluster.Id, HypervisorType = HypervisorType.HyperV, IsActive = true };
        var hvTemplate = new OsTemplate { Name = "Ubuntu HV", Slug = "ubuntu-hv", ProxmoxClusterId = hvCluster.Id, TemplatePath = @"C:\Templates\ubuntu.vhdx", DefaultUsername = "ubuntu", IsActive = true };
        db.ProxmoxClusters.Add(hvCluster);
        db.ProxmoxNodes.Add(hvNode);
        db.OsTemplates.Add(hvTemplate);
        db.IpAddresses.Add(new IpAddress { Address = "10.0.0.60", Gateway = "10.0.0.1", ProxmoxNodeId = hvNode.Id, ProxmoxClusterId = hvCluster.Id });
        await db.SaveChangesAsync();

        var service = CreateVmService(db);
        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = hvCluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = hvTemplate.Id,
            Hostname = "hv-blocked-vm",
            RootPassword = "Password123!"
        });

        Assert.False(result.Success);
        Assert.Contains("Hyper-V", result.Error);
        Assert.Empty(db.VirtualMachines);
    }

    [Fact]
    public async Task DeployVmAsync_AllocatesSpecificIpAddressAndStoresNotes()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, node, plan, template, user) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var group = new IpGroup { Name = "LAN-24", NetworkCidr = "10.0.0.0/24", Gateway = "10.0.0.1", ProxmoxClusterId = cluster.Id, IsActive = true };
        var ip1 = new IpAddress { Address = "10.0.0.51", Gateway = "10.0.0.1", IpGroupId = group.Id, ProxmoxClusterId = cluster.Id };
        var ip2 = new IpAddress { Address = "10.0.0.52", Gateway = "10.0.0.1", IpGroupId = group.Id, ProxmoxClusterId = cluster.Id };
        db.IpGroups.Add(group);
        db.IpAddresses.AddRange(ip1, ip2);
        await db.SaveChangesAsync();

        var service = CreateVmService(db);
        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            ProxmoxNodeId = node.Id,
            IpGroupId = group.Id,
            IpAddressId = ip2.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "pinned-ip-vm",
            Notes = "Production web tier",
            RootPassword = "Password123!"
        });

        Assert.True(result.Success);
        Assert.Equal(result.Data!.Id, ip2.VirtualMachineId);
        Assert.Null(ip1.VirtualMachineId);
        var job = db.ProvisioningJobs.Single();
        Assert.Contains("Production web tier", job.PayloadJson);
    }

    [Fact]
    public async Task DeployVmAsync_FailsWhenNoFreeIpAvailable()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, template, user) = await SeedBaseTopologyAsync(db, addFreeIp: false);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "no-ip-vm",
            RootPassword = "Password123!"
        });

        Assert.False(result.Success);
        Assert.Contains("No available IP", result.Error);
        Assert.Empty(db.VirtualMachines);
    }

    [Fact]
    public async Task RebuildVmAsync_EnforcesSharePermissions()
    {
        await using var db = TestDbFactory.Create();
        var (_, node, plan, template, owner) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var viewer = new ApplicationUser { Id = "viewer-1", UserName = "viewer@test.local", Email = "viewer@test.local", FullName = "Viewer" };
        var coAdmin = new ApplicationUser { Id = "coadmin-1", UserName = "coadmin@test.local", Email = "coadmin@test.local", FullName = "CoAdmin" };
        db.Users.AddRange(viewer, coAdmin);

        var vm = new VirtualMachine
        {
            UserId = owner.Id,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "shared-vm",
            Status = VmStatus.Running
        };
        db.VirtualMachines.Add(vm);
        db.VirtualMachineShares.AddRange(
            new VirtualMachineShare { VirtualMachineId = vm.Id, SharedWithUserId = viewer.Id, Permission = VmSharePermission.Viewer },
            new VirtualMachineShare { VirtualMachineId = vm.Id, SharedWithUserId = coAdmin.Id, Permission = VmSharePermission.CoAdmin }
        );
        await db.SaveChangesAsync();

        var service = CreateVmService(db);
        var req = new VmRebuildRequest { OsTemplateId = template.Id, RootUsername = "sysadmin", RootPassword = "NewPassword1!" };

        var viewerRes = await service.RebuildVmAsync(viewer.Id, vm.Id, req);
        var coAdminRes = await service.RebuildVmAsync(coAdmin.Id, vm.Id, req);

        Assert.False(viewerRes.Success);
        Assert.True(coAdminRes.Success);
        Assert.Equal(VmStatus.Rebuilding, vm.Status);
        Assert.Equal("sysadmin", vm.RootUsername);
    }

    [Fact]
    public async Task InitialPasswordSecret_StoredOnDeploy_EnforcesPermissions_AndCanBeRemoved()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, template, owner) = await SeedBaseTopologyAsync(db, addFreeIp: true);
        var viewer = new ApplicationUser { Id = "viewer-sec", UserName = "viewer-sec@test.local", Email = "viewer-sec@test.local", FullName = "Viewer" };
        var coAdmin = new ApplicationUser { Id = "coadmin-sec", UserName = "coadmin-sec@test.local", Email = "coadmin-sec@test.local", FullName = "CoAdmin" };
        db.Users.AddRange(viewer, coAdmin);
        await db.SaveChangesAsync();

        var service = CreateVmService(db);
        var deploy = await service.DeployVmAsync(owner.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "secret-test-vm",
            RootPassword = "InitialSecret#2026"
        });

        Assert.True(deploy.Success);
        var vm = deploy.Data!;
        Assert.False(string.IsNullOrWhiteSpace(vm.EncryptedInitialPassword));
        Assert.NotEqual("InitialSecret#2026", vm.EncryptedInitialPassword);

        db.VirtualMachineShares.AddRange(
            new VirtualMachineShare { VirtualMachineId = vm.Id, SharedWithUserId = viewer.Id, Permission = VmSharePermission.Viewer },
            new VirtualMachineShare { VirtualMachineId = vm.Id, SharedWithUserId = coAdmin.Id, Permission = VmSharePermission.CoAdmin }
        );
        await db.SaveChangesAsync();

        var viewerReveal = await service.RevealInitialPasswordAsync(viewer.Id, vm.Id);
        var ownerReveal = await service.RevealInitialPasswordAsync(owner.Id, vm.Id);
        var coAdminReveal = await service.RevealInitialPasswordAsync(coAdmin.Id, vm.Id);

        Assert.False(viewerReveal.Success);
        Assert.True(ownerReveal.Success);
        Assert.Equal("InitialSecret#2026", ownerReveal.Data);
        Assert.True(coAdminReveal.Success);
        Assert.Equal("InitialSecret#2026", coAdminReveal.Data);

        var viewerRemove = await service.RemoveInitialPasswordAsync(viewer.Id, vm.Id);
        Assert.False(viewerRemove.Success);

        var ownerRemove = await service.RemoveInitialPasswordAsync(owner.Id, vm.Id);
        Assert.True(ownerRemove.Success);
        Assert.Null(vm.EncryptedInitialPassword);
        Assert.NotNull(vm.InitialPasswordClearedAt);
        Assert.Equal("ubuntu", vm.RootUsername);

        var afterRemoveReveal = await service.RevealInitialPasswordAsync(owner.Id, vm.Id);
        Assert.False(afterRemoveReveal.Success);
    }

    private static VmService CreateVmService(EazyHost.Infrastructure.Data.EazyHostDbContext db) =>
        new(
            db,
            new WalletService(db),
            new IpamService(db),
            new MockProxmoxService(NullLogger<MockProxmoxService>.Instance),
            new StubHyperVService(),
            new StubSecretProtector());

    private sealed class StubSecretProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string Unprotect(string ciphertext) => ciphertext.StartsWith("enc:", StringComparison.Ordinal) ? ciphertext[4..] : string.Empty;
    }

    private static async Task<(ProxmoxCluster Cluster, ProxmoxNode Node, VmPlan Plan, OsTemplate Template, ApplicationUser User)>
        SeedBaseTopologyAsync(EazyHost.Infrastructure.Data.EazyHostDbContext db, bool addFreeIp)
    {
        var user = new ApplicationUser { Id = "owner-1", UserName = "owner@test.local", Email = "owner@test.local", FullName = "Owner" };
        var cluster = new ProxmoxCluster { Name = "Primary", Slug = "primary", HypervisorType = HypervisorType.Proxmox, IsActive = true };
        var node = new ProxmoxNode { Name = "pve-01", Host = "10.0.0.10", NodeName = "pve01", ProxmoxClusterId = cluster.Id, HypervisorType = HypervisorType.Proxmox, IsActive = true };
        var plan = new VmPlan { Name = "Small", Slug = "small", CpuCores = 2, MemoryMb = 2048, DiskGb = 40, IsActive = true };
        var template = new OsTemplate { Name = "Ubuntu 24.04", Slug = "ubuntu-2404", ProxmoxClusterId = cluster.Id, ProxmoxTemplateVmId = 9000, DefaultUsername = "ubuntu", IsActive = true };

        db.Users.Add(user);
        db.ProxmoxClusters.Add(cluster);
        db.ProxmoxNodes.Add(node);
        db.VmPlans.Add(plan);
        db.OsTemplates.Add(template);

        if (addFreeIp)
            db.IpAddresses.Add(new IpAddress { Address = "10.0.0.50", Gateway = "10.0.0.1", ProxmoxNodeId = node.Id, ProxmoxClusterId = cluster.Id });

        await db.SaveChangesAsync();
        return (cluster, node, plan, template, user);
    }

    private sealed class StubHyperVService : IHyperVService
    {
        public Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new ProxmoxNodeStatus { IsOnline = true });
        public Task<HyperVProvisionResponse> ProvisionVmAsync(ProxmoxNode node, HyperVProvisionRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task PowerActionAsync(ProxmoxNode node, string externalVmId, VmPowerAction action, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteVmAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default) => Task.FromResult(new ProxmoxVmStats());
        public Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxClusterVmInfo>());
        public Task<HyperVVmInspection> InspectVmAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<HyperVExportSessionResponse> CreateExportSessionAsync(ProxmoxNode node, string externalVmId, HyperVExportSessionRequest request, CancellationToken ct = default) => throw new NotImplementedException();
        public Task CloseExportSessionAsync(ProxmoxNode node, string sessionId, CancellationToken ct = default) => Task.CompletedTask;
        public string BuildExportDiskUrl(ProxmoxNode node, string token) => $"http://localhost/{token}";
    }
}
