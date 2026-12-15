using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EazyHost.Infrastructure.Data;

public static class DbSeeder
{
    public const string AdminRole = "Admin";
    public const string CustomerRole = "Customer";

    public static async Task SeedAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.MigrateAsync();

        // 1. Seed Roles
        foreach (var role in new[] { AdminRole, CustomerRole })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        // 2. Seed Default Admin User
        const string adminEmail = "admin@eazyhost.local";
        var adminUser = await userManager.FindByEmailAsync(adminEmail);
        if (adminUser == null)
        {
            adminUser = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                FullName = "EazyHost Administrator",
                CreditBalance = 1000m
            };

            var createResult = await userManager.CreateAsync(adminUser, "Admin@12345!");
            if (createResult.Succeeded)
            {
                await userManager.AddToRoleAsync(adminUser, AdminRole);
            }
        }

        // 3. Seed Default VM Plans (Hostinger KVM-style tiers)
        if (!await db.VmPlans.AnyAsync())
        {
            db.VmPlans.AddRange(
                new VmPlan
                {
                    Name = "KVM 1",
                    Slug = "kvm-1",
                    Description = "Ideal for personal projects, lightweight apps, and testing.",
                    CpuCores = 1,
                    MemoryMb = 4096,
                    DiskGb = 50,
                    BandwidthGb = 4000,
                    MonthlyPrice = 5.99m,
                    IsPopular = false,
                    SortOrder = 1
                },
                new VmPlan
                {
                    Name = "KVM 2",
                    Slug = "kvm-2",
                    Description = "Balanced compute and NVMe storage for growing production workloads.",
                    CpuCores = 2,
                    MemoryMb = 8192,
                    DiskGb = 100,
                    BandwidthGb = 8000,
                    MonthlyPrice = 9.99m,
                    IsPopular = true,
                    SortOrder = 2
                },
                new VmPlan
                {
                    Name = "KVM 4",
                    Slug = "kvm-4",
                    Description = "High-performance virtual servers for busy apps and databases.",
                    CpuCores = 4,
                    MemoryMb = 16384,
                    DiskGb = 200,
                    BandwidthGb = 16000,
                    MonthlyPrice = 17.99m,
                    IsPopular = false,
                    SortOrder = 3
                },
                new VmPlan
                {
                    Name = "KVM 8",
                    Slug = "kvm-8",
                    Description = "Maximum dedicated resources for enterprise workloads and clusters.",
                    CpuCores = 8,
                    MemoryMb = 32768,
                    DiskGb = 400,
                    BandwidthGb = 32000,
                    MonthlyPrice = 34.99m,
                    IsPopular = false,
                    SortOrder = 4
                }
            );
            await db.SaveChangesAsync();
        }

        // 3b. Ensure Default Proxmox Cluster (Tenant) exists
        var defaultCluster = await db.ProxmoxClusters.OrderBy(c => c.Id).FirstOrDefaultAsync();
        if (defaultCluster == null)
        {
            defaultCluster = new ProxmoxCluster
            {
                Name = "Primary Cluster",
                Slug = "primary",
                Location = "Default",
                Description = "Default Proxmox VE cluster tenant",
                IsActive = true
            };
            db.ProxmoxClusters.Add(defaultCluster);
            await db.SaveChangesAsync();
        }

        // 4. Seed Default OS Templates (Cloud-Init KVM templates)
        if (!await db.OsTemplates.AnyAsync())
        {
            db.OsTemplates.AddRange(
                new OsTemplate
                {
                    Name = "Ubuntu 24.04 LTS",
                    Slug = "ubuntu-24-04",
                    Description = "Noble Numbat Cloud-Init image",
                    ProxmoxTemplateVmId = 9000,
                    DefaultUsername = "ubuntu",
                    IconKey = "ubuntu",
                    SortOrder = 1
                },
                new OsTemplate
                {
                    Name = "Debian 12 (Bookworm)",
                    Slug = "debian-12",
                    Description = "Stable, lightweight Linux server",
                    ProxmoxTemplateVmId = 9001,
                    DefaultUsername = "debian",
                    IconKey = "debian",
                    SortOrder = 2
                },
                new OsTemplate
                {
                    Name = "AlmaLinux 9",
                    Slug = "almalinux-9",
                    Description = "RHEL-compatible enterprise Linux",
                    ProxmoxTemplateVmId = 9002,
                    DefaultUsername = "almalinux",
                    IconKey = "almalinux",
                    SortOrder = 3
                },
                new OsTemplate
                {
                    Name = "Windows Server 2022",
                    Slug = "windows-2022",
                    Description = "Windows Server with Cloudbase-Init",
                    ProxmoxTemplateVmId = 9010,
                    DefaultUsername = "Administrator",
                    IconKey = "windows",
                    OsFamily = OsFamily.Windows,
                    OsVersion = "2022",
                    Edition = "Standard (Desktop Experience)",
                    ProvisioningMethod = TemplateProvisioningMethod.CloudbaseInit,
                    MinCpuCores = 2,
                    MinMemoryMb = 4096,
                    MinDiskGb = 50,
                    SortOrder = 4
                },
                new OsTemplate
                {
                    Name = "Windows Server 2025",
                    Slug = "windows-2025",
                    Description = "Windows Server 2025 with VirtIO & Cloudbase-Init",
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
                    SortOrder = 5
                }
            );
            await db.SaveChangesAsync();
        }

        // 5. Seed Proxmox Nodes from configuration (appsettings.Development.json / environment)
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var proxmoxOptions = config.GetSection(ProxmoxOptions.SectionName).Get<ProxmoxOptions>() ?? new ProxmoxOptions();

        if (proxmoxOptions.SeedNodes.Any())
        {
            foreach (var seed in proxmoxOptions.SeedNodes)
            {
                var existing = await db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Host == seed.Host);
                if (existing == null)
                {
                    db.ProxmoxNodes.Add(new ProxmoxNode
                    {
                        Name = seed.Name,
                        Host = seed.Host,
                        Port = seed.Port,
                        NodeName = seed.NodeName,
                        Username = seed.Username,
                        Password = seed.Password,
                        ApiTokenId = seed.ApiTokenId,
                        ApiTokenSecret = seed.ApiTokenSecret,
                        StoragePool = seed.StoragePool,
                        BridgeName = seed.BridgeName,
                        VmIdStart = seed.VmIdStart,
                        VmIdEnd = seed.VmIdEnd,
                        IgnoreSslErrors = seed.IgnoreSslErrors,
                        IsActive = true
                    });
                }
                else
                {
                    existing.Name = seed.Name;
                    existing.Port = seed.Port;
                    existing.NodeName = seed.NodeName;
                    existing.Username = seed.Username;
                    existing.Password = seed.Password;
                    existing.ApiTokenId = seed.ApiTokenId;
                    existing.ApiTokenSecret = seed.ApiTokenSecret;
                    existing.StoragePool = seed.StoragePool;
                    existing.BridgeName = seed.BridgeName;
                    existing.IgnoreSslErrors = seed.IgnoreSslErrors;
                    existing.IsActive = true;
                }
            }
            await db.SaveChangesAsync();
        }
        else if (!await db.ProxmoxNodes.AnyAsync())
        {
            var node = new ProxmoxNode
            {
                Name = "Primary Node (PVE-01)",
                Host = "172.18.0.10",
                Port = 8006,
                NodeName = "pve",
                ApiTokenId = "root@pam!eazyhost",
                ApiTokenSecret = "REPLACE_WITH_YOUR_PROXMOX_TOKEN_SECRET",
                StoragePool = "local-lvm",
                BridgeName = "vmbr0",
                VmIdStart = 200,
                VmIdEnd = 999,
                IgnoreSslErrors = true,
                IsActive = true
            };
            db.ProxmoxNodes.Add(node);
            await db.SaveChangesAsync();
        }

        // Attach any unassigned templates/nodes to the default cluster
        var unassignedTemplates = await db.OsTemplates.Where(t => t.ProxmoxClusterId == null).ToListAsync();
        if (unassignedTemplates.Any())
        {
            foreach (var t in unassignedTemplates) t.ProxmoxClusterId = defaultCluster.Id;
            await db.SaveChangesAsync();
        }

        var unassignedNodes = await db.ProxmoxNodes.Where(n => n.ProxmoxClusterId == null).ToListAsync();
        if (unassignedNodes.Any())
        {
            foreach (var n in unassignedNodes) n.ProxmoxClusterId = defaultCluster.Id;
            await db.SaveChangesAsync();
        }

        // 6. Auto-group any existing flat IP addresses into subnet IpGroups
        await BackfillIpGroupsAsync(db);

        // 7. Auto-import existing Proxmox VMs under Admin account on first live startup
        if (!proxmoxOptions.UseMockProxmox && adminUser != null && !await db.VirtualMachines.AnyAsync())
        {
            try
            {
                var vmService = scope.ServiceProvider.GetRequiredService<EazyHost.Core.Interfaces.IVmService>();
                await vmService.ImportExistingVmsFromProxmoxAsync(adminUser.Id);
            }
            catch
            {
                // Proxmox may be temporarily unreachable during startup; Admin can also trigger import manually
            }
        }

        // 8. Seed starter DockerApp Catalog templates
        await DockerAppCatalogSeeder.SeedAsync(db);

        // 9. Seed built-in Linux VM provisioning scripts (Docker & DockerAgent)
        await VmProvisioningScriptSeeder.SeedAsync(db);

        // 10. Seed default Monitoring & Alerting rules
        await SeedDefaultAlertRulesAsync(db);
    }

    private static async Task SeedDefaultAlertRulesAsync(EazyHostDbContext db)
    {
        if (await db.AlertRules.AnyAsync()) return;

        var now = DateTime.UtcNow;
        db.AlertRules.AddRange(
            new AlertRule
            {
                Name = "Node Offline / Unreachable",
                RuleType = AlertRuleType.NodeOffline,
                Severity = AlertSeverity.Critical,
                ThresholdPercent = null,
                HysteresisPercent = 0,
                ConsecutiveFailuresRequired = 2,
                IsEnabled = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new AlertRule
            {
                Name = "High Node CPU Usage",
                RuleType = AlertRuleType.NodeCpuHigh,
                Severity = AlertSeverity.Warning,
                ThresholdPercent = 90.0,
                HysteresisPercent = 5.0,
                ConsecutiveFailuresRequired = 2,
                IsEnabled = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new AlertRule
            {
                Name = "High Node Memory Usage",
                RuleType = AlertRuleType.NodeMemoryHigh,
                Severity = AlertSeverity.Warning,
                ThresholdPercent = 90.0,
                HysteresisPercent = 5.0,
                ConsecutiveFailuresRequired = 2,
                IsEnabled = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new AlertRule
            {
                Name = "High Node Storage Usage",
                RuleType = AlertRuleType.NodeStorageHigh,
                Severity = AlertSeverity.Critical,
                ThresholdPercent = 85.0,
                HysteresisPercent = 5.0,
                ConsecutiveFailuresRequired = 2,
                IsEnabled = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new AlertRule
            {
                Name = "VM Unexpected Stop",
                RuleType = AlertRuleType.VmUnexpectedStop,
                Severity = AlertSeverity.Critical,
                ThresholdPercent = null,
                HysteresisPercent = 0,
                ConsecutiveFailuresRequired = 2,
                IsEnabled = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            }
        );

        await db.SaveChangesAsync();
    }

    private static async Task BackfillIpGroupsAsync(EazyHostDbContext db)
    {
        var ungrouped = await db.IpAddresses.Where(ip => ip.IpGroupId == null).ToListAsync();
        if (!ungrouped.Any()) return;

        var existingGroups = await db.IpGroups.ToListAsync();
        foreach (var ip in ungrouped)
        {
            var cidr = ComputeNetworkCidr(ip.Address, ip.CidrPrefix);
            var group = existingGroups.FirstOrDefault(g =>
                g.NetworkCidr.Equals(cidr, StringComparison.OrdinalIgnoreCase) &&
                g.ProxmoxClusterId == ip.ProxmoxClusterId);

            if (group == null)
            {
                group = new IpGroup
                {
                    Name = $"Subnet {cidr}",
                    NetworkCidr = cidr,
                    CidrPrefix = ip.CidrPrefix,
                    Gateway = ip.Gateway,
                    ProxmoxClusterId = ip.ProxmoxClusterId,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                db.IpGroups.Add(group);
                await db.SaveChangesAsync();
                existingGroups.Add(group);
            }

            ip.IpGroupId = group.Id;
        }

        await db.SaveChangesAsync();
    }

    private static string ComputeNetworkCidr(string ipText, int prefix)
    {
        if (!System.Net.IPAddress.TryParse(ipText, out var parsed)) return $"{ipText}/{prefix}";
        var bytes = parsed.GetAddressBytes();
        if (bytes.Length != 4) return $"{ipText}/{prefix}";

        var p = Math.Clamp(prefix, 0, 32);
        uint mask = p == 0 ? 0u : uint.MaxValue << (32 - p);
        uint addr = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        uint net = addr & mask;
        var netIp = new System.Net.IPAddress(new[]
        {
            (byte)(net >> 24),
            (byte)(net >> 16),
            (byte)(net >> 8),
            (byte)net
        });
        return $"{netIp}/{p}";
    }
}
