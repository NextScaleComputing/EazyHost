using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Services;
using Xunit;

namespace EazyHost.UnitTests;

public class IpamServiceTests
{
    [Fact]
    public async Task BulkAddIpRangeAsync_ImportsRangeAndSkipsDuplicates()
    {
        await using var db = TestDbFactory.Create();
        var group = new IpGroup { Name = "LAN", NetworkCidr = "10.0.1.0/24", CidrPrefix = 24, Gateway = "10.0.1.1" };
        db.IpGroups.Add(group);
        await db.SaveChangesAsync();

        var service = new IpamService(db);

        var firstCount = await service.BulkAddIpRangeAsync(null, "10.0.1.10", "10.0.1.12", 24, "10.0.1.1", ipGroupId: group.Id);
        var secondCount = await service.BulkAddIpRangeAsync(null, "10.0.1.11", "10.0.1.13", 24, "10.0.1.1", ipGroupId: group.Id);

        Assert.Equal(3, firstCount);
        Assert.Equal(1, secondCount);
        Assert.Equal(4, db.IpAddresses.Count());
    }

    [Fact]
    public async Task BulkAddIpRangeAsync_RejectsInvalidOrOversizedRange()
    {
        await using var db = TestDbFactory.Create();
        var service = new IpamService(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.BulkAddIpRangeAsync(null, "10.0.1.20", "10.0.1.10", 24, "10.0.1.1"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.BulkAddIpRangeAsync(null, "10.0.0.1", "10.0.5.1", 24, "10.0.0.1"));
    }

    [Fact]
    public async Task AllocateIpAsync_PrioritizesNodeThenClusterThenGlobal_AndSkipsReserved()
    {
        await using var db = TestDbFactory.Create();
        var cluster = new ProxmoxCluster { Name = "Cluster A", Slug = "cluster-a" };
        var node = new ProxmoxNode { Name = "Node 1", Host = "10.0.0.10", NodeName = "pve1", ProxmoxClusterId = cluster.Id };
        db.ProxmoxClusters.Add(cluster);
        db.ProxmoxNodes.Add(node);
        db.IpAddresses.AddRange(
            new IpAddress { Address = "10.0.0.100", Gateway = "10.0.0.1", ProxmoxNodeId = node.Id, IsReserved = true },
            new IpAddress { Address = "10.0.0.101", Gateway = "10.0.0.1", ProxmoxClusterId = cluster.Id },
            new IpAddress { Address = "10.0.0.102", Gateway = "10.0.0.1" }
        );
        await db.SaveChangesAsync();

        var service = new IpamService(db);
        var vm1 = Guid.NewGuid();
        var vm2 = Guid.NewGuid();

        var first = await service.AllocateIpAsync(node.Id, vm1);
        var second = await service.AllocateIpAsync(node.Id, vm2);
        var third = await service.AllocateIpAsync(node.Id, Guid.NewGuid());

        Assert.Equal("10.0.0.101", first?.Address);
        Assert.Equal("10.0.0.102", second?.Address);
        Assert.Null(third);
    }

    [Fact]
    public async Task ToggleReserveAsync_FailsWhenAssignedToVm()
    {
        await using var db = TestDbFactory.Create();
        var ip = new IpAddress { Address = "10.0.2.5", Gateway = "10.0.2.1", VirtualMachineId = Guid.NewGuid() };
        db.IpAddresses.Add(ip);
        await db.SaveChangesAsync();

        var service = new IpamService(db);
        var res = await service.ToggleReserveAsync(ip.Id);

        Assert.False(res.Success);
    }

    [Fact]
    public async Task AddSingleIpAsync_ValidatesFormatAndDuplicates()
    {
        await using var db = TestDbFactory.Create();
        var group = new IpGroup { Name = "DMZ", NetworkCidr = "192.168.50.0/24", CidrPrefix = 24, Gateway = "192.168.50.1" };
        db.IpGroups.Add(group);
        await db.SaveChangesAsync();

        var service = new IpamService(db);

        var bad = await service.AddSingleIpAsync(group.Id, "not-an-ip");
        var ok = await service.AddSingleIpAsync(group.Id, "192.168.50.10", isReserved: true, notes: "gateway vip");
        var dup = await service.AddSingleIpAsync(group.Id, "192.168.50.10");

        Assert.False(bad.Success);
        Assert.True(ok.Success);
        Assert.True(ok.Data!.IsReserved);
        Assert.False(dup.Success);
    }
}
