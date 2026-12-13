using System.Net.Http.Json;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;

namespace EazyHost.Infrastructure.Services;

public class HyperVApiService : IHyperVService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpClient CreateClient(ProxmoxNode node, TimeSpan? timeout = null)
    {
        var handler = new HttpClientHandler();
        if (node.IgnoreSslErrors)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

        var rawHost = (node.Host ?? string.Empty).Trim().TrimEnd('/');
        var hasScheme = rawHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        rawHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        var uriBuilder = new UriBuilder(hasScheme ? rawHost : $"http://{rawHost}");
        if (!rawHost.Contains($":{uriBuilder.Port}") && node.Port > 0 && uriBuilder.Uri.IsDefaultPort)
            uriBuilder.Port = node.Port;

        var client = new HttpClient(handler)
        {
            BaseAddress = uriBuilder.Uri,
            Timeout = timeout ?? TimeSpan.FromSeconds(60)
        };

        if (!string.IsNullOrWhiteSpace(node.ApiTokenSecret))
            client.DefaultRequestHeaders.Add("X-Api-Key", node.ApiTokenSecret);

        return client;
    }

    public async Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        try
        {
            using var client = CreateClient(node, TimeSpan.FromSeconds(15));
            var resp = await client.GetAsync("/api/v1/host/status", ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = (await resp.Content.ReadAsStringAsync(ct)).Trim();
                var detail = string.IsNullOrWhiteSpace(body) ? resp.ReasonPhrase : body;
                return new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = $"HTTP {(int)resp.StatusCode}: {detail}" };
            }

            var status = await resp.Content.ReadFromJsonAsync<ProxmoxNodeStatus>(JsonOpts, ct);
            return status ?? new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Empty response from Hyper-V Agent." };
        }
        catch (Exception ex)
        {
            return new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = ex.Message };
        }
    }

    public async Task<HyperVProvisionResponse> ProvisionVmAsync(ProxmoxNode node, HyperVProvisionRequest request, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(10));
        var resp = await client.PostAsJsonAsync("/api/v1/vms/provision", request, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Hyper-V provision failed ({(int)resp.StatusCode}): {body}");
        }

        return await resp.Content.ReadFromJsonAsync<HyperVProvisionResponse>(JsonOpts, ct)
            ?? throw new InvalidOperationException("Empty response from Hyper-V Agent provision endpoint.");
    }

    public async Task PowerActionAsync(ProxmoxNode node, string externalVmId, VmPowerAction action, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(45));
        var resp = await client.PostAsJsonAsync($"/api/v1/vms/{Uri.EscapeDataString(externalVmId)}/power", new { action = action.ToString() }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Hyper-V power action '{action}' failed ({(int)resp.StatusCode}): {body}");
        }
    }

    public async Task DeleteVmAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(2));
        var resp = await client.DeleteAsync($"/api/v1/vms/{Uri.EscapeDataString(externalVmId)}", ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Hyper-V delete failed ({(int)resp.StatusCode}): {body}");
        }
    }

    public async Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(15));
        var resp = await client.GetAsync($"/api/v1/vms/{Uri.EscapeDataString(externalVmId)}/stats", ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProxmoxVmStats>(JsonOpts, ct) ?? new ProxmoxVmStats();
    }

    public async Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(30));
        var resp = await client.GetAsync("/api/v1/vms", ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<List<ProxmoxClusterVmInfo>>(JsonOpts, ct) ?? new List<ProxmoxClusterVmInfo>();
    }
}
