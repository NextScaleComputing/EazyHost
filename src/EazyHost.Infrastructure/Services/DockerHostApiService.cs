using System.Text;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public class DockerHostApiService : IDockerHostService
{
    private readonly ILogger<DockerHostApiService> _logger;

    public DockerHostApiService(ILogger<DockerHostApiService> logger)
    {
        _logger = logger;
    }

    private static bool IsPortainerNode(ProxmoxNode node) =>
        !string.IsNullOrWhiteSpace(node.ApiTokenSecret) &&
        string.IsNullOrWhiteSpace(node.DockerAgentUrl) &&
        node.Port != 8543;

    private static int GetPortainerEndpointId(ProxmoxNode node)
    {
        var raw = (node.NodeName ?? "").Replace("portainer:", "", StringComparison.OrdinalIgnoreCase).Trim();
        return int.TryParse(raw, out var id) && id > 0 ? id : 1;
    }

    private static HttpClient CreateClient(ProxmoxNode node, TimeSpan? timeout = null)
    {
        var handler = new HttpClientHandler();
        if (node.IgnoreSslErrors)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

        var rawHost = node.Host.Trim().TrimEnd('/');
        string baseUrl;
        if (rawHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            rawHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = rawHost;
        }
        else
        {
            var scheme = IsPortainerNode(node) || node.Port is 9443 or 2376 or 443 ? "https" : "http";
            baseUrl = $"{scheme}://{rawHost}:{node.Port}";
        }

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUrl + "/"),
            Timeout = timeout ?? TimeSpan.FromSeconds(25)
        };

        if (IsPortainerNode(node))
            client.DefaultRequestHeaders.Add("X-API-Key", node.ApiTokenSecret!.Trim());

        return client;
    }

    private static string DockerPath(ProxmoxNode node, string relativePath)
    {
        var path = relativePath.TrimStart('/');
        return IsPortainerNode(node)
            ? $"api/endpoints/{GetPortainerEndpointId(node)}/docker/{path}"
            : path;
    }

    public async Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        try
        {
            using var client = CreateClient(node);
            var resp = await client.GetAsync(DockerPath(node, "info"), ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ProxmoxNodeStatus
                {
                    IsOnline = false,
                    ErrorMessage = $"HTTP {(int)resp.StatusCode}: {resp.ReasonPhrase}"
                };
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var version = ReadStr(root, "ServerVersion");
            var os = ReadStr(root, "OperatingSystem");
            var arch = ReadStr(root, "Architecture");
            var running = ReadInt(root, "ContainersRunning");
            var total = ReadInt(root, "Containers");

            return new ProxmoxNodeStatus
            {
                IsOnline = true,
                Version = $"Docker {version}",
                CpuCores = ReadInt(root, "NCPU"),
                CpuModel = $"{os} ({arch}) · {running}/{total} containers",
                MemoryTotalBytes = ReadLong(root, "MemTotal"),
                KernelVersion = ReadStr(root, "KernelVersion")
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to connect to Docker host {Name} ({Host}:{Port})", node.Name, node.Host, node.Port);
            return new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = ex.Message };
        }
    }

    public async Task<DockerHostOverview> GetOverviewAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        var overview = new DockerHostOverview
        {
            IsPortainer = IsPortainerNode(node),
            PortainerEndpointId = GetPortainerEndpointId(node)
        };

        try
        {
            using var client = CreateClient(node);
            var infoResp = await client.GetAsync(DockerPath(node, "info"), ct);
            var infoBody = await infoResp.Content.ReadAsStringAsync(ct);
            if (!infoResp.IsSuccessStatusCode)
            {
                overview.ErrorMessage = $"HTTP {(int)infoResp.StatusCode}: {infoResp.ReasonPhrase}";
                return overview;
            }

            using (var doc = JsonDocument.Parse(infoBody))
            {
                var r = doc.RootElement;
                overview.IsOnline = true;
                overview.ServerName = ReadStr(r, "Name");
                overview.DockerVersion = ReadStr(r, "ServerVersion");
                overview.OperatingSystem = ReadStr(r, "OperatingSystem");
                overview.KernelVersion = ReadStr(r, "KernelVersion");
                overview.Architecture = ReadStr(r, "Architecture");
                overview.CpuCores = ReadInt(r, "NCPU");
                overview.MemoryTotalBytes = ReadLong(r, "MemTotal");
                overview.ContainersRunning = ReadInt(r, "ContainersRunning");
                overview.ContainersPaused = ReadInt(r, "ContainersPaused");
                overview.ContainersStopped = ReadInt(r, "ContainersStopped");
                overview.ImagesCount = ReadInt(r, "Images");
            }

            overview.Containers = await FetchContainersAsync(client, node, ct);
            var usedImages = overview.Containers.Select(c => c.Image).ToHashSet(StringComparer.OrdinalIgnoreCase);
            overview.Images = await FetchImagesAsync(client, node, usedImages, ct);
            overview.Stacks = BuildStacks(overview.Containers);

            if (overview.IsPortainer)
                await EnrichPortainerStacksAsync(client, overview, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load Docker overview for {Name}", node.Name);
            overview.ErrorMessage = ex.Message;
        }

        return overview;
    }

    public async Task ContainerActionAsync(ProxmoxNode node, string containerId, string action, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromSeconds(45));
        var cid = Uri.EscapeDataString(containerId.Trim());
        HttpResponseMessage resp = action.ToLowerInvariant() switch
        {
            "start" => await client.PostAsync(DockerPath(node, $"containers/{cid}/start"), null, ct),
            "stop" => await client.PostAsync(DockerPath(node, $"containers/{cid}/stop?t=10"), null, ct),
            "restart" => await client.PostAsync(DockerPath(node, $"containers/{cid}/restart?t=10"), null, ct),
            "remove" => await client.DeleteAsync(DockerPath(node, $"containers/{cid}?force=1"), ct),
            _ => throw new ArgumentException($"Unsupported container action '{action}'.")
        };

        if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 304)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Docker {action} failed ({resp.StatusCode}): {body}");
        }
    }

    public async Task<string> GetContainerLogsAsync(ProxmoxNode node, string containerId, int tail = 200, CancellationToken ct = default)
    {
        using var client = CreateClient(node);
        var cid = Uri.EscapeDataString(containerId.Trim());
        var clamped = Math.Clamp(tail, 20, 1000);
        var resp = await client.GetAsync(DockerPath(node, $"containers/{cid}/logs?stdout=1&stderr=1&timestamps=1&tail={clamped}"), ct);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Docker logs failed ({resp.StatusCode}): {Encoding.UTF8.GetString(bytes)}");

        return DecodeDockerLogStream(bytes);
    }

    public async Task PullImageAsync(ProxmoxNode node, string imageName, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(3));
        var resp = await client.PostAsync(DockerPath(node, $"images/create?fromImage={Uri.EscapeDataString(imageName.Trim())}"), null, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Docker pull failed ({resp.StatusCode}): {body}");
    }

    public async Task<long> PruneImagesAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        using var client = CreateClient(node, TimeSpan.FromMinutes(2));
        var resp = await client.PostAsync(DockerPath(node, "images/prune"), null, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Docker image prune failed ({resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        return ReadLong(doc.RootElement, "SpaceReclaimed");
    }

    public async Task<int> RestartStackAsync(ProxmoxNode node, string stackName, CancellationToken ct = default)
    {
        var overview = await GetOverviewAsync(node, ct);
        var targets = overview.Containers
            .Where(c => string.Equals(c.StackName, stackName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var c in targets)
            await ContainerActionAsync(node, c.Id, "restart", ct);

        return targets.Count;
    }

    private static async Task<List<DockerContainerInfo>> FetchContainersAsync(HttpClient client, ProxmoxNode node, CancellationToken ct)
    {
        var list = new List<DockerContainerInfo>();
        var resp = await client.GetAsync(DockerPath(node, "containers/json?all=1"), ct);
        if (!resp.IsSuccessStatusCode) return list;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var names = item.TryGetProperty("Names", out var np) && np.ValueKind == JsonValueKind.Array
                ? np.EnumerateArray().Select(x => (x.GetString() ?? "").TrimStart('/')).FirstOrDefault() ?? ""
                : "";
            var createdUnix = ReadLong(item, "Created");
            string? stack = null;
            string? svc = null;
            if (item.TryGetProperty("Labels", out var labels) && labels.ValueKind == JsonValueKind.Object)
            {
                if (labels.TryGetProperty("com.docker.compose.project", out var sp)) stack = sp.GetString();
                if (labels.TryGetProperty("com.docker.compose.service", out var svp)) svc = svp.GetString();
            }

            list.Add(new DockerContainerInfo
            {
                Id = ReadStr(item, "Id"),
                Name = names,
                Image = ReadStr(item, "Image"),
                State = ReadStr(item, "State"),
                Status = ReadStr(item, "Status"),
                Ports = FormatPorts(item),
                StackName = stack,
                ServiceName = svc,
                CreatedUtc = createdUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds(createdUnix).UtcDateTime : null
            });
        }

        return list
            .OrderByDescending(c => c.State.Equals("running", StringComparison.OrdinalIgnoreCase))
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<List<DockerImageInfo>> FetchImagesAsync(HttpClient client, ProxmoxNode node, HashSet<string> usedImages, CancellationToken ct)
    {
        var list = new List<DockerImageInfo>();
        var resp = await client.GetAsync(DockerPath(node, "images/json"), ct);
        if (!resp.IsSuccessStatusCode) return list;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var tags = new List<string>();
            if (item.TryGetProperty("RepoTags", out var tp) && tp.ValueKind == JsonValueKind.Array)
                tags.AddRange(tp.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => !string.IsNullOrWhiteSpace(x)));
            if (tags.Count == 0) tags.Add("<none>:<none>");

            var createdUnix = ReadLong(item, "Created");
            list.Add(new DockerImageInfo
            {
                Id = ReadStr(item, "Id"),
                RepoTags = tags,
                SizeBytes = ReadLong(item, "Size"),
                CreatedUtc = createdUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds(createdUnix).UtcDateTime : null,
                InUse = tags.Any(t => usedImages.Contains(t))
            });
        }

        return list.OrderByDescending(i => i.SizeBytes).ToList();
    }

    private static List<DockerStackInfo> BuildStacks(List<DockerContainerInfo> containers) =>
        containers
            .Where(c => !string.IsNullOrWhiteSpace(c.StackName))
            .GroupBy(c => c.StackName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new DockerStackInfo
            {
                Name = g.Key,
                Source = "Compose",
                TotalContainers = g.Count(),
                RunningContainers = g.Count(c => c.State.Equals("running", StringComparison.OrdinalIgnoreCase)),
                ContainerIds = g.Select(c => c.Id).ToList()
            })
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static async Task EnrichPortainerStacksAsync(HttpClient client, DockerHostOverview overview, CancellationToken ct)
    {
        try
        {
            var resp = await client.GetAsync("api/stacks", ct);
            if (!resp.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var st in doc.RootElement.EnumerateArray())
            {
                if (ReadInt(st, "EndpointId") != overview.PortainerEndpointId) continue;
                var name = ReadStr(st, "Name");
                var id = ReadInt(st, "Id");
                var existing = overview.Stacks.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.PortainerStackId = id;
                    existing.Source = "Portainer";
                }
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    overview.Stacks.Add(new DockerStackInfo { Name = name, PortainerStackId = id, Source = "Portainer" });
                }
            }
        }
        catch { /* non-fatal */ }
    }

    private static string FormatPorts(JsonElement item)
    {
        if (!item.TryGetProperty("Ports", out var ports) || ports.ValueKind != JsonValueKind.Array)
            return "";
        var formatted = new List<string>();
        foreach (var p in ports.EnumerateArray())
        {
            var priv = ReadInt(p, "PrivatePort");
            var pub = ReadInt(p, "PublicPort");
            var type = ReadStr(p, "Type");
            if (pub > 0) formatted.Add($"{pub}->{priv}/{type}");
            else if (priv > 0) formatted.Add($"{priv}/{type}");
        }
        return string.Join(", ", formatted.Distinct().Take(4));
    }

    private static string DecodeDockerLogStream(byte[] data)
    {
        if (data.Length < 8 || (data[0] is not (1 or 2) || data[1] != 0 || data[2] != 0 || data[3] != 0))
            return Encoding.UTF8.GetString(data);

        var sb = new StringBuilder(data.Length);
        var offset = 0;
        while (offset + 8 <= data.Length)
        {
            var frameLen = (data[offset + 4] << 24) | (data[offset + 5] << 16) | (data[offset + 6] << 8) | data[offset + 7];
            offset += 8;
            if (frameLen < 0 || offset + frameLen > data.Length) break;
            sb.Append(Encoding.UTF8.GetString(data, offset, frameLen));
            offset += frameLen;
        }
        return sb.ToString();
    }

    private static string ReadStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static int ReadInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

    private static long ReadLong(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0;
}
