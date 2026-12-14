using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;

namespace EazyHost.Infrastructure.Services;

public class StorageNasService : IStorageNasService
{
    public async Task<NasTelemetryStatus> GetTelemetryAsync(StorageNas nas, CancellationToken ct = default)
    {
        try
        {
            return nas.Vendor switch
            {
                NasVendorType.TrueNas => await FetchTrueNasAsync(nas, ct),
                NasVendorType.Synology => await FetchSynologyAsync(nas, ct),
                NasVendorType.Qnap => await FetchQnapAsync(nas, ct),
                _ => await FetchGenericAsync(nas, ct)
            };
        }
        catch (Exception ex)
        {
            return new NasTelemetryStatus { IsOnline = false, ErrorMessage = ex.Message };
        }
    }

    public async Task<ServiceResult> AttachToProxmoxClusterAsync(ClusterStorageLink link, ProxmoxNode node, CancellationToken ct = default)
    {
        if (link.Protocol == StorageProtocol.Iscsi)
            return ServiceResult.Fail("iSCSI targets require initiator LUN setup on Proxmox; copy the pvesm command instead.");

        using var client = CreateHttpClient(BuildBaseUrl(node.Host, node.Port, true), node.IgnoreSslErrors);
        var auth = await AuthenticateProxmoxAsync(client, node, ct);
        if (!auth.Success) return auth;

        var fields = BuildProxmoxStorageFields(link);
        using var resp = await client.PostAsync("api2/json/storage", new FormUrlEncodedContent(fields), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return resp.IsSuccessStatusCode
            ? ServiceResult.Ok()
            : ServiceResult.Fail($"Proxmox API HTTP {(int)resp.StatusCode}: {Truncate(body, 200)}");
    }

    // --- TrueNAS SCALE / CORE (REST API v2.0) ---
    private async Task<NasTelemetryStatus> FetchTrueNasAsync(StorageNas nas, CancellationToken ct)
    {
        using var client = CreateHttpClient(BuildBaseUrl(nas.Host, nas.Port, nas.UseHttps), nas.IgnoreSslErrors);
        ApplyTrueNasAuth(client, nas);

        var infoDoc = await GetJsonAsync(client, "api/v2.0/system/info", ct);
        var status = ParseTrueNasInfo(infoDoc.RootElement);

        await PopulateTrueNasPoolsAsync(client, status, ct);
        await PopulateTrueNasDisksAsync(client, status, ct);
        await PopulateTrueNasSharesAsync(client, status, ct);
        return status;
    }

    private static void ApplyTrueNasAuth(HttpClient client, StorageNas nas)
    {
        if (!string.IsNullOrWhiteSpace(nas.ApiKey))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", nas.ApiKey.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(nas.Username))
        {
            var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{nas.Username}:{nas.Password ?? ""}"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", raw);
        }
    }

    private static NasTelemetryStatus ParseTrueNasInfo(JsonElement root) => new()
    {
        IsOnline = true,
        Hostname = GetStr(root, "hostname"),
        Version = GetStr(root, "version"),
        Model = GetStr(root, "system_product") ?? GetStr(root, "model") ?? "TrueNAS",
        MemoryTotalBytes = GetLong(root, "physmem"),
        UptimeSeconds = (long)GetDouble(root, "uptime_seconds")
    };

    private static async Task PopulateTrueNasPoolsAsync(HttpClient client, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api/v2.0/pool", ct);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var p in doc.RootElement.EnumerateArray())
        {
            var total = GetLong(p, "size");
            var used = GetLong(p, "allocated");
            var free = GetLong(p, "free");
            status.Pools.Add(new NasPoolInfo
            {
                Name = GetStr(p, "name") ?? "pool",
                Status = GetStr(p, "status") ?? "ONLINE",
                RaidType = "ZFS",
                TotalBytes = total,
                UsedBytes = used > 0 ? used : Math.Max(0, total - free),
                AvailBytes = free > 0 ? free : Math.Max(0, total - used)
            });
        }
    }

