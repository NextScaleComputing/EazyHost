using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public class ProxmoxApiService : IProxmoxService
{
    private readonly ILogger<ProxmoxApiService> _logger;
    private static readonly ConcurrentDictionary<string, (string Ticket, string CsrfToken, DateTime ExpiresAt)> TicketCache = new();

    public ProxmoxApiService(ILogger<ProxmoxApiService> logger)
    {
        _logger = logger;
    }

    private async Task<HttpClient> CreateClientAsync(ProxmoxNode node, CancellationToken ct)
    {
        var handler = new HttpClientHandler { UseCookies = false };
        if (node.IgnoreSslErrors)
        {
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://{node.Host}:{node.Port}/api2/json/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        if (!string.IsNullOrWhiteSpace(node.ApiTokenId) && !string.IsNullOrWhiteSpace(node.ApiTokenSecret))
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("PVEAPIToken", $"{node.ApiTokenId}={node.ApiTokenSecret}");
            return client;
        }

        if (!string.IsNullOrWhiteSpace(node.Username) && !string.IsNullOrWhiteSpace(node.Password))
        {
            var (ticket, csrf) = await GetOrRefreshTicketAsync(client, node, ct);
            client.DefaultRequestHeaders.Add("Cookie", $"PVEAuthCookie={ticket}");
            client.DefaultRequestHeaders.Add("CSRFPreventionToken", csrf);
            return client;
        }

        throw new InvalidOperationException($"Proxmox node '{node.Name}' has neither API token nor Username/Password configured.");
    }

    private static async Task<(string Ticket, string CsrfToken)> GetOrRefreshTicketAsync(HttpClient client, ProxmoxNode node, CancellationToken ct)
    {
        var cacheKey = $"{node.Host}:{node.Port}:{node.Username}";
        if (TicketCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > DateTime.UtcNow)
        {
            return (cached.Ticket, cached.CsrfToken);
        }

        var username = node.Username!.Contains('@') ? node.Username : $"{node.Username}@pam";
        var form = new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = node.Password!
        };

        var resp = await client.PostAsync("access/ticket", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox login failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");
        var ticket = data.GetProperty("ticket").GetString()!;
        var csrf = data.GetProperty("CSRFPreventionToken").GetString()!;

        TicketCache[cacheKey] = (ticket, csrf, DateTime.UtcNow.AddMinutes(90));
        return (ticket, csrf);
    }

    public async Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        try
        {
            using var client = await CreateClientAsync(node, ct);
            var versionResp = await client.GetAsync("version", ct);
            if (!versionResp.IsSuccessStatusCode)
            {
                return new ProxmoxNodeStatus
                {
                    IsOnline = false,
                    ErrorMessage = $"HTTP {(int)versionResp.StatusCode}: {versionResp.ReasonPhrase}"
                };
            }

            var versionJson = JsonDocument.Parse(await versionResp.Content.ReadAsStringAsync(ct));
            var version = versionJson.RootElement.GetProperty("data").GetProperty("version").GetString();

            var statusResp = await client.GetAsync($"nodes/{node.NodeName}/status", ct);
            statusResp.EnsureSuccessStatusCode();
            var statusJson = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync(ct));
            var data = statusJson.RootElement.GetProperty("data");

            var cpu = data.TryGetProperty("cpu", out var cpuProp) ? cpuProp.GetDouble() * 100.0 : 0;
            var cpuCores = data.TryGetProperty("cpuinfo", out var ci) && ci.TryGetProperty("cpus", out var c) ? c.GetInt32() : 0;
            var cpuModel = data.TryGetProperty("cpuinfo", out var ci2) && ci2.TryGetProperty("model", out var m) ? m.GetString() : null;
            var memUsed = data.TryGetProperty("memory", out var memProp) && memProp.TryGetProperty("used", out var mu) ? mu.GetInt64() : 0;
            var memTotal = data.TryGetProperty("memory", out var memProp2) && memProp2.TryGetProperty("total", out var mt) ? mt.GetInt64() : 0;
            var rootUsed = data.TryGetProperty("rootfs", out var rf1) && rf1.TryGetProperty("used", out var ru) ? ru.GetInt64() : 0;
            var rootTotal = data.TryGetProperty("rootfs", out var rf2) && rf2.TryGetProperty("total", out var rt) ? rt.GetInt64() : 0;
            var uptime = data.TryGetProperty("uptime", out var upProp) ? upProp.GetInt64() : 0;
            var kernel = data.TryGetProperty("kversion", out var kv) ? kv.GetString() : null;

            var storages = new List<ProxmoxStorageInfo>();
            try
            {
                var stResp = await client.GetAsync($"nodes/{node.NodeName}/storage", ct);
                if (stResp.IsSuccessStatusCode)
                {
                    var stJson = JsonDocument.Parse(await stResp.Content.ReadAsStringAsync(ct));
                    foreach (var s in stJson.RootElement.GetProperty("data").EnumerateArray())
                    {
                        storages.Add(new ProxmoxStorageInfo
                        {
                            Storage = s.TryGetProperty("storage", out var sn) ? sn.GetString() ?? "" : "",
                            Type = s.TryGetProperty("type", out var st) ? st.GetString() ?? "" : "",
                            Content = s.TryGetProperty("content", out var sc) ? sc.GetString() ?? "" : "",
                            UsedBytes = s.TryGetProperty("used", out var su) ? su.GetInt64() : 0,
                            TotalBytes = s.TryGetProperty("total", out var stot) ? stot.GetInt64() : 0,
                            AvailBytes = s.TryGetProperty("avail", out var sa) ? sa.GetInt64() : 0,
                            Active = s.TryGetProperty("active", out var sact) && sact.GetInt32() == 1
                        });
                    }
                }
            }
            catch
            {
                // Non-fatal if storage list fails
            }

            var physicalDisks = await FetchPhysicalDisksAsync(client, node.NodeName, ct);

            return new ProxmoxNodeStatus
            {
                IsOnline = true,
                Version = version,
                CpuUsagePercent = Math.Round(cpu, 1),
                CpuCores = cpuCores,
                CpuModel = cpuModel,
                MemoryUsedBytes = memUsed,
                MemoryTotalBytes = memTotal,
                RootFsUsedBytes = rootUsed,
                RootFsTotalBytes = rootTotal,
                UptimeSeconds = uptime,
                KernelVersion = kernel,
                Storages = storages,
                PhysicalDisks = physicalDisks
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to Proxmox node {Host}:{Port}", node.Host, node.Port);
            return new ProxmoxNodeStatus
            {
                IsOnline = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<int> GetNextAvailableVmIdAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync("cluster/nextid", ct);
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var idStr = doc.RootElement.GetProperty("data").GetString();
        return int.Parse(idStr!);
    }

    public async Task<int> GetNextAvailableTemplateVmIdAsync(ProxmoxNode node, int rangeStart = 9000, int rangeEnd = 9999, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var usedIds = new HashSet<int>();
        var resp = await client.GetAsync("cluster/resources?type=vm", ct);
        if (resp.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                if (item.TryGetProperty("vmid", out var idEl) && idEl.TryGetInt32(out var vmid))
                    usedIds.Add(vmid);
            }
        }

        for (var id = rangeStart; id <= rangeEnd; id++)
        {
            if (!usedIds.Contains(id)) return id;
        }

        return await GetNextAvailableVmIdAsync(node, ct);
    }

    public async Task<string?> FindVmNodeAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        try
        {
            var resp = await client.GetAsync("cluster/resources?type=vm", ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                if (item.TryGetProperty("vmid", out var idEl) && idEl.TryGetInt32(out var id) && id == vmId
                    && item.TryGetProperty("node", out var nodeEl) && !string.IsNullOrWhiteSpace(nodeEl.GetString()))
                {
                    return nodeEl.GetString()!;
                }
            }
        }
        catch { }
        return null;
    }

    public async Task<string> CloneTemplateAsync(ProxmoxNode node, int templateVmId, int newVmId, string name, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var sourceNode = await FindTemplateNodeAsync(client, templateVmId, node.NodeName, ct);
        var form = new Dictionary<string, string>
        {
            ["newid"] = newVmId.ToString(),
            ["name"] = name,
            ["full"] = "1",
            ["storage"] = node.StoragePool
        };
        if (!sourceNode.Equals(node.NodeName, StringComparison.OrdinalIgnoreCase))
            form["target"] = node.NodeName;

        var resp = await client.PostAsync($"nodes/{sourceNode}/qemu/{templateVmId}/clone", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox clone failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString()!;
    }

    public async Task<string> CloneTemplateOnNodeAsync(ProxmoxNode node, string sourceNodeName, int templateVmId, int newVmId, string name, string? storage = null, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["newid"] = newVmId.ToString(),
            ["name"] = name,
            ["full"] = "1"
        };
        if (!string.IsNullOrWhiteSpace(storage))
            form["storage"] = storage;

        var resp = await client.PostAsync($"nodes/{sourceNodeName}/qemu/{templateVmId}/clone", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox local clone on '{sourceNodeName}' failed ({resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString()!;
    }

    public async Task<string> MigrateVmAsync(ProxmoxNode node, string sourceNodeName, int vmId, string targetNodeName, bool online, string? targetStorage = null, bool withLocalDisks = true, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["target"] = targetNodeName,
            ["online"] = online ? "1" : "0",
            ["with-local-disks"] = withLocalDisks ? "1" : "0"
        };
        if (!string.IsNullOrWhiteSpace(targetStorage))
            form["targetstorage"] = targetStorage;

        var resp = await client.PostAsync($"nodes/{sourceNodeName}/qemu/{vmId}/migrate", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox migrate VM {vmId} ({sourceNodeName} -> {targetNodeName}) failed ({resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString()!;
    }

    public async Task ConvertToTemplateAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.PostAsync($"nodes/{nodeName}/qemu/{vmId}/template", null, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox convert VM {vmId} to template on '{nodeName}' failed ({resp.StatusCode}): {body}");
    }

    public async Task<string> DeleteVmOnNodeAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.DeleteAsync($"nodes/{nodeName}/qemu/{vmId}?purge=1&destroy-unreferenced-disks=1", ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound ||
                body.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
                body.Contains("no such VM", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            throw new InvalidOperationException($"Proxmox delete VM {vmId} on '{nodeName}' failed ({resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString() ?? string.Empty;
    }

    public async Task ConfigureVmAsync(ProxmoxNode node, int vmId, int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, string? description = null, OsFamily osFamily = OsFamily.Linux, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = BuildConfigureVmForm(cpuCores, memoryMb, ipCidr, gateway, rootUser, rootPassword, sshPublicKey, description, osFamily);

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/config", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox config failed ({resp.StatusCode}): {body}");
    }

    public static Dictionary<string, string> BuildConfigureVmForm(int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, string? description = null, OsFamily osFamily = OsFamily.Linux)
    {
        var ipCfg = string.IsNullOrWhiteSpace(gateway) ? $"ip={ipCidr}" : $"ip={ipCidr},gw={gateway}";
        var isWindows = osFamily == OsFamily.Windows;
        var form = new Dictionary<string, string>
        {
            ["sockets"] = "1",
            ["cores"] = cpuCores.ToString(),
            ["memory"] = memoryMb.ToString(),
            ["balloon"] = "0",
            ["ipconfig0"] = ipCfg,
            ["ciuser"] = rootUser
        };

        // Preserve template's configured VGA/display adapter (e.g. VirtIO/QXL/std) for Windows templates.
        if (!isWindows)
            form["vga"] = "std";

        if (!string.IsNullOrWhiteSpace(rootPassword))
            form["cipassword"] = rootPassword;

        // Windows + Cloudbase-Init uses password/RDP by default; skip Proxmox sshkeys injection.
        if (!isWindows && !string.IsNullOrWhiteSpace(sshPublicKey))
            form["sshkeys"] = Uri.EscapeDataString(sshPublicKey.Trim());

        if (!string.IsNullOrWhiteSpace(description))
            form["description"] = description.Trim();

        return form;
    }

    public async Task ResizeDiskAsync(ProxmoxNode node, int vmId, string diskName, int sizeGb, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var (resolvedDisk, currentGb) = await DetectBootDiskAsync(client, node.NodeName, vmId, diskName, ct);
        if (currentGb > 0 && sizeGb <= currentGb)
        {
            _logger.LogInformation("Skipping disk resize for VM {VmId} ({Disk}): target {Target}G <= current {Current}G", vmId, resolvedDisk, sizeGb, currentGb);
            return;
        }

        var form = new Dictionary<string, string>
        {
            ["disk"] = resolvedDisk,
            ["size"] = $"{sizeGb}G"
        };

        var resp = await client.PutAsync($"nodes/{node.NodeName}/qemu/{vmId}/resize", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox disk resize failed ({resp.StatusCode}): {body}");
    }

    private static async Task<string> FindTemplateNodeAsync(HttpClient client, int templateVmId, string fallbackNode, CancellationToken ct)
    {
        try
        {
            var resp = await client.GetAsync("cluster/resources?type=vm", ct);
            if (!resp.IsSuccessStatusCode) return fallbackNode;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                if (item.TryGetProperty("vmid", out var idEl) && idEl.GetInt32() == templateVmId
                    && item.TryGetProperty("node", out var nodeEl) && !string.IsNullOrWhiteSpace(nodeEl.GetString()))
                {
                    return nodeEl.GetString()!;
                }
            }
        }
        catch { }
        return fallbackNode;
    }

    private static async Task<(string DiskName, int CurrentGb)> DetectBootDiskAsync(HttpClient client, string nodeName, int vmId, string preferredDisk, CancellationToken ct)
    {
        try
        {
            var resp = await client.GetAsync($"nodes/{nodeName}/qemu/{vmId}/config", ct);
            if (!resp.IsSuccessStatusCode) return (preferredDisk, 0);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var data = doc.RootElement.GetProperty("data");
            string[] candidates = { preferredDisk, "scsi0", "virtio0", "sata0", "ide0" };
            foreach (var key in candidates.Distinct())
            {
                if (!data.TryGetProperty(key, out var valEl)) continue;
                var val = valEl.GetString() ?? "";
                if (val.Contains("media=cdrom", StringComparison.OrdinalIgnoreCase)) continue;
                return (key, ParseDiskSizeGb(val));
            }
        }
        catch { }
        return (preferredDisk, 0);
    }

    private static int ParseDiskSizeGb(string diskConfig)
    {
        var m = System.Text.RegularExpressions.Regex.Match(diskConfig, @"size=(\d+(?:\.\d+)?)([KMGTP])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var num)) return 0;
        return m.Groups[2].Value.ToUpperInvariant() switch
        {
            "T" => (int)Math.Ceiling(num * 1024),
            "G" => (int)Math.Ceiling(num),
            "M" => (int)Math.Ceiling(num / 1024.0),
            _ => 0
        };
    }

    public async Task<string> PowerActionAsync(ProxmoxNode node, int vmId, VmPowerAction action, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        if (action == VmPowerAction.Start)
            await VerifyCicustomSnippetsAsync(client, node.NodeName, vmId, ct);

        var endpoint = action switch
        {
            VmPowerAction.Start => "start",
            VmPowerAction.Stop => "stop",
            VmPowerAction.Shutdown => "shutdown",
            VmPowerAction.Reboot => "reboot",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/status/{endpoint}", null, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox power action '{endpoint}' failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString() ?? string.Empty;
    }

    private async Task VerifyCicustomSnippetsAsync(HttpClient client, string nodeName, int vmId, CancellationToken ct)
    {
        var cicustom = await GetVmCicustomAsync(client, nodeName, vmId, ct);
        if (string.IsNullOrWhiteSpace(cicustom)) return;

        foreach (var group in ParseCicustomVolumes(cicustom).GroupBy(v => v.Storage, StringComparer.OrdinalIgnoreCase))
        {
            var available = await GetStorageSnippetVolidsAsync(client, nodeName, group.Key, ct);
            if (available is null) continue;

            var missing = group.Select(v => v.VolId).FirstOrDefault(vol => !available.Contains(vol));
            if (missing is null) continue;

            _logger.LogWarning("VM {VmId} on {Node} references missing cicustom snippet '{VolId}'.", vmId, nodeName, missing);
            throw new InvalidOperationException(
                $"Cannot start VM {vmId} on node '{nodeName}': Cloud-Init snippet '{missing}' does not exist on storage '{group.Key}'. " +
                $"Copy the snippet file to '{nodeName}' (e.g. /var/lib/vz/snippets/) and ensure 'snippets' content is enabled on '{group.Key}', " +
                $"or remove cicustom with 'qm set {vmId} --delete cicustom'.");
        }
    }

    private static async Task<string?> GetVmCicustomAsync(HttpClient client, string nodeName, int vmId, CancellationToken ct)
    {
        try
        {
            var resp = await client.GetAsync($"nodes/{nodeName}/qemu/{vmId}/config", ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.GetProperty("data").TryGetProperty("cicustom", out var el) ? el.GetString() : null;
        }
        catch { return null; }
    }

    private static IEnumerable<(string Storage, string VolId)> ParseCicustomVolumes(string cicustom)
    {
        foreach (var part in cicustom.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            var volId = eq >= 0 ? part[(eq + 1)..].Trim() : part.Trim();
            var colon = volId.IndexOf(':');
            if (colon <= 0) continue;
            yield return (volId[..colon].Trim(), volId);
        }
    }

    private async Task<HashSet<string>?> GetStorageSnippetVolidsAsync(HttpClient client, string nodeName, string storage, CancellationToken ct)
    {
        try
        {
            var resp = await client.GetAsync($"nodes/{nodeName}/storage/{Uri.EscapeDataString(storage)}/content?content=snippets", ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogDebug("Skipping cicustom snippet pre-check on {Node}/{Storage} (HTTP {Status}).", nodeName, storage, resp.StatusCode);
                return null;
            }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var volids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
                if (item.TryGetProperty("volid", out var v) && !string.IsNullOrWhiteSpace(v.GetString()))
                    volids.Add(v.GetString()!);
            return volids;
        }
        catch { return null; }
    }

    public async Task<string> DeleteVmAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.DeleteAsync($"nodes/{node.NodeName}/qemu/{vmId}?purge=1&destroy-unreferenced-disks=1", ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound ||
                body.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
                body.Contains("no such VM", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Proxmox VM {VmId} on {Node} already absent during delete; continuing cleanup.", vmId, node.NodeName);
                return string.Empty;
            }
            throw new InvalidOperationException($"Proxmox delete VM failed ({resp.StatusCode}): {body}");
        }

        var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString() ?? string.Empty;
    }

    public async Task WaitForTaskAsync(ProxmoxNode node, string upid, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(upid)) return;

        using var client = await CreateClientAsync(node, ct);
        var taskNode = ParseTaskNodeFromUpid(upid, node.NodeName);
        var encodedUpid = Uri.EscapeDataString(upid);

        for (var i = 0; i < 450; i++)
        {
            ct.ThrowIfCancellationRequested();
            var resp = await client.GetAsync($"nodes/{taskNode}/tasks/{encodedUpid}/status", ct);
            resp.EnsureSuccessStatusCode();
            var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var data = doc.RootElement.GetProperty("data");

            var status = data.GetProperty("status").GetString();
            if (status == "stopped")
            {
                var exitStatus = data.TryGetProperty("exitstatus", out var es) ? es.GetString() : "OK";
                if (exitStatus != "OK")
                    throw new InvalidOperationException($"Proxmox task {upid} failed with exitstatus: {exitStatus}");
                return;
            }

            await Task.Delay(2000, ct);
        }

        throw new TimeoutException($"Timed out waiting for Proxmox task {upid}");
    }

    private static string ParseTaskNodeFromUpid(string upid, string fallbackNode)
    {
        var parts = upid.Split(':');
        if (parts.Length >= 2 && parts[0].Equals("UPID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(parts[1]))
            return parts[1];
        return fallbackNode;
    }

    public async Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync($"nodes/{node.NodeName}/qemu/{vmId}/status/current", ct);
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var data = doc.RootElement.GetProperty("data");

        return new ProxmoxVmStats
        {
            Status = data.TryGetProperty("status", out var st) ? st.GetString() ?? "unknown" : "unknown",
            CpuUsagePercent = data.TryGetProperty("cpu", out var cpu) ? Math.Round(cpu.GetDouble() * 100.0, 1) : 0,
            MemoryUsedBytes = data.TryGetProperty("mem", out var mem) ? mem.GetInt64() : 0,
            MemoryMaxBytes = data.TryGetProperty("maxmem", out var maxmem) ? maxmem.GetInt64() : 0,
            DiskUsedBytes = data.TryGetProperty("disk", out var disk) ? disk.GetInt64() : 0,
            DiskMaxBytes = data.TryGetProperty("maxdisk", out var maxdisk) ? maxdisk.GetInt64() : 0,
            NetInBytes = data.TryGetProperty("netin", out var netin) ? netin.GetInt64() : 0,
            NetOutBytes = data.TryGetProperty("netout", out var netout) ? netout.GetInt64() : 0,
            UptimeSeconds = data.TryGetProperty("uptime", out var up) ? up.GetInt64() : 0
        };
    }

    public async Task<ProxmoxConsoleTicket> CreateVncTicketAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string> { ["websocket"] = "1" };
        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/vncproxy", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox VNC ticket failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");
        return new ProxmoxConsoleTicket
        {
            Ticket = data.GetProperty("ticket").GetString() ?? string.Empty,
            Port = int.Parse(data.GetProperty("port").GetString() ?? "5900"),
            User = data.GetProperty("user").GetString() ?? string.Empty,
            Upid = data.TryGetProperty("upid", out var upid) ? upid.GetString() : null
        };
    }

    public async Task<ClientWebSocket> ConnectVncWebSocketAsync(ProxmoxNode node, int vmId, ProxmoxConsoleTicket ticket, CancellationToken ct = default)
    {
        var ws = new ClientWebSocket();
        ws.Options.AddSubProtocol("binary");

        if (node.IgnoreSslErrors)
        {
            ws.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        if (!string.IsNullOrWhiteSpace(node.ApiTokenId) && !string.IsNullOrWhiteSpace(node.ApiTokenSecret))
        {
            ws.Options.SetRequestHeader("Authorization", $"PVEAPIToken={node.ApiTokenId}={node.ApiTokenSecret}");
        }
        else if (!string.IsNullOrWhiteSpace(node.Username) && !string.IsNullOrWhiteSpace(node.Password))
        {
            using var client = await CreateClientAsync(node, ct);
            var (authTicket, _) = await GetOrRefreshTicketAsync(client, node, ct);
            ws.Options.SetRequestHeader("Cookie", $"PVEAuthCookie={Uri.EscapeDataString(authTicket)}");
        }

        var encodedTicket = Uri.EscapeDataString(ticket.Ticket);
        var uri = new Uri($"wss://{node.Host}:{node.Port}/api2/json/nodes/{node.NodeName}/qemu/{vmId}/vncwebsocket?port={ticket.Port}&vncticket={encodedTicket}");
        await ws.ConnectAsync(uri, ct);
        return ws;
    }

    public async Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync("cluster/resources?type=vm", ct);
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var list = new List<ProxmoxClusterVmInfo>();

        foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var type = item.TryGetProperty("type", out var t) ? t.GetString() ?? "qemu" : "qemu";
            var isTemplate = item.TryGetProperty("template", out var tpl) && tpl.GetInt32() == 1;
            var vmId = item.TryGetProperty("vmid", out var idProp) ? idProp.GetInt32() : 0;
            if (vmId <= 0) continue;

            list.Add(new ProxmoxClusterVmInfo
            {
                VmId = vmId,
                Name = item.TryGetProperty("name", out var n) ? n.GetString() ?? $"vm-{vmId}" : $"vm-{vmId}",
                NodeName = item.TryGetProperty("node", out var nd) ? nd.GetString() ?? node.NodeName : node.NodeName,
                Type = type,
                Status = item.TryGetProperty("status", out var st) ? st.GetString() ?? "stopped" : "stopped",
                IsTemplate = isTemplate,
                MaxCpu = item.TryGetProperty("maxcpu", out var cpu) ? cpu.GetInt32() : 1,
                MaxMemBytes = item.TryGetProperty("maxmem", out var mem) ? mem.GetInt64() : 1024L * 1024 * 1024,
                MaxDiskBytes = item.TryGetProperty("maxdisk", out var dsk) ? dsk.GetInt64() : 20L * 1024 * 1024 * 1024
            });
        }

        return list;
    }

    public async Task<ProxmoxVmHardwareConfig> GetVmHardwareConfigAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync($"nodes/{node.NodeName}/qemu/{vmId}/pending", ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox hardware read failed ({resp.StatusCode}): {body}");

        var cfg = ParsePendingConfig(body);
        await PopulateNodeResourcesAsync(client, node, cfg, ct);
        return cfg;
    }

    public async Task UpdateVmConfigAsync(ProxmoxNode node, int vmId, Dictionary<string, string> parameters, CancellationToken ct = default)
    {
        if (parameters.Count == 0) return;
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/config", new FormUrlEncodedContent(parameters), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox config update failed ({resp.StatusCode}): {body}");
    }

    public async Task ResizeDiskByDeltaAsync(ProxmoxNode node, int vmId, string diskName, int addGb, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["disk"] = diskName,
            ["size"] = $"+{addGb}G"
        };
        var resp = await client.PutAsync($"nodes/{node.NodeName}/qemu/{vmId}/resize", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox disk resize failed ({resp.StatusCode}): {body}");
    }

    public async Task<string> AddDiskAsync(ProxmoxNode node, int vmId, ProxmoxAddDiskRequest request, CancellationToken ct = default)
    {
        var current = await GetVmHardwareConfigAsync(node, vmId, ct);
        var bus = request.Bus.ToLowerInvariant() is "scsi" or "virtio" or "sata" ? request.Bus.ToLowerInvariant() : "scsi";
        var usedKeys = current.Disks.Select(d => d.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slot = Enumerable.Range(0, 16).FirstOrDefault(i => !usedKeys.Contains($"{bus}{i}"), -1);
        if (slot < 0) throw new InvalidOperationException($"No available {bus} disk slots.");

        var diskKey = $"{bus}{slot}";
        var storage = string.IsNullOrWhiteSpace(request.Storage) ? node.StoragePool : request.Storage.Trim();
        var spec = $"{storage}:{request.SizeGb}";
        if (request.Discard) spec += ",discard=on";
        if (request.SsdEmulation && bus != "virtio") spec += ",ssd=1";

        await UpdateVmConfigAsync(node, vmId, new Dictionary<string, string> { [diskKey] = spec }, ct);
        return diskKey;
    }

    private static ProxmoxVmHardwareConfig ParsePendingConfig(string jsonBody)
    {
        var cfg = new ProxmoxVmHardwareConfig();
        using var doc = JsonDocument.Parse(jsonBody);
        foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var key = item.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
            var val = ReadJsonScalar(item, "value");
            var pending = ReadJsonScalar(item, "pending");
            var effective = pending ?? val ?? "";
            var isPending = pending != null && pending != val;

            if (isPending) cfg.PendingChanges[key] = pending!;
            ApplyHardwareEntry(cfg, key, effective, isPending);
        }

        cfg.Disks = cfg.Disks.OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToList();
        cfg.Nics = cfg.Nics.OrderBy(n => n.Key, StringComparer.OrdinalIgnoreCase).ToList();
        return cfg;
    }

    private static string? ReadJsonScalar(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var p) || p.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return p.ValueKind == JsonValueKind.String ? p.GetString() : p.GetRawText();
    }

    private static void ApplyHardwareEntry(ProxmoxVmHardwareConfig cfg, string key, string val, bool isPending)
    {
        switch (key)
        {
            case "sockets" when int.TryParse(val, out var s): cfg.Sockets = s; break;
            case "cores" when int.TryParse(val, out var c): cfg.Cores = c; break;
            case "cpu" when !string.IsNullOrWhiteSpace(val): cfg.CpuType = val; break;
            case "memory" when int.TryParse(val, out var m): cfg.MemoryMb = m; break;
            case "balloon" when int.TryParse(val, out var b): cfg.BalloonMb = b; break;
            case "onboot": cfg.StartOnBoot = val == "1"; break;
            case "agent": cfg.QemuAgentEnabled = val.StartsWith("1") || val.Contains("enabled=1", StringComparison.OrdinalIgnoreCase); break;
            case "bios": cfg.Bios = val; break;
            case "machine": cfg.Machine = val; break;
            case "scsihw": cfg.ScsiHw = val; break;
            default:
                if (IsDiskKey(key)) ParseDiskOrCdRom(cfg, key, val, isPending);
                else if (key.StartsWith("net", StringComparison.OrdinalIgnoreCase) && key.Length > 3 && char.IsDigit(key[3]))
                    cfg.Nics.Add(ParseNic(key, val, isPending));
                break;
        }
    }

    private static bool IsDiskKey(string key) =>
        (key.StartsWith("scsi", StringComparison.OrdinalIgnoreCase) && key.Length > 4 && char.IsDigit(key[4])) ||
        (key.StartsWith("virtio", StringComparison.OrdinalIgnoreCase) && key.Length > 6 && char.IsDigit(key[6])) ||
        (key.StartsWith("sata", StringComparison.OrdinalIgnoreCase) && key.Length > 4 && char.IsDigit(key[4])) ||
        (key.StartsWith("ide", StringComparison.OrdinalIgnoreCase) && key.Length > 3 && char.IsDigit(key[3]));

    private static void ParseDiskOrCdRom(ProxmoxVmHardwareConfig cfg, string key, string val, bool isPending)
    {
        var parts = val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var first = parts.FirstOrDefault() ?? "";
        var isCd = parts.Any(p => p.Equals("media=cdrom", StringComparison.OrdinalIgnoreCase));
        if (isCd)
        {
            if (!first.Contains("cloudinit", StringComparison.OrdinalIgnoreCase))
                cfg.CdRom = new ProxmoxVmCdRomInfo { Key = key, Media = first, IsPending = isPending };
            return;
        }
        if (first.Contains("cloudinit", StringComparison.OrdinalIgnoreCase)) return;

        var colonIdx = first.IndexOf(':');
        var storage = colonIdx > 0 ? first[..colonIdx] : "";
        var volume = colonIdx > 0 ? first[(colonIdx + 1)..] : first;
        var sizePart = parts.FirstOrDefault(p => p.StartsWith("size=", StringComparison.OrdinalIgnoreCase));
        cfg.Disks.Add(new ProxmoxVmDiskInfo
        {
            Key = key,
            Storage = storage,
            Volume = volume,
            Size = sizePart != null ? sizePart[5..] : "—",
            RawValue = val,
            IsPending = isPending
        });
    }

    private static ProxmoxVmNicInfo ParseNic(string key, string val, bool isPending)
    {
        var nic = new ProxmoxVmNicInfo { Key = key, RawValue = val, IsPending = isPending };
        foreach (var part in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var k = part[..eq].ToLowerInvariant();
            var v = part[(eq + 1)..];
            if (k is "virtio" or "e1000" or "e1000e" or "rtl8139" or "vmxnet3") { nic.Model = k; nic.MacAddress = v; }
            else if (k == "bridge") nic.Bridge = v;
            else if (k == "tag" && int.TryParse(v, out var tag)) nic.VlanTag = tag;
            else if (k == "firewall") nic.Firewall = v == "1";
            else if (k == "link_down") nic.LinkDown = v == "1";
        }
        return nic;
    }

    private static async Task PopulateNodeResourcesAsync(HttpClient client, ProxmoxNode node, ProxmoxVmHardwareConfig cfg, CancellationToken ct)
    {
        try
        {
            var stResp = await client.GetAsync($"nodes/{node.NodeName}/storage", ct);
            if (stResp.IsSuccessStatusCode)
            {
                using var stDoc = JsonDocument.Parse(await stResp.Content.ReadAsStringAsync(ct));
                var isoStorages = new List<string>();
                foreach (var s in stDoc.RootElement.GetProperty("data").EnumerateArray())
                {
                    var name = s.TryGetProperty("storage", out var sn) ? sn.GetString() ?? "" : "";
                    var content = s.TryGetProperty("content", out var sc) ? sc.GetString() ?? "" : "";
                    var active = !s.TryGetProperty("active", out var sa) || sa.GetInt32() == 1;
                    if (!active || string.IsNullOrWhiteSpace(name)) continue;
                    if (content.Contains("images", StringComparison.OrdinalIgnoreCase)) cfg.AvailableStorages.Add(name);
                    if (content.Contains("iso", StringComparison.OrdinalIgnoreCase)) isoStorages.Add(name);
                }

                foreach (var isoSt in isoStorages.Take(4))
                {
                    var isoResp = await client.GetAsync($"nodes/{node.NodeName}/storage/{isoSt}/content?content=iso", ct);
                    if (!isoResp.IsSuccessStatusCode) continue;
                    using var isoDoc = JsonDocument.Parse(await isoResp.Content.ReadAsStringAsync(ct));
                    foreach (var iso in isoDoc.RootElement.GetProperty("data").EnumerateArray())
                    {
                        var volid = iso.TryGetProperty("volid", out var v) ? v.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(volid)) cfg.AvailableIsos.Add(volid);
                    }
                }
            }
        }
        catch { /* non-fatal */ }

        try
        {
            var netResp = await client.GetAsync($"nodes/{node.NodeName}/network?type=bridge", ct);
            if (netResp.IsSuccessStatusCode)
            {
                using var netDoc = JsonDocument.Parse(await netResp.Content.ReadAsStringAsync(ct));
                foreach (var n in netDoc.RootElement.GetProperty("data").EnumerateArray())
                {
                    var iface = n.TryGetProperty("iface", out var i) ? i.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(iface)) cfg.AvailableBridges.Add(iface);
                }
            }
        }
        catch { /* non-fatal */ }

        if (cfg.AvailableStorages.Count == 0 && !string.IsNullOrWhiteSpace(node.StoragePool))
            cfg.AvailableStorages.Add(node.StoragePool);
        if (cfg.AvailableBridges.Count == 0 && !string.IsNullOrWhiteSpace(node.BridgeName))
            cfg.AvailableBridges.Add(node.BridgeName);
    }

    public async Task<List<ProxmoxVmSnapshotInfo>> ListSnapshotsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync($"nodes/{node.NodeName}/qemu/{vmId}/snapshot", ct);
        var body = await EnsureSuccessAsync(resp, "ListSnapshots");
        using var doc = JsonDocument.Parse(body);

        var list = new List<ProxmoxVmSnapshotInfo>();
        foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var name = ReadJsonScalar(item, "name") ?? "";
            if (string.IsNullOrWhiteSpace(name) || name.Equals("current", StringComparison.OrdinalIgnoreCase)) continue;
            long.TryParse(ReadJsonScalar(item, "snaptime"), out var snapUnix);
            list.Add(new ProxmoxVmSnapshotInfo
            {
                Name = name,
                Description = ReadJsonScalar(item, "description") ?? "",
                Parent = ReadJsonScalar(item, "parent"),
                SnapTimeUtc = snapUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds(snapUnix).UtcDateTime : null,
                HasVmState = ReadJsonScalar(item, "vmstate") == "1"
            });
        }
        return list.OrderByDescending(s => s.SnapTimeUtc ?? DateTime.MinValue).ToList();
    }

    public async Task<string> CreateSnapshotAsync(ProxmoxNode node, int vmId, string name, string? description, bool includeRam, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["snapname"] = name,
            ["vmstate"] = includeRam ? "1" : "0"
        };
        if (!string.IsNullOrWhiteSpace(description)) form["description"] = description.Trim();

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/snapshot", new FormUrlEncodedContent(form), ct);
        var body = await EnsureSuccessAsync(resp, "CreateSnapshot");
        return ReadUpid(body);
    }

    public async Task<string> RollbackSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/snapshot/{Uri.EscapeDataString(snapshotName)}/rollback", null, ct);
        var body = await EnsureSuccessAsync(resp, "RollbackSnapshot");
        return ReadUpid(body);
    }

    public async Task<string> DeleteSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.DeleteAsync($"nodes/{node.NodeName}/qemu/{vmId}/snapshot/{Uri.EscapeDataString(snapshotName)}", ct);
        var body = await EnsureSuccessAsync(resp, "DeleteSnapshot");
        return ReadUpid(body);
    }

    public async Task<List<ProxmoxBackupStorageInfo>> ListBackupStoragesAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync($"nodes/{node.NodeName}/storage", ct);
        var body = await EnsureSuccessAsync(resp, "ListBackupStorages");
        using var doc = JsonDocument.Parse(body);

        var storages = new List<ProxmoxBackupStorageInfo>();
        foreach (var s in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var name = ReadJsonScalar(s, "storage") ?? "";
            var content = ReadJsonScalar(s, "content") ?? "";
            var active = ReadJsonScalar(s, "active") is null or "1";
            if (!active || string.IsNullOrWhiteSpace(name) || !content.Contains("backup", StringComparison.OrdinalIgnoreCase))
                continue;

            long.TryParse(ReadJsonScalar(s, "avail"), out var avail);
            long.TryParse(ReadJsonScalar(s, "total"), out var total);
            storages.Add(new ProxmoxBackupStorageInfo
            {
                Storage = name,
                Type = ReadJsonScalar(s, "type") ?? "",
                AvailBytes = avail,
                TotalBytes = total
            });
        }

        return storages
            .OrderByDescending(s => s.IsPbs)
            .ThenBy(s => s.Storage, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<List<ProxmoxVmBackupInfo>> ListVmBackupsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        var storages = await ListBackupStoragesAsync(node, ct);
        if (!storages.Any()) return new List<ProxmoxVmBackupInfo>();

        using var client = await CreateClientAsync(node, ct);
        var backups = new List<ProxmoxVmBackupInfo>();
        foreach (var st in storages)
        {
            try
            {
                var resp = await client.GetAsync($"nodes/{node.NodeName}/storage/{Uri.EscapeDataString(st.Storage)}/content?content=backup&vmid={vmId}", ct);
                if (!resp.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
                {
                    long.TryParse(ReadJsonScalar(item, "size"), out var size);
                    long.TryParse(ReadJsonScalar(item, "ctime"), out var ctime);
                    backups.Add(new ProxmoxVmBackupInfo
                    {
                        VolId = ReadJsonScalar(item, "volid") ?? "",
                        Storage = st.Storage,
                        Format = ReadJsonScalar(item, "format") ?? "",
                        SizeBytes = size,
                        CreatedAtUtc = ctime > 0 ? DateTimeOffset.FromUnixTimeSeconds(ctime).UtcDateTime : null,
                        Notes = ReadJsonScalar(item, "notes") ?? "",
                        Protected = ReadJsonScalar(item, "protected") == "1",
                        IsPbs = st.IsPbs
                    });
                }
            }
            catch { /* skip unreachable storage */ }
        }

        return backups.OrderByDescending(b => b.CreatedAtUtc ?? DateTime.MinValue).ToList();
    }

    public async Task<string> CreateBackupAsync(ProxmoxNode node, int vmId, string storage, string mode = "snapshot", string? notes = null, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["vmid"] = vmId.ToString(),
            ["storage"] = storage.Trim(),
            ["mode"] = string.IsNullOrWhiteSpace(mode) ? "snapshot" : mode.Trim()
        };
        if (!string.IsNullOrWhiteSpace(notes)) form["notes-template"] = notes.Trim();

        var resp = await client.PostAsync($"nodes/{node.NodeName}/vzdump", new FormUrlEncodedContent(form), ct);
        var body = await EnsureSuccessAsync(resp, "CreateBackup");
        return ReadUpid(body);
    }

    public async Task<string> RestoreBackupAsync(ProxmoxNode node, int vmId, string backupVolId, string? targetStorage = null, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["vmid"] = vmId.ToString(),
            ["archive"] = backupVolId.Trim(),
            ["force"] = "1"
        };
        if (!string.IsNullOrWhiteSpace(targetStorage)) form["storage"] = targetStorage.Trim();

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu", new FormUrlEncodedContent(form), ct);
        var body = await EnsureSuccessAsync(resp, "RestoreBackup");
        return ReadUpid(body);
    }

    public async Task<ProxmoxDiskSmartInfo> GetDiskSmartAsync(ProxmoxNode node, string diskPath, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.GetAsync($"nodes/{node.NodeName}/disks/smart?disk={Uri.EscapeDataString(diskPath.Trim())}", ct);
        var body = await EnsureSuccessAsync(resp, "GetDiskSmart");
        using var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");

        var info = new ProxmoxDiskSmartInfo
        {
            Disk = diskPath.Trim(),
            Health = ReadJsonScalar(data, "health") ?? "UNKNOWN",
            Type = ReadJsonScalar(data, "type") ?? "",
            Text = ReadJsonScalar(data, "text")
        };

        if (data.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in attrs.EnumerateArray())
            {
                info.Attributes.Add(new ProxmoxSmartAttribute
                {
                    Id = ReadJsonScalar(a, "id") ?? "",
                    Name = ReadJsonScalar(a, "name") ?? "",
                    Value = ReadJsonScalar(a, "value") ?? "",
                    Worst = ReadJsonScalar(a, "worst") ?? "",
                    Threshold = ReadJsonScalar(a, "threshold") ?? "",
                    Raw = ReadJsonScalar(a, "raw") ?? ""
                });
            }
        }

        return info;
    }

    private static async Task<List<ProxmoxPhysicalDiskInfo>> FetchPhysicalDisksAsync(HttpClient client, string nodeName, CancellationToken ct)
    {
        var disks = new List<ProxmoxPhysicalDiskInfo>();
        try
        {
            var resp = await client.GetAsync($"nodes/{nodeName}/disks/list", ct);
            if (!resp.IsSuccessStatusCode) return disks;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var d in doc.RootElement.GetProperty("data").EnumerateArray())
            {
                var dev = ReadJsonScalar(d, "devpath") ?? "";
                if (string.IsNullOrWhiteSpace(dev)) continue;

                long.TryParse(ReadJsonScalar(d, "size"), out var sizeBytes);
                var rawType = (ReadJsonScalar(d, "type") ?? "unknown").ToLowerInvariant();
                var normType = dev.Contains("nvme", StringComparison.OrdinalIgnoreCase) ? "nvme" : rawType;
                int? rpm = int.TryParse(ReadJsonScalar(d, "rpm"), out var r) && r > 0 ? r : null;

                disks.Add(new ProxmoxPhysicalDiskInfo
                {
                    DevPath = dev,
                    Type = normType,
                    SizeBytes = sizeBytes,
                    Used = ReadJsonScalar(d, "used") ?? "",
                    Model = ReadJsonScalar(d, "model") ?? "",
                    Vendor = ReadJsonScalar(d, "vendor") ?? "",
                    Serial = ReadJsonScalar(d, "serial") ?? "",
                    Health = ReadJsonScalar(d, "health") ?? "UNKNOWN",
                    Wearout = ReadJsonScalar(d, "wearout") ?? "",
                    Gpt = ReadJsonScalar(d, "gpt") == "1",
                    Rpm = rpm
                });
            }
        }
        catch { /* non-fatal if disks/list fails or lacks Sys.Audit */ }

        return disks.OrderBy(d => d.DevPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<ProxmoxNodeBuildResources> GetNodeBuildResourcesAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var result = new ProxmoxNodeBuildResources
        {
            NodeId = node.Id,
            NodeName = node.NodeName
        };

        var stResp = await client.GetAsync($"nodes/{node.NodeName}/storage", ct);
        if (stResp.IsSuccessStatusCode)
        {
            using var stDoc = JsonDocument.Parse(await stResp.Content.ReadAsStringAsync(ct));
            foreach (var s in stDoc.RootElement.GetProperty("data").EnumerateArray())
            {
                var info = new ProxmoxStorageInfo
                {
                    Storage = ReadJsonScalar(s, "storage") ?? "",
                    Type = ReadJsonScalar(s, "type") ?? "",
                    Content = ReadJsonScalar(s, "content") ?? "",
                    UsedBytes = long.TryParse(ReadJsonScalar(s, "used"), out var u) ? u : 0,
                    TotalBytes = long.TryParse(ReadJsonScalar(s, "total"), out var t) ? t : 0,
                    AvailBytes = long.TryParse(ReadJsonScalar(s, "avail"), out var a) ? a : 0,
                    Active = !s.TryGetProperty("active", out var act) || act.GetInt32() == 1
                };
                if (!info.Active || string.IsNullOrWhiteSpace(info.Storage)) continue;
                if (info.Content.Contains("iso", StringComparison.OrdinalIgnoreCase)) result.IsoStorages.Add(info);
                if (info.Content.Contains("images", StringComparison.OrdinalIgnoreCase)) result.ImageStorages.Add(info);
            }
        }

        foreach (var isoSt in result.IsoStorages.Take(6))
        {
            try
            {
                var isoResp = await client.GetAsync($"nodes/{node.NodeName}/storage/{Uri.EscapeDataString(isoSt.Storage)}/content?content=iso", ct);
                if (!isoResp.IsSuccessStatusCode) continue;
                using var isoDoc = JsonDocument.Parse(await isoResp.Content.ReadAsStringAsync(ct));
                foreach (var iso in isoDoc.RootElement.GetProperty("data").EnumerateArray())
                {
                    var volId = ReadJsonScalar(iso, "volid");
                    if (string.IsNullOrWhiteSpace(volId)) continue;
                    var slashIdx = volId.LastIndexOf('/');
                    var filename = slashIdx >= 0 ? volId[(slashIdx + 1)..] : volId;
                    result.Isos.Add(new ProxmoxIsoInfo
                    {
                        VolId = volId,
                        Storage = isoSt.Storage,
                        Filename = filename,
                        SizeBytes = long.TryParse(ReadJsonScalar(iso, "size"), out var sz) ? sz : 0
                    });
                }
            }
            catch { /* non-fatal per storage */ }
        }

        try
        {
            var netResp = await client.GetAsync($"nodes/{node.NodeName}/network?type=bridge", ct);
            if (netResp.IsSuccessStatusCode)
            {
                using var netDoc = JsonDocument.Parse(await netResp.Content.ReadAsStringAsync(ct));
                foreach (var n in netDoc.RootElement.GetProperty("data").EnumerateArray())
                {
                    var iface = ReadJsonScalar(n, "iface");
                    if (!string.IsNullOrWhiteSpace(iface)) result.Bridges.Add(iface);
                }
            }
        }
        catch { /* non-fatal */ }

        if (result.Bridges.Count == 0)
            result.Bridges.Add(string.IsNullOrWhiteSpace(node.BridgeName) ? "vmbr0" : node.BridgeName);

        result.Isos = result.Isos.OrderBy(i => i.Filename, StringComparer.OrdinalIgnoreCase).ToList();
        result.SuggestedVmId = await GetNextAvailableTemplateVmIdAsync(node, 9000, 9999, ct);
        return result;
    }

    public async Task<string> DownloadIsoFromUrlAsync(ProxmoxNode node, string storage, string url, string filename, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["content"] = "iso",
            ["url"] = url,
            ["filename"] = filename
        };
        var resp = await client.PostAsync($"nodes/{node.NodeName}/storage/{Uri.EscapeDataString(storage)}/download-url", new FormUrlEncodedContent(form), ct);
        var body = await EnsureSuccessAsync(resp, "DownloadIsoFromUrl");
        return ReadUpid(body);
    }

    public async Task<ProxmoxTaskStatusInfo> GetTaskStatusAsync(ProxmoxNode node, string upid, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var taskNode = ParseTaskNodeFromUpid(upid, node.NodeName);
        var encodedUpid = Uri.EscapeDataString(upid);

        var resp = await client.GetAsync($"nodes/{taskNode}/tasks/{encodedUpid}/status", ct);
        var body = await EnsureSuccessAsync(resp, "GetTaskStatus");
        using var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");

        var info = new ProxmoxTaskStatusInfo
        {
            Upid = upid,
            Status = ReadJsonScalar(data, "status") ?? "running",
            ExitStatus = ReadJsonScalar(data, "exitstatus")
        };

        try
        {
            var logResp = await client.GetAsync($"nodes/{taskNode}/tasks/{encodedUpid}/log?start=0&limit=500", ct);
            if (logResp.IsSuccessStatusCode)
            {
                using var logDoc = JsonDocument.Parse(await logResp.Content.ReadAsStringAsync(ct));
                var lines = logDoc.RootElement.GetProperty("data").EnumerateArray()
                    .Select(x => ReadJsonScalar(x, "t") ?? "")
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .TakeLast(5)
                    .ToList();
                if (lines.Count > 0) info.LogTail = string.Join("\n", lines);
            }
        }
        catch { /* non-fatal */ }

        return info;
    }

    public async Task<string> CreateTemplateBuilderVmAsync(ProxmoxNode node, ProxmoxCreateBuilderVmRequest request, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var storage = string.IsNullOrWhiteSpace(request.DiskStorage) ? node.StoragePool : request.DiskStorage.Trim();
        var bridge = string.IsNullOrWhiteSpace(request.Bridge) ? node.BridgeName : request.Bridge.Trim();

        var form = new Dictionary<string, string>
        {
            ["vmid"] = request.VmId.ToString(),
            ["name"] = request.Name,
            ["cores"] = Math.Max(1, request.CpuCores).ToString(),
            ["sockets"] = "1",
            ["memory"] = Math.Max(512, request.MemoryMb).ToString(),
            ["cpu"] = "host",
            ["scsihw"] = "virtio-scsi-single",
            ["agent"] = "1",
            ["net0"] = $"virtio,bridge={bridge}",
            ["scsi0"] = $"{storage}:{Math.Max(10, request.DiskGb)},discard=on,ssd=1",
            ["ide0"] = $"{request.IsoVolume},media=cdrom",
            ["boot"] = "order=ide0;scsi0",
            ["ostype"] = request.OsFamily == OsFamily.Windows ? "win11" : "l26",
            ["description"] = string.IsNullOrWhiteSpace(request.Description)
                ? "[EazyHost Template Builder]"
                : $"[EazyHost Template Builder] {request.Description.Trim()}"
        };

        if (request.OsFamily == OsFamily.Windows)
        {
            form["machine"] = "q35";
            form["tablet"] = "1";
        }

        if (!string.IsNullOrWhiteSpace(request.VirtIoIsoVolume))
            form["ide2"] = $"{request.VirtIoIsoVolume.Trim()},media=cdrom";

        if (request.UseUefi)
        {
            form["bios"] = "ovmf";
            form["efidisk0"] = $"{storage}:1,efitype=4m,pre-enrolled-keys=1";
        }

        if (request.UseTpm)
            form["tpmstate0"] = $"{storage}:1,version=v2.0";

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu", new FormUrlEncodedContent(form), ct);
        var body = await EnsureSuccessAsync(resp, "CreateTemplateBuilderVm");
        return ReadUpid(body);
    }

    public async Task FinalizeBuilderVmToTemplateAsync(ProxmoxNode node, int vmId, string? cloudInitStorage, bool attachCloudInitDrive, CancellationToken ct = default)
    {
        var stats = await GetVmStatsAsync(node, vmId, ct);
        if (stats.Status.Equals("running", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"VM {vmId} is still running. Please shut down (or run Sysprep /shutdown) before converting to a template.");

        var storage = string.IsNullOrWhiteSpace(cloudInitStorage) ? node.StoragePool : cloudInitStorage.Trim();
        var updates = new Dictionary<string, string>
        {
            ["ide0"] = "none,media=cdrom",
            ["ide2"] = attachCloudInitDrive ? $"{storage}:cloudinit" : "none,media=cdrom",
            ["boot"] = "order=scsi0",
            ["agent"] = "1"
        };

        await UpdateVmConfigAsync(node, vmId, updates, ct);
        await ConvertToTemplateAsync(node, node.NodeName, vmId, ct);
    }

    private static async Task<string> EnsureSuccessAsync(HttpResponseMessage resp, string operation)
    {
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox {operation} failed ({resp.StatusCode}): {body}");
        return body;
    }

    private static string ReadUpid(string jsonBody)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        return doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString() ?? ""
            : "";
    }
}
