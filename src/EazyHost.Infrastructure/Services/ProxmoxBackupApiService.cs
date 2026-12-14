using System.Net.Http.Headers;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;

namespace EazyHost.Infrastructure.Services;

public class ProxmoxBackupApiService : IProxmoxBackupService
{
    public async Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        try
        {
            using var client = await CreateAuthenticatedClientAsync(node, ct);
            var status = new ProxmoxNodeStatus { IsOnline = true };

            await PopulateVersionAsync(client, status, ct);
            await PopulateHostStatusAsync(client, status, ct);
            await PopulateDatastoresAsync(client, status, ct);
            return status;
        }
        catch (Exception ex)
        {
            return new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = ex.Message };
        }
    }

    public async Task<List<PbsBackupSnapshot>> GetBackupsAsync(ProxmoxNode node, string? datastore = null, CancellationToken ct = default)
    {
        var results = new List<PbsBackupSnapshot>();
        try
        {
            using var client = await CreateAuthenticatedClientAsync(node, ct);
            var stores = await ResolveDatastoresAsync(client, datastore ?? node.StoragePool, ct);

            foreach (var ds in stores)
            {
                var doc = await TryGetJsonAsync(client, $"api2/json/admin/datastore/{Uri.EscapeDataString(ds)}/snapshots", ct);
                if (doc == null || !doc.RootElement.TryGetProperty("data", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var item in arr.EnumerateArray())
                {
                    var unixSec = GetLong(item, "backup-time");
                    results.Add(new PbsBackupSnapshot
                    {
                        Datastore = ds,
                        BackupType = GetStr(item, "backup-type") ?? "vm",
                        BackupId = GetStr(item, "backup-id") ?? "",
                        Comment = GetStr(item, "comment"),
                        BackupTimeUtc = unixSec > 0 ? DateTimeOffset.FromUnixTimeSeconds(unixSec).UtcDateTime : DateTime.UtcNow,
                        SizeBytes = GetLong(item, "size"),
                        Owner = GetStr(item, "owner"),
                        Protected = item.TryGetProperty("protected", out var p) && p.ValueKind == JsonValueKind.True
                    });
                }
            }
        }
        catch
        {
            // Return partial or empty list if unreachable
        }

        return results.OrderByDescending(b => b.BackupTimeUtc).Take(200).ToList();
    }

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(ProxmoxNode node, CancellationToken ct)
    {
        var handler = new HttpClientHandler();
        if (node.IgnoreSslErrors)
            handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;

        var raw = node.Host.Trim();
        if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            raw = $"https://{raw}";
        var ub = new UriBuilder(raw);
        if (node.Port > 0 && ub.Uri.IsDefaultPort) ub.Port = node.Port;

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(ub.Uri.ToString().TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(12)
        };

        if (!string.IsNullOrWhiteSpace(node.ApiTokenId) && !string.IsNullOrWhiteSpace(node.ApiTokenSecret))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("PBSAPIToken", $"{node.ApiTokenId}:{node.ApiTokenSecret}");
            return client;
        }

        var form = new Dictionary<string, string>
        {
            ["username"] = string.IsNullOrWhiteSpace(node.Username) ? "root@pam" : node.Username.Trim(),
            ["password"] = node.Password ?? ""
        };
        using var resp = await client.PostAsync("api2/json/access/ticket", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"PBS auth failed (HTTP {(int)resp.StatusCode})");

        using var doc = JsonDocument.Parse(body);
        var ticket = doc.RootElement.GetProperty("data").GetProperty("ticket").GetString() ?? "";
        client.DefaultRequestHeaders.Add("Cookie", $"PBSAuthCookie={Uri.EscapeDataString(ticket)}");
        return client;
    }

    private static async Task PopulateVersionAsync(HttpClient client, ProxmoxNodeStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api2/json/version", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data)) return;
        var ver = GetStr(data, "version") ?? "";
        var rel = GetStr(data, "release");
        status.Version = string.IsNullOrWhiteSpace(rel) ? $"PBS {ver}" : $"PBS {ver}-{rel}";
    }

    private static async Task PopulateHostStatusAsync(HttpClient client, ProxmoxNodeStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api2/json/nodes/localhost/status", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var data)) return;

        status.CpuUsagePercent = Math.Round(GetDouble(data, "cpu") * 100.0, 1);
        status.UptimeSeconds = GetLong(data, "uptime");
        status.KernelVersion = GetStr(data, "kversion");

        if (data.TryGetProperty("cpuinfo", out var ci))
        {
            status.CpuCores = (int)GetLong(ci, "cpus");
            status.CpuModel = GetStr(ci, "model");
        }
        if (data.TryGetProperty("memory", out var mem))
        {
            status.MemoryTotalBytes = GetLong(mem, "total");
            status.MemoryUsedBytes = GetLong(mem, "used");
        }
        if (data.TryGetProperty("root", out var root))
        {
            status.RootFsTotalBytes = GetLong(root, "total");
            status.RootFsUsedBytes = GetLong(root, "used");
        }
    }

    private static async Task PopulateDatastoresAsync(HttpClient client, ProxmoxNodeStatus status, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api2/json/status/datastore-usage", ct);
        if (doc == null || !doc.RootElement.TryGetProperty("data", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return;

        foreach (var ds in arr.EnumerateArray())
        {
            var name = GetStr(ds, "store") ?? "datastore";
            var total = GetLong(ds, "total");
            var used = GetLong(ds, "used");
            var avail = GetLong(ds, "avail");
            var dedupLabel = "backup";

            if (ds.TryGetProperty("gc-status", out var gc))
            {
                var idxBytes = GetDouble(gc, "index-data-bytes");
                var diskBytes = GetDouble(gc, "disk-bytes");
                if (diskBytes > 0 && idxBytes > 0)
                    dedupLabel = $"backup · dedup {(idxBytes / diskBytes):F2}x";
            }

            status.Storages.Add(new ProxmoxStorageInfo
            {
                Storage = name,
                Type = GetStr(ds, "backend-type") ?? "pbs-datastore",
                Content = dedupLabel,
                TotalBytes = total > 0 ? total : used + avail,
                UsedBytes = used,
                AvailBytes = avail,
                Active = true
            });
        }
    }

    private static async Task<List<string>> ResolveDatastoresAsync(HttpClient client, string? preferred, CancellationToken ct)
    {
        var doc = await TryGetJsonAsync(client, "api2/json/config/datastore", ct);
        if (doc != null && doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            var names = arr.EnumerateArray().Select(d => GetStr(d, "name")).Where(n => !string.IsNullOrWhiteSpace(n)).Cast<string>().ToList();
            if (names.Any()) return names;
        }
        return !string.IsNullOrWhiteSpace(preferred) ? new List<string> { preferred.Trim() } : new List<string>();
    }

    private static async Task<JsonDocument?> TryGetJsonAsync(HttpClient client, string url, CancellationToken ct)
    {
        try
        {
            using var resp = await client.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        }
        catch { return null; }
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long GetLong(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static double GetDouble(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : 0;
}