    private static async Task PopulateTrueNasDisksAsync(HttpClient client, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api/v2.0/disk", ct);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var d in doc.RootElement.EnumerateArray())
        {
            status.Disks.Add(new NasDiskInfo
            {
                Name = GetStr(d, "name") ?? "disk",
                Model = GetStr(d, "model"),
                Serial = GetStr(d, "serial"),
                SizeBytes = GetLong(d, "size"),
                DiskType = GetStr(d, "type") ?? "HDD",
                HealthStatus = "Healthy"
            });
        }
    }

    private static async Task PopulateTrueNasSharesAsync(HttpClient client, NasTelemetryStatus status, CancellationToken ct)
    {
        await ReadTrueNasShareListAsync(client, "api/v2.0/sharing/nfs", StorageProtocol.Nfs, status, ct);
        await ReadTrueNasShareListAsync(client, "api/v2.0/sharing/smb", StorageProtocol.Smb, status, ct);
        await ReadTrueNasIscsiAsync(client, status, ct);
    }

    private static async Task ReadTrueNasShareListAsync(HttpClient client, string path, StorageProtocol proto, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, path, ct);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var s in doc.RootElement.EnumerateArray())
        {
            var exportPath = GetStr(s, "path") ?? GetFirstArrayStr(s, "paths") ?? "";
            var name = GetStr(s, "name") ?? exportPath;
            status.Shares.Add(new NasShareInfo
            {
                Name = name,
                Path = exportPath,
                Protocol = proto,
                Comment = GetStr(s, "comment"),
                Enabled = !s.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False
            });
        }
    }

    private static async Task ReadTrueNasIscsiAsync(HttpClient client, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api/v2.0/iscsi/extent", ct);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            status.Shares.Add(new NasShareInfo
            {
                Name = GetStr(e, "name") ?? "extent",
                Path = GetStr(e, "disk") ?? GetStr(e, "path") ?? "",
                Protocol = StorageProtocol.Iscsi,
                Comment = GetStr(e, "comment"),
                Enabled = !e.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False
            });
        }
    }

    // --- Synology DSM 6 / 7 (WebAPI) ---
    private async Task<NasTelemetryStatus> FetchSynologyAsync(StorageNas nas, CancellationToken ct)
    {
        using var client = CreateHttpClient(BuildBaseUrl(nas.Host, nas.Port, nas.UseHttps), nas.IgnoreSslErrors);
        var sid = await LoginSynologyAsync(client, nas, ct);
        try
        {
            var status = new NasTelemetryStatus { IsOnline = true, Hostname = nas.Name, Model = "Synology DSM" };
            await PopulateSynologySystemAsync(client, sid, status, ct);
            await PopulateSynologyUtilizationAsync(client, sid, status, ct);
            await PopulateSynologyStorageAsync(client, sid, status, ct);
            await PopulateSynologySharesAsync(client, sid, status, ct);
            return status;
        }
        finally
        {
            _ = await TryGetJsonAsync(client, $"webapi/auth.cgi?api=SYNO.API.Auth&version=3&method=logout&session=EazyHost&_sid={Uri.EscapeDataString(sid)}", ct);
        }
    }

    private static async Task<string> LoginSynologyAsync(HttpClient client, StorageNas nas, CancellationToken ct)
    {
        var user = Uri.EscapeDataString(nas.Username ?? "");
        var pass = Uri.EscapeDataString(nas.Password ?? "");
        var doc = await GetJsonAsync(client, $"webapi/auth.cgi?api=SYNO.API.Auth&version=3&method=login&account={user}&passwd={pass}&session=EazyHost&format=sid", ct);
        if (doc.RootElement.TryGetProperty("success", out var ok) && ok.GetBoolean()
            && doc.RootElement.TryGetProperty("data", out var data)
            && data.TryGetProperty("sid", out var sidProp))
        {
            return sidProp.GetString() ?? "";
        }
        throw new InvalidOperationException("Synology DSM login failed. Check username, password, and API permissions.");
    }

    private static async Task PopulateSynologySystemAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, $"webapi/entry.cgi?api=SYNO.Core.System&version=1&method=info&_sid={Uri.EscapeDataString(sid)}", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data)) return;
        status.Model = GetStr(data, "model") ?? status.Model;
        status.Version = GetStr(data, "firmware_ver");
        status.SystemTemperatureC = GetNullableDouble(data, "sys_temp");
        status.UptimeSeconds = GetLong(data, "up_time");
        status.MemoryTotalBytes = GetLong(data, "ram_size") * 1024L * 1024L;
    }

    private static async Task PopulateSynologyUtilizationAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, $"webapi/entry.cgi?api=SYNO.Core.System.Utilization&version=1&method=get&_sid={Uri.EscapeDataString(sid)}", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data)) return;
        if (data.TryGetProperty("cpu", out var cpu))
            status.CpuUsagePercent = GetDouble(cpu, "user_load") + GetDouble(cpu, "system_load");
        if (data.TryGetProperty("memory", out var mem))
        {
            var pct = GetDouble(mem, "real_usage");
            if (status.MemoryTotalBytes > 0 && pct > 0)
                status.MemoryUsedBytes = (long)(status.MemoryTotalBytes * (pct / 100.0));
        }
    }

    private static async Task PopulateSynologyStorageAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, $"webapi/entry.cgi?api=SYNO.Storage.CGI.Storage&version=1&method=load_info&_sid={Uri.EscapeDataString(sid)}", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data)) return;

        if (data.TryGetProperty("volumes", out var vols) && vols.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in vols.EnumerateArray())
            {
                var sizeObj = v.TryGetProperty("size", out var so) ? so : default;
                var total = sizeObj.ValueKind == JsonValueKind.Object ? GetLong(sizeObj, "total") : 0;
                var used = sizeObj.ValueKind == JsonValueKind.Object ? GetLong(sizeObj, "used") : 0;
                status.Pools.Add(new NasPoolInfo
                {
                    Name = GetStr(v, "display_name") ?? GetStr(v, "id") ?? "volume",
                    Status = (GetStr(v, "status") ?? "normal").ToUpperInvariant(),
                    RaidType = GetStr(v, "fs_type") ?? "Btrfs/EXT4",
                    TotalBytes = total,
                    UsedBytes = used,
                    AvailBytes = Math.Max(0, total - used)
                });
            }
        }

        if (data.TryGetProperty("disks", out var disks) && disks.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in disks.EnumerateArray())
            {
                status.Disks.Add(new NasDiskInfo
                {
                    Name = GetStr(d, "name") ?? GetStr(d, "id") ?? "disk",
                    Model = GetStr(d, "model"),
                    Serial = GetStr(d, "serial"),
                    SizeBytes = GetLong(d, "size_total"),
                    TemperatureC = GetNullableDouble(d, "temp"),
                    HealthStatus = GetStr(d, "smart_status") ?? GetStr(d, "status") ?? "Normal",
                    DiskType = GetStr(d, "diskType") ?? "SATA"
                });
            }
        }
    }

    private static async Task PopulateSynologySharesAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, $"webapi/entry.cgi?api=SYNO.Core.Share&version=1&method=list&_sid={Uri.EscapeDataString(sid)}", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("shares", out var shares)) return;
        foreach (var s in shares.EnumerateArray())
        {
            var name = GetStr(s, "name") ?? "share";
            var volPath = GetStr(s, "vol_path") ?? "/volume1";
            status.Shares.Add(new NasShareInfo
            {
                Name = name,
                Path = $"{volPath.TrimEnd('/')}/{name}",
                Protocol = StorageProtocol.Smb,
                Comment = GetStr(s, "desc"),
                Enabled = true
            });
        }
    }

    // --- QNAP QTS / QuTS hero (CGI XML & JSON API) ---
    private async Task<NasTelemetryStatus> FetchQnapAsync(StorageNas nas, CancellationToken ct)
    {
        using var client = CreateHttpClient(BuildBaseUrl(nas.Host, nas.Port, nas.UseHttps), nas.IgnoreSslErrors);
        var sid = await LoginQnapAsync(client, nas, ct);

        var status = new NasTelemetryStatus { IsOnline = true, Hostname = nas.Name, Model = "QNAP NAS" };
        await PopulateQnapSysInfoAsync(client, sid, status, ct);
        await PopulateQnapVolumesAsync(client, sid, status, ct);
        await PopulateQnapSharesAsync(client, sid, status, ct);
        return status;
    }

    private static async Task<string> LoginQnapAsync(HttpClient client, StorageNas nas, CancellationToken ct)
    {
        var encodedPwd = Convert.ToBase64String(Encoding.UTF8.GetBytes(nas.Password ?? ""));
        var form = new Dictionary<string, string>
        {
            ["user"] = nas.Username ?? "admin",
            ["pwd"] = encodedPwd,
            ["serviceKey"] = "1"
        };
        using var resp = await client.PostAsync("cgi-bin/authLogin.cgi", new FormUrlEncodedContent(form), ct);
        var xmlText = await resp.Content.ReadAsStringAsync(ct);
        var doc = XDocument.Parse(xmlText);
        var passed = doc.Root?.Element("authPassed")?.Value;
        var sid = doc.Root?.Element("authSid")?.Value;
        if (passed == "1" && !string.IsNullOrWhiteSpace(sid))
            return sid;

        throw new InvalidOperationException("QNAP QTS login failed. Verify username, password, and QTS HTTP/HTTPS port.");
    }

    private static async Task PopulateQnapSysInfoAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var xml = await TryGetXmlAsync(client, $"cgi-bin/management/manaRequest.cgi?subfunc=sysinfo&hd=yes&sid={Uri.EscapeDataString(sid)}", ct);
        var docRoot = xml?.Root;
        if (docRoot == null) return;

        status.Hostname = docRoot.Element("hostname")?.Value?.Trim() ?? status.Hostname;
        var modelEl = docRoot.Element("model");
        status.Model = FirstNonEmpty(modelEl?.Element("displayModelName")?.Value, modelEl?.Element("modelName")?.Value, status.Model);
        var fwEl = docRoot.Element("firmware");
        var fwName = fwEl?.Element("name")?.Value?.Trim();
        var fwVer = fwEl?.Element("version")?.Value?.Trim();
        status.Version = !string.IsNullOrWhiteSpace(fwVer) ? $"{fwName} {fwVer}".Trim() : status.Version;

        var own = docRoot.Descendants("ownContent").FirstOrDefault();
        var info = own?.Element("root") ?? own ?? docRoot;

        status.CpuUsagePercent = ParseDoubleText(info.Element("cpu_usage")?.Value);
        status.SystemTemperatureC = ParseNullableDoubleText(info.Element("sys_tempc")?.Value)
            ?? ParseNullableDoubleText(info.Element("cpu_tempc")?.Value);

        var days = (long)ParseDoubleText(info.Element("uptime_day")?.Value);
        var hrs = (long)ParseDoubleText(info.Element("uptime_hour")?.Value);
        var mins = (long)ParseDoubleText(info.Element("uptime_min")?.Value);
        var secs = (long)ParseDoubleText(info.Element("uptime_sec")?.Value);
        status.UptimeSeconds = (days * 86400) + (hrs * 3600) + (mins * 60) + secs;

        var totalMb = ParseDoubleText(info.Element("total_memory")?.Value);
        var freeMb = ParseDoubleText(info.Element("free_memory")?.Value);
        if (totalMb > 0)
        {
            status.MemoryTotalBytes = (long)(totalMb * 1024 * 1024);
            status.MemoryUsedBytes = (long)(Math.Max(0, totalMb - freeMb) * 1024 * 1024);
        }

        PopulateQnapDisksFromSysInfo(info, status);
    }

    private static void PopulateQnapDisksFromSysInfo(XElement info, NasTelemetryStatus status)
    {
        var diskCount = (int)ParseDoubleText(info.Element("disk_num")?.Value);
        if (diskCount <= 0) diskCount = 24;
        for (var i = 1; i <= diskCount; i++)
        {
            if (info.Element($"disk_installed{i}")?.Value?.Trim() != "1") continue;
            var alias = info.Element($"hd_pd_alias{i}")?.Value?.Trim();
            var isSsd = info.Element($"hd_is_ssd{i}")?.Value?.Trim() == "1";
            var alert = info.Element($"temp_alert{i}")?.Value?.Trim() == "1";
            status.Disks.Add(new NasDiskInfo
            {
                Name = $"Bay {i}",
                Model = !string.IsNullOrWhiteSpace(alias) ? alias : $"Disk {i}",
                DiskType = isSsd ? "SSD" : "HDD",
                TemperatureC = ParseNullableDoubleText(info.Element($"tempc{i}")?.Value),
                HealthStatus = alert ? "Warning" : "Healthy"
            });
        }
    }

    private static async Task PopulateQnapVolumesAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var xml = await TryGetXmlAsync(client, $"cgi-bin/management/chartReq.cgi?chart_func=disk_usage&disk_select=all&sid={Uri.EscapeDataString(sid)}", ct);
        if (xml?.Root == null) return;

        var usageByVal = xml.Descendants("volumeUse")
            .Where(u => !string.IsNullOrWhiteSpace(u.Element("volumeValue")?.Value))
            .ToDictionary(
                u => u.Element("volumeValue")!.Value.Trim(),
                u => (Total: (long)ParseDoubleText(u.Element("total_size")?.Value), Free: (long)ParseDoubleText(u.Element("free_size")?.Value)));

        foreach (var v in xml.Descendants("volume"))
        {
            var label = v.Element("volumeLabel")?.Value?.Trim();
            var valKey = v.Element("volumeValue")?.Value?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(label)) continue;

            var hasUsage = usageByVal.TryGetValue(valKey, out var u);
            var total = hasUsage ? u.Total : 0;
            var free = hasUsage ? u.Free : 0;
            var volType = v.Element("volumeType")?.Value?.Trim();
            var raid = (v.Element("volumeStat")?.Value?.Trim() ?? "ZFS").ToUpperInvariant();
            var typeTag = volType == "3" ? $"{raid} · iSCSI LUN" : $"{raid} · ZFS";

            status.Pools.Add(new NasPoolInfo
            {
                Name = label,
                Status = v.Element("volumeStatus")?.Value?.Trim() == "0" ? "ONLINE" : "DEGRADED",
                RaidType = typeTag,
                TotalBytes = total,
                UsedBytes = Math.Max(0, total - free),
                AvailBytes = free
            });

            if (volType == "3")
            {
                status.Shares.Add(new NasShareInfo
                {
                    Name = label,
                    Path = label,
                    Protocol = StorageProtocol.Iscsi,
                    Comment = "QNAP Block LUN",
                    Enabled = true
                });
            }
        }
    }

    private static async Task PopulateQnapSharesAsync(HttpClient client, string sid, NasTelemetryStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, $"cgi-bin/filemanager/utilRequest.cgi?func=get_tree&is_iso=0&node=share_root&sid={Uri.EscapeDataString(sid)}", ct);
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) return;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var name = GetStr(item, "text");
            var path = GetStr(item, "id") ?? (name != null ? $"/{name}" : null);
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
            status.Shares.Add(new NasShareInfo
            {
                Name = name,
                Path = path,
                Protocol = StorageProtocol.Smb,
                Comment = "Shared Folder (SMB / NFS)",
                Enabled = true
            });
        }
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    // --- Generic NAS (TCP Reachability Probe) ---
    private static async Task<NasTelemetryStatus> FetchGenericAsync(StorageNas nas, CancellationToken ct)
    {
        var host = CleanHost(nas.Host);
        using var tcp = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(4));
        await tcp.ConnectAsync(host, nas.Port, cts.Token);
        return new NasTelemetryStatus
        {
            IsOnline = true,
            Hostname = host,
            Model = "Generic NAS / SAN",
            Version = $"TCP :{nas.Port} reachable"
        };
    }

    // --- Proxmox Attach Helpers ---
    private static async Task<ServiceResult> AuthenticateProxmoxAsync(HttpClient client, ProxmoxNode node, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(node.ApiTokenId) && !string.IsNullOrWhiteSpace(node.ApiTokenSecret))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("PVEAPIToken", $"{node.ApiTokenId}={node.ApiTokenSecret}");
            return ServiceResult.Ok();
        }

        var form = new Dictionary<string, string>
        {
            ["username"] = node.Username ?? "root@pam",
            ["password"] = node.Password ?? ""
        };
        using var resp = await client.PostAsync("api2/json/access/ticket", new FormUrlEncodedContent(form), ct);
        if (!resp.IsSuccessStatusCode)
            return ServiceResult.Fail($"Proxmox auth failed (HTTP {(int)resp.StatusCode}).");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var data = doc.RootElement.GetProperty("data");
        client.DefaultRequestHeaders.Add("Cookie", $"PVEAuthCookie={data.GetProperty("ticket").GetString()}");
        client.DefaultRequestHeaders.Add("CSRFPreventionToken", data.GetProperty("CSRFPreventionToken").GetString() ?? "");
        return ServiceResult.Ok();
    }

    private static Dictionary<string, string> BuildProxmoxStorageFields(ClusterStorageLink link)
    {
        var server = CleanHost(link.StorageNas.Host);
        var fields = new Dictionary<string, string>
        {
            ["storage"] = link.StorageName.Trim(),
            ["server"] = server,
            ["content"] = string.IsNullOrWhiteSpace(link.ContentTypes) ? "images,iso,vztmpl,backup" : link.ContentTypes.Trim()
        };

        if (link.Protocol == StorageProtocol.Smb)
        {
            fields["type"] = "cifs";
            fields["share"] = link.ExportPath.Trim().TrimStart('/', '\\');
            if (!string.IsNullOrWhiteSpace(link.ShareUsername)) fields["username"] = link.ShareUsername.Trim();
            if (!string.IsNullOrWhiteSpace(link.SharePassword)) fields["password"] = link.SharePassword;
        }
        else
        {
            fields["type"] = "nfs";
            fields["export"] = link.ExportPath.Trim();
        }
        return fields;
    }

    // --- Common HTTP / Parsing Helpers ---
    private static HttpClient CreateHttpClient(string baseUrl, bool ignoreSsl)
    {
        var handler = new HttpClientHandler();
        if (ignoreSsl) handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        return new HttpClient(handler) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(10) };
    }

    private static string BuildBaseUrl(string host, int port, bool useHttps)
    {
        var raw = host.Trim();
        if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            raw = $"{(useHttps ? "https" : "http")}://{raw}";
        var ub = new UriBuilder(raw);
        if (port > 0 && ub.Uri.IsDefaultPort) ub.Port = port;
        return ub.Uri.ToString().TrimEnd('/') + "/";
    }

    private static string CleanHost(string host)
    {
        var raw = host.Trim();
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new Uri(raw).Host;
        return raw.Split(':')[0];
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var resp = await client.GetAsync(url, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {Truncate(body, 160)}");
        return JsonDocument.Parse(body);
    }

    private static async Task<JsonDocument?> TryGetJsonAsync(HttpClient client, string url, CancellationToken ct)
    {
        try { return await GetJsonAsync(client, url, ct); }
        catch { return null; }
    }

    private static async Task<XDocument?> TryGetXmlAsync(HttpClient client, string url, CancellationToken ct)
    {
        try
        {
            using var resp = await client.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return XDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        }
        catch { return null; }
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? GetFirstArrayStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0].GetString() : null;

    private static long GetLong(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        return 0;
    }

    private static double GetDouble(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var s)) return s;
        return 0;
    }

    private static double? GetNullableDouble(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n)) return n;
        return null;
    }

    private static double ParseDoubleText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        var clean = new string(s.Where(c => char.IsDigit(c) || c == '.').ToArray());
        return double.TryParse(clean, out var d) ? d : 0;
    }

    private static double? ParseNullableDoubleText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var clean = new string(s.Where(c => char.IsDigit(c) || c == '.').ToArray());
        return double.TryParse(clean, out var d) ? d : null;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
