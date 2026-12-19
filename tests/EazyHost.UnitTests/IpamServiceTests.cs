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

    [Fact]
    public async Task AssignOrCreateIpAsync_CreatesNewIpMatchingCidrGroupAndReleasesPrevious()
    {
        await using var db = TestDbFactory.Create();
        var cluster = new ProxmoxCluster { Name = "C1", Slug = "c1" };
        var node = new ProxmoxNode { Name = "N1", Host = "10.0.0.10", NodeName = "pve1", ProxmoxClusterId = cluster.Id };
        var group = new IpGroup { Name = "Prod", NetworkCidr = "172.18.5.0/24", CidrPrefix = 24, Gateway = "172.18.5.1", ProxmoxClusterId = cluster.Id };
        var vm = new VirtualMachine { Hostname = "vm-1", ProxmoxNodeId = node.Id, UserId = "u1" };
        var oldIp = new IpAddress { Address = "172.18.5.10", CidrPrefix = 24, Gateway = "172.18.5.1", VirtualMachineId = vm.Id };
        db.AddRange(cluster, node, group, vm, oldIp);
        await db.SaveChangesAsync();

        var service = new IpamService(db);
        var res = await service.AssignOrCreateIpAsync(vm.Id, "172.18.5.99");

        Assert.True(res.Success);
        Assert.Equal("172.18.5.99", res.Data!.Address);
        Assert.Equal(group.Id, res.Data.IpGroupId);
        Assert.Equal("172.18.5.1", res.Data.Gateway);
        Assert.Equal(24, res.Data.CidrPrefix);
        Assert.Equal(vm.Id, res.Data.VirtualMachineId);
        Assert.Null(oldIp.VirtualMachineId);
    }

    [Fact]
    public async Task AssignOrCreateIpAsync_RejectsIpAssignedToAnotherVm()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "N1", Host = "10.0.0.10", NodeName = "pve1" };
        var vm1 = new VirtualMachine { Hostname = "vm-1", ProxmoxNodeId = node.Id, UserId = "u1" };
        var vm2 = new VirtualMachine { Hostname = "vm-2", ProxmoxNodeId = node.Id, UserId = "u1" };
        var ip = new IpAddress { Address = "10.10.0.5", CidrPrefix = 24, Gateway = "10.10.0.1", VirtualMachineId = vm1.Id };
        db.AddRange(node, vm1, vm2, ip);
        await db.SaveChangesAsync();

        var service = new IpamService(db);
        var res = await service.AssignOrCreateIpAsync(vm2.Id, "10.10.0.5");

        Assert.False(res.Success);
    }

    [Fact]
    public async Task AssignOrCreateIpAsync_MovesReservedOrFreeExistingIpToVm()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "N1", Host = "10.0.0.10", NodeName = "pve1" };
        var vm = new VirtualMachine { Hostname = "vm-1", ProxmoxNodeId = node.Id, UserId = "u1" };
        var reservedIp = new IpAddress { Address = "10.20.0.8", CidrPrefix = 24, Gateway = "10.20.0.1", IsReserved = true };
        db.AddRange(node, vm, reservedIp);
        await db.SaveChangesAsync();

        var service = new IpamService(db);
        var res = await service.AssignOrCreateIpAsync(vm.Id, "10.20.0.8");

        Assert.True(res.Success);
        Assert.Equal(vm.Id, res.Data!.VirtualMachineId);
        Assert.False(res.Data.IsReserved);
    }
}
