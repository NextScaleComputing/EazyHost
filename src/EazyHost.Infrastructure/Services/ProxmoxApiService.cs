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
                Storages = storages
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

    public async Task<string> CloneTemplateAsync(ProxmoxNode node, int templateVmId, int newVmId, string name, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["newid"] = newVmId.ToString(),
            ["name"] = name,
            ["full"] = "1",
            ["storage"] = node.StoragePool
        };

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{templateVmId}/clone", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox clone failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString()!;
    }

    public async Task ConfigureVmAsync(ProxmoxNode node, int vmId, int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["cores"] = cpuCores.ToString(),
            ["memory"] = memoryMb.ToString(),
            ["vga"] = "std",
            ["ipconfig0"] = $"ip={ipCidr},gw={gateway}",
            ["ciuser"] = rootUser
        };

        if (!string.IsNullOrWhiteSpace(rootPassword))
            form["cipassword"] = rootPassword;

        if (!string.IsNullOrWhiteSpace(sshPublicKey))
            form["sshkeys"] = Uri.EscapeDataString(sshPublicKey.Trim());

        var resp = await client.PostAsync($"nodes/{node.NodeName}/qemu/{vmId}/config", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox config failed ({resp.StatusCode}): {body}");
    }

    public async Task ResizeDiskAsync(ProxmoxNode node, int vmId, string diskName, int sizeGb, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var form = new Dictionary<string, string>
        {
            ["disk"] = diskName,
            ["size"] = $"{sizeGb}G"
        };

        var resp = await client.PutAsync($"nodes/{node.NodeName}/qemu/{vmId}/resize", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox disk resize failed ({resp.StatusCode}): {body}");
    }

    public async Task<string> PowerActionAsync(ProxmoxNode node, int vmId, VmPowerAction action, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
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

    public async Task<string> DeleteVmAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        using var client = await CreateClientAsync(node, ct);
        var resp = await client.DeleteAsync($"nodes/{node.NodeName}/qemu/{vmId}?purge=1&destroy-unreferenced-disks=1", ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Proxmox delete VM failed ({resp.StatusCode}): {body}");

        var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetString() ?? string.Empty;
    }

    public async Task WaitForTaskAsync(ProxmoxNode node, string upid, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(upid)) return;

        using var client = await CreateClientAsync(node, ct);
        var encodedUpid = Uri.EscapeDataString(upid);

        for (var i = 0; i < 180; i++)
        {
            ct.ThrowIfCancellationRequested();
            var resp = await client.GetAsync($"nodes/{node.NodeName}/tasks/{encodedUpid}/status", ct);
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
}
