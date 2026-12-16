using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EazyHost.UnitTests;

public class TemplateBuilderServiceTests
{
    [Theory]
    [InlineData("windows-server-2025", "windows-server-2025.iso")]
    [InlineData("Windows Server 2025.ISO", "Windows-Server-2025.ISO")]
    [InlineData("../../evil/win2025.iso", "win2025.iso")]
    [InlineData("", "")]
    public void SanitizeIsoFilename_NormalizesAndAppendsExtension(string input, string expected)
    {
        Assert.Equal(expected, TemplateBuilderService.SanitizeIsoFilename(input));
    }

    [Theory]
    [InlineData("win2025-std", OsFamily.Windows, TemplateProvisioningMethod.CloudbaseInit, "Administrator")]
    [InlineData("debian-12-cloud", OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "debian")]
    [InlineData("almalinux-9", OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "almalinux")]
    [InlineData("ubuntu-2404", OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "ubuntu")]
    public void InferOsDefaults_DetectsFamilyAndDefaultUser(
        string name,
        OsFamily expectedFamily,
        TemplateProvisioningMethod expectedMethod,
        string expectedUser)
    {
        var (family, method, user) = TemplateBuilderService.InferOsDefaults(name);
        Assert.Equal(expectedFamily, family);
        Assert.Equal(expectedMethod, method);
        Assert.Equal(expectedUser, user);
    }

    [Fact]
    public async Task StartIsoDownloadAsync_RejectsNonHttpUrlAndAcceptsMicrosoftFwlink()
    {
        await using var db = TestDbFactory.Create();
        var (_, node) = await SeedClusterAndNodeAsync(db);
        var svc = CreateService(db);

        var bad = await svc.StartIsoDownloadAsync(node.Id, "local", "ftp://example.com/win.iso", "win.iso");
        Assert.False(bad.Success);

        var ok = await svc.StartIsoDownloadAsync(
            node.Id,
            "local",
            "https://go.microsoft.com/fwlink/?linkid=2345730&clcid=0x409&culture=en-us&country=us",
            "windows-server-2025");
        Assert.True(ok.Success);
        Assert.Contains("windows-server-2025.iso", ok.Data);
    }

    [Fact]
    public async Task BuilderVmActions_RejectVmIdOutsideTemplateRange()
    {
        await using var db = TestDbFactory.Create();
        var (_, node) = await SeedClusterAndNodeAsync(db);
        var svc = CreateService(db);

        var powerRes = await svc.PowerActionBuilderVmAsync(node.Id, 105, VmPowerAction.Stop);
        var delRes = await svc.DeleteBuilderVmAsync(node.Id, 105);

        Assert.False(powerRes.Success);
        Assert.False(delRes.Success);
        Assert.Contains("9000-9999", powerRes.Error);
    }

    [Fact]
    public async Task FinalizeBuilderVmAsync_RegistersWindowsTemplateAndRejectsDuplicateSlug()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, node) = await SeedClusterAndNodeAsync(db);
        var svc = CreateService(db);

        var first = await svc.FinalizeBuilderVmAsync(new FinalizeBuilderVmRequest
        {
            NodeId = node.Id,
            VmId = 9025,
            Name = "Windows Server 2025 Standard",
            Slug = "windows-server-2025",
            OsFamily = OsFamily.Windows,
            OsVersion = "2025",
            Edition = "Standard",
            ProvisioningMethod = TemplateProvisioningMethod.CloudbaseInit,
            DefaultUsername = "Administrator",
            MinCpuCores = 2,
            MinMemoryMb = 4096,
            MinDiskGb = 50,
            AttachCloudInitDrive = true,
            QueueClusterSync = false
        });

        Assert.True(first.Success);
        Assert.Equal(cluster.Id, first.Data!.ProxmoxClusterId);
        Assert.Equal(9025, first.Data.ProxmoxTemplateVmId);
        Assert.Equal(OsFamily.Windows, first.Data.OsFamily);
        Assert.Equal("windows", first.Data.IconKey);

        var dup = await svc.FinalizeBuilderVmAsync(new FinalizeBuilderVmRequest
        {
            NodeId = node.Id,
            VmId = 9026,
            Name = "Windows Server 2025 Standard",
            Slug = "windows-server-2025",
            OsFamily = OsFamily.Windows,
            QueueClusterSync = false
        });

        Assert.False(dup.Success);
        Assert.Contains("already exists", dup.Error);
    }

    [Fact]
    public async Task ImportProxmoxTemplateAsync_RegistersTemplateInCluster()
    {
        await using var db = TestDbFactory.Create();
        var (cluster, _) = await SeedClusterAndNodeAsync(db);
        var svc = CreateService(db);

        var res = await svc.ImportProxmoxTemplateAsync(new ImportProxmoxTemplateRequest
        {
            ClusterId = cluster.Id,
            VmId = 9015,
            Name = "Windows Server 2025",
            Slug = "win-2025",
            OsFamily = OsFamily.Windows,
            ProvisioningMethod = TemplateProvisioningMethod.CloudbaseInit,
            DefaultUsername = "Administrator",
            MinCpuCores = 2,
            MinMemoryMb = 4096,
            MinDiskGb = 50
        });

        Assert.True(res.Success);
        Assert.Single(db.OsTemplates);
        Assert.Equal(9015, res.Data!.ProxmoxTemplateVmId);
    }

    private static TemplateBuilderService CreateService(EazyHostDbContext db)
    {
        var proxmox = new MockProxmoxService(NullLogger<MockProxmoxService>.Instance);
        var sync = new TemplateSyncService(db, proxmox);
        return new TemplateBuilderService(db, proxmox, sync, NullLogger<TemplateBuilderService>.Instance);
    }

    private static async Task<(ProxmoxCluster Cluster, ProxmoxNode Node)> SeedClusterAndNodeAsync(EazyHostDbContext db)
    {
        var cluster = new ProxmoxCluster
        {
            Name = "Primary Cluster",
            HypervisorType = HypervisorType.Proxmox,
            IsActive = true
        };
        db.ProxmoxClusters.Add(cluster);
        await db.SaveChangesAsync();

        var node = new ProxmoxNode
        {
            ProxmoxClusterId = cluster.Id,
            Name = "Cluster01 - pve-02",
            Host = "172.18.101.2",
            Port = 8006,
            NodeName = "pve-02",
            StoragePool = "MAIN_POOL",
            BridgeName = "vmbr0",
            HypervisorType = HypervisorType.Proxmox,
            IsActive = true
        };
        db.ProxmoxNodes.Add(node);
        await db.SaveChangesAsync();

        return (cluster, node);
    }
}
