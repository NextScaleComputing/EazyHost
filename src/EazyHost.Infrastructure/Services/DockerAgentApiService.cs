using System.Net.Http.Json;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public sealed class DockerAgentApiService : IDockerAgentService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly ILogger<DockerAgentApiService> _logger;

    public DockerAgentApiService(ILogger<DockerAgentApiService> logger)
    {
        _logger = logger;
    }

    public async Task<DockerAgentHostStatus> GetHostStatusAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        try
        {
            using var client = CreateClient(node, TimeSpan.FromSeconds(20));
            var resp = await client.GetAsync("api/v1/host/status", ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                return new DockerAgentHostStatus { IsOnline = false, ErrorMessage = $"HTTP {(int)resp.StatusCode}: {err}" };
            }

            return await resp.Content.ReadFromJsonAsync<DockerAgentHostStatus>(JsonOpts, ct)
                ?? new DockerAgentHostStatus { IsOnline = false, ErrorMessage = "Empty agent response." };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DockerAgent status check failed for {Node}", node.Name);
            return new DockerAgentHostStatus { IsOnline = false, ErrorMessage = ex.Message };
        }
    }

    public async Task<List<DockerAgentStackInfo>> ListStacksAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(30));
        var resp = await client.GetAsync("api/v1/stacks", ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<List<DockerAgentStackInfo>>(JsonOpts, ct) ?? new();
    }

    public async Task<DockerAgentStackInfo?> GetStackAsync(ProxmoxNode node, string slug, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(25));
        var resp = await client.GetAsync($"api/v1/stacks/{Uri.EscapeDataString(slug)}", ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<DockerAgentStackInfo>(JsonOpts, ct);
    }

    public async Task<DockerAgentCommandResult> DeployStackAsync(ProxmoxNode node, DockerAgentDeployRequest request, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(6));
        request.StacksBasePath ??= node.DockerStacksPath;
        var resp = await client.PostAsJsonAsync($"api/v1/stacks/{Uri.EscapeDataString(request.StackSlug)}/deploy", request, JsonOpts, ct);
        return await ReadCommandResultAsync(resp, ct);
    }

    public async Task<DockerAgentCommandResult> StackActionAsync(ProxmoxNode node, string slug, DockerAgentStackActionRequest request, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(6));
        request.StacksBasePath ??= node.DockerStacksPath;
        var resp = await client.PostAsJsonAsync($"api/v1/stacks/{Uri.EscapeDataString(slug)}/action", request, JsonOpts, ct);
        return await ReadCommandResultAsync(resp, ct);
    }

    public async Task<DockerAgentLogsResponse> GetStackLogsAsync(ProxmoxNode node, string slug, string? service = null, int tail = 200, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(30));
        var qs = $"tail={Math.Clamp(tail, 10, 2000)}&stacksBasePath={Uri.EscapeDataString(node.DockerStacksPath)}";
        if (!string.IsNullOrWhiteSpace(service))
            qs += $"&service={Uri.EscapeDataString(service)}";

        var resp = await client.GetAsync($"api/v1/stacks/{Uri.EscapeDataString(slug)}/logs?{qs}", ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<DockerAgentLogsResponse>(JsonOpts, ct)
            ?? new DockerAgentLogsResponse { Slug = slug, Service = service };
    }

    public async Task<DockerAgentCommandResult> DeleteStackAsync(ProxmoxNode node, string slug, bool removeVolumes = false, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(3));
        var qs = $"removeVolumes={removeVolumes.ToString().ToLowerInvariant()}&stacksBasePath={Uri.EscapeDataString(node.DockerStacksPath)}";
        var resp = await client.DeleteAsync($"api/v1/stacks/{Uri.EscapeDataString(slug)}?{qs}", ct);
        return await ReadCommandResultAsync(resp, ct);
    }

    private static HttpClient CreateClient(ProxmoxNode node, TimeSpan timeout)
    {
        var handler = new HttpClientHandler();
        if (node.IgnoreSslErrors)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

        var baseUrl = ResolveAgentBaseUrl(node);
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUrl + "/"),
            Timeout = timeout
        };

        if (!string.IsNullOrWhiteSpace(node.ApiTokenSecret))
            client.DefaultRequestHeaders.Add("X-Api-Key", node.ApiTokenSecret.Trim());

        return client;
    }

    private static string ResolveAgentBaseUrl(ProxmoxNode node)
    {
        var explicitUrl = node.DockerAgentUrl?.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(explicitUrl))
        {
            return explicitUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   explicitUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? explicitUrl
                : $"http://{explicitUrl}";
        }

        var rawHost = node.Host.Trim().TrimEnd('/');
        if (rawHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            rawHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return rawHost;
        }

        var port = node.Port > 0 ? node.Port : 8543;
        var scheme = port is 443 or 8443 or 9443 ? "https" : "http";
        return $"{scheme}://{rawHost}:{port}";
    }

    private static async Task<DockerAgentCommandResult> ReadCommandResultAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var raw = await resp.Content.ReadAsStringAsync(ct);
        try
        {
            var parsed = JsonSerializer.Deserialize<DockerAgentCommandResult>(raw, JsonOpts);
            if (parsed != null) return parsed;
        }
        catch { }

        return new DockerAgentCommandResult
        {
            Success = resp.IsSuccessStatusCode,
            ExitCode = resp.IsSuccessStatusCode ? 0 : (int)resp.StatusCode,
            Output = raw,
            ErrorMessage = resp.IsSuccessStatusCode ? null : $"HTTP {(int)resp.StatusCode}: {raw}"
        };
    }
}

