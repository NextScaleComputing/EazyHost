using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EazyHost.UnitTests;

public class OsTemplateProvisioningTests
{
    [Fact]
    public async Task DeployVmAsync_RejectsPlanBelowTemplateMinRequirements()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, _, winTemplate, user) = await SeedWindowsTopologyAsync(db);
        var tinyPlan = new VmPlan
        {
            Name = "KVM Tiny",
            Slug = "kvm-tiny",
            CpuCores = 1,
            MemoryMb = 2048,
            DiskGb = 30,
            IsActive = true
        };
        db.VmPlans.Add(tinyPlan);
        await db.SaveChangesAsync();

        var service = CreateVmService(db);
        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = tinyPlan.Id,
            OsTemplateId = winTemplate.Id,
            Hostname = "win2025-small",
            RootPassword = "StrongPassword123!"
        });

        Assert.False(result.Success);
        Assert.Contains("requires at least", result.Error);
        Assert.Empty(db.VirtualMachines);
    }

    [Fact]
    public async Task DeployVmAsync_RejectsWindowsTemplateWithoutPassword()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, winTemplate, user) = await SeedWindowsTopologyAsync(db);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = winTemplate.Id,
            Hostname = "win2025-nopass",
            RootPassword = ""
        });

        Assert.False(result.Success);
        Assert.Contains("Administrator password", result.Error);
        Assert.Empty(db.VirtualMachines);
    }

    [Fact]
    public async Task DeployVmAsync_WindowsTemplateSucceedsAndStripsSshKey()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _, plan, winTemplate, user) = await SeedWindowsTopologyAsync(db);
        var service = CreateVmService(db);

        var result = await service.DeployVmAsync(user.Id, new VmDeployRequest
        {
            ClusterId = cluster.Id,
            VmPlanId = plan.Id,
            OsTemplateId = winTemplate.Id,
            Hostname = "win2025-prod",
            RootPassword = "StrongPassword123!",
            SshPublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest"
        });

        Assert.True(result.Success);
        Assert.Equal("Administrator", result.Data!.RootUsername);
        Assert.Null(result.Data.SshPublicKey);
        Assert.Single(db.ProvisioningJobs);
    }

    [Fact]
    public void BuildConfigureVmForm_WindowsPreservesVgaAndSkipsSshKeys()
    {
        var form = ProxmoxApiService.BuildConfigureVmForm(
            cpuCores: 4,
            memoryMb: 8192,
            ipCidr: "10.0.0.50/24",
            gateway: "10.0.0.1",
            rootUser: "Administrator",
            rootPassword: "StrongPassword123!",
            sshPublicKey: "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest",
            description: "Windows Server 2025",
            osFamily: OsFamily.Windows);

        Assert.False(form.ContainsKey("vga"));
        Assert.False(form.ContainsKey("sshkeys"));
        Assert.Equal("Administrator", form["ciuser"]);
        Assert.Equal("StrongPassword123!", form["cipassword"]);
        Assert.Equal("ip=10.0.0.50/24,gw=10.0.0.1", form["ipconfig0"]);
    }

    [Fact]
    public void BuildConfigureVmForm_LinuxSetsStandardVgaAndSshKeys()
    {
        var form = ProxmoxApiService.BuildConfigureVmForm(
            cpuCores: 2,
            memoryMb: 4096,
            ipCidr: "10.0.0.51/24",
            gateway: "10.0.0.1",
            rootUser: "ubuntu",
            rootPassword: "Password123!",
            sshPublicKey: "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest",
            description: "Ubuntu 24.04",
            osFamily: OsFamily.Linux);

        Assert.Equal("std", form["vga"]);
        Assert.True(form.ContainsKey("sshkeys"));
        Assert.Equal("ubuntu", form["ciuser"]);
    }

    private static VmService CreateVmService(EazyHostDbContext db) =>
        new(
            db,
            new WalletService(db),
            new IpamService(db),
            new MockProxmoxService(NullLogger<MockProxmoxService>.Instance),
            null!,
            new PassThroughSecretProtector());

    private sealed class PassThroughSecretProtector : EazyHost.Core.Interfaces.ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string Unprotect(string ciphertext) => ciphertext.StartsWith("enc:", StringComparison.Ordinal) ? ciphertext[4..] : string.Empty;
    }

    private static async Task<(ProxmoxCluster Cluster, ProxmoxNode Node, VmPlan Plan, OsTemplate WinTemplate, ApplicationUser User)> SeedWindowsTopologyAsync(EazyHostDbContext db)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid().ToString(), UserName = "admin@eazyhost.local", Email = "admin@eazyhost.local" };
        var cluster = new ProxmoxCluster { Name = "Primary", Slug = "primary", HypervisorType = HypervisorType.Proxmox, IsActive = true };
        var node = new ProxmoxNode { Name = "pve-01", Host = "10.0.0.10", NodeName = "pve01", ProxmoxClusterId = cluster.Id, HypervisorType = HypervisorType.Proxmox, IsActive = true };
        var plan = new VmPlan { Name = "KVM 2", Slug = "kvm-2", CpuCores = 2, MemoryMb = 8192, DiskGb = 100, IsActive = true };
        var winTemplate = new OsTemplate
        {
            Name = "Windows Server 2025",
            Slug = "windows-2025",
            ProxmoxClusterId = cluster.Id,
            ProxmoxTemplateVmId = 9011,
            DefaultUsername = "Administrator",
            IconKey = "windows",
            OsFamily = OsFamily.Windows,
            OsVersion = "2025",
            Edition = "Standard (Desktop Experience)",
            ProvisioningMethod = TemplateProvisioningMethod.CloudbaseInit,
            MinCpuCores = 2,
            MinMemoryMb = 4096,
            MinDiskGb = 50,
            LicenseMonthlyPrice = 15m,
            IsActive = true
        };

        db.Users.Add(user);
        db.ProxmoxClusters.Add(cluster);
        db.ProxmoxNodes.Add(node);
        db.VmPlans.Add(plan);
        db.OsTemplates.Add(winTemplate);
        db.IpAddresses.Add(new IpAddress { Address = "10.0.0.70", Gateway = "10.0.0.1", ProxmoxNodeId = node.Id, ProxmoxClusterId = cluster.Id });
        await db.SaveChangesAsync();

        return (cluster, node, plan, winTemplate, user);
    }
}
