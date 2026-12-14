using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public sealed class DockerAppService : IDockerAppService
{
    private readonly EazyHostDbContext _db;
    private readonly IDockerAgentService _agent;
    private readonly ISecretProtector _protector;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DockerAppService> _logger;

    public DockerAppService(
        EazyHostDbContext db,
        IDockerAgentService agent,
        ISecretProtector protector,
        IHttpClientFactory httpClientFactory,
        ILogger<DockerAppService> logger)
    {
        _db = db;
        _agent = agent;
        _protector = protector;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<List<ProxmoxNode>> GetAccessibleDockerHostsAsync(string userId, bool isSystemAdmin, CancellationToken ct = default)
    {
        var query = _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.DockerHost);

        if (!isSystemAdmin)
        {
            var allowedClusterIds = await _db.ClusterUserAccesses
                .Where(a => a.UserId == userId)
                .Select(a => a.ProxmoxClusterId)
                .ToListAsync(ct);

            query = query.Where(n => n.ProxmoxClusterId != null && allowedClusterIds.Contains(n.ProxmoxClusterId.Value));
        }

        return await query.OrderBy(n => n.Name).ToListAsync(ct);
    }

    public async Task<Dictionary<string, string>> BuildDeployDefaultsAsync(DockerAppTemplate template, ProxmoxNode? targetNode, CancellationToken ct = default)
    {
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        var reservedPorts = new HashSet<int>();

        foreach (var v in template.Variables.OrderBy(x => x.SortOrder))
        {
            if (v.Type == DockerAppVariableType.Secret && v.AutoGenerate)
            {
                defaults[v.Key] = ComposeHelper.GenerateSecret(24);
            }
            else if (v.Type == DockerAppVariableType.Port && targetNode != null)
            {
                var port = await SuggestFreePortAsync(targetNode, reservedPorts, ct);
                reservedPorts.Add(port);
                defaults[v.Key] = port.ToString();
            }
            else
            {
                defaults[v.Key] = v.DefaultValue ?? string.Empty;
            }
        }

        return defaults;
    }

    public async Task<int> SuggestFreePortAsync(ProxmoxNode node, HashSet<int>? reserved = null, CancellationToken ct = default)
    {
        var start = node.DockerPortRangeStart > 1024 ? node.DockerPortRangeStart : 10000;
        var end = node.DockerPortRangeEnd >= start ? node.DockerPortRangeEnd : 19999;

        var used = new HashSet<int>(reserved ?? Enumerable.Empty<int>());
        var dbPorts = await _db.DockerAppInstances
            .Where(i => i.DockerHostNodeId == node.Id && i.Status != DockerAppStatus.Deleted && i.AssignedPortsJson != null)
            .Select(i => i.AssignedPortsJson!)
            .ToListAsync(ct);

        foreach (var json in dbPorts)
        {
            foreach (var p in DeserializeIntList(json)) used.Add(p);
        }

        try
        {
            var hostStatus = await _agent.GetHostStatusAsync(node, ct);
            if (hostStatus.IsOnline)
            {
                foreach (var p in hostStatus.BoundPorts) used.Add(p);
            }
        }
        catch { }

        for (var port = start; port <= end; port++)
        {
            if (!used.Contains(port)) return port;
        }

        return start;
    }

    public Task<ParsedComposeResult> ParseComposeYamlAsync(string composeYaml) =>
        Task.FromResult(ComposeHelper.ParseCompose(composeYaml));

    public async Task<ParsedComposeResult> ImportComposeFromUrlAsync(string sourceUrl, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Source URL must be a valid HTTP or HTTPS URL.");

        var rawUrl = ComposeHelper.ConvertToRawComposeUrl(sourceUrl);
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        var yaml = await client.GetStringAsync(rawUrl, ct);
        if (string.IsNullOrWhiteSpace(yaml))
            throw new InvalidOperationException("Fetched compose file is empty.");

        return ComposeHelper.ParseCompose(yaml);
    }

    public string RenderComposePreview(
        string baseComposeYaml,
        ProxmoxNode? node,
        string stackSlug,
        bool proxyEnabled,
        string? domainName,
        string? primaryService,
        int? primaryContainerPort) =>
        ComposeHelper.InjectReverseProxy(baseComposeYaml, node, ComposeHelper.NormalizeSlug(stackSlug), proxyEnabled, domainName, primaryService, primaryContainerPort);

    public async Task<DockerAppInstance> DeployAppAsync(DeployDockerAppRequest request, string userId, CancellationToken ct = default)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == request.DockerHostNodeId && n.HypervisorType == HypervisorType.DockerHost, ct)
            ?? throw new InvalidOperationException("Target Docker Host node not found.");

        DockerAppTemplate? template = null;
        if (request.TemplateId.HasValue)
        {
            template = await _db.DockerAppTemplates
                .Include(t => t.Variables)
                .FirstOrDefaultAsync(t => t.Id == request.TemplateId.Value, ct)
                ?? throw new InvalidOperationException("Selected DockerApp template not found.");
        }

        var baseCompose = !string.IsNullOrWhiteSpace(request.CustomComposeYaml)
            ? request.CustomComposeYaml
            : template?.ComposeYaml ?? throw new InvalidOperationException("Compose YAML is required.");

        var slug = await EnsureUniqueStackSlugAsync(node.Id, request.StackSlug ?? request.Name, ct);
        var finalCompose = RenderComposePreview(baseCompose, node, slug, request.ProxyEnabled, request.DomainName, template?.DefaultServiceName, template?.DefaultContainerPort);

        var envVars = MergeAutoGeneratedEnv(template, request.EnvVars);
        var assignedPorts = ExtractAssignedPorts(template, envVars);

        var instance = new DockerAppInstance
        {
            ProjectId = request.ProjectId,
            DockerHostNodeId = node.Id,
            TemplateId = template?.Id,
            RegistryId = request.RegistryId ?? template?.DefaultRegistryId,
            DeployedByUserId = userId,
            Name = request.Name.Trim(),
            StackSlug = slug,
            Status = DockerAppStatus.Deploying,
            ComposeYamlSnapshot = finalCompose,
            EncryptedEnvJson = _protector.Protect(JsonSerializer.Serialize(envVars)),
            ExtraEnvRaw = request.ExtraEnvRaw,
            AssignedPortsJson = JsonSerializer.Serialize(assignedPorts),
            ProxyEnabled = request.ProxyEnabled,
            DomainName = string.IsNullOrWhiteSpace(request.DomainName) ? null : request.DomainName.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var job = new DockerAppJob
        {
            DockerAppInstanceId = instance.Id,
            Action = DockerAppJobAction.Deploy,
            Status = ProvisioningJobStatus.Running,
            TriggeredByUserId = userId
        };

        _db.DockerAppInstances.Add(instance);
        _db.DockerAppJobs.Add(job);
        await _db.SaveChangesAsync(ct);

        var registries = await BuildRegistryAuthsAsync(instance.RegistryId, ct);
        var agentResult = await ExecuteSafeAgentCallAsync(() => _agent.DeployStackAsync(node, new DockerAgentDeployRequest
        {
            StackSlug = slug,
            ComposeYaml = finalCompose,
            EnvVars = envVars,
            ExtraEnvRaw = request.ExtraEnvRaw,
            StacksBasePath = node.DockerStacksPath,
            Registries = registries,
            PullImages = true
        }, ct));

        ApplyJobAndInstanceResult(instance, job, agentResult, isDeploy: true);
        await _db.SaveChangesAsync(ct);
        return instance;
    }

    public async Task<DockerAgentCommandResult> ExecuteActionAsync(Guid instanceId, DockerAppJobAction action, string userId, CancellationToken ct = default)
    {
        var instance = await LoadInstanceAsync(instanceId, ct);
        var job = new DockerAppJob
        {
            DockerAppInstanceId = instance.Id,
            Action = action,
            Status = ProvisioningJobStatus.Running,
            TriggeredByUserId = userId
        };
        _db.DockerAppJobs.Add(job);
        await _db.SaveChangesAsync(ct);

        var actionName = action switch
        {
            DockerAppJobAction.Start => "start",
            DockerAppJobAction.Stop => "stop",
            DockerAppJobAction.Restart => "restart",
            DockerAppJobAction.Upgrade => "pull-redeploy",
            _ => throw new InvalidOperationException($"Unsupported action '{action}'.")
        };

        var registries = action == DockerAppJobAction.Upgrade
            ? await BuildRegistryAuthsAsync(instance.RegistryId, ct)
            : new List<DockerAgentRegistryAuth>();

        var result = await ExecuteSafeAgentCallAsync(() => _agent.StackActionAsync(instance.DockerHostNode, instance.StackSlug, new DockerAgentStackActionRequest
        {
            Action = actionName,
            StacksBasePath = instance.DockerHostNode.DockerStacksPath,
            Registries = registries
        }, ct));

        ApplyJobAndInstanceResult(instance, job, result, isDeploy: false);
        await _db.SaveChangesAsync(ct);
        return result;
    }

    public async Task<DockerAgentCommandResult> UpdateConfigAndApplyAsync(Guid instanceId, UpdateDockerAppConfigRequest request, string userId, CancellationToken ct = default)
    {
        var instance = await LoadInstanceAsync(instanceId, ct);
        var existingEnv = DecryptEnvVars(instance);

        var mergedEnv = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in request.EnvVars)
        {
            var isSecret = instance.Template?.Variables.Any(v => v.Key == kv.Key && v.Type == DockerAppVariableType.Secret) == true;
            if (isSecret && string.IsNullOrEmpty(kv.Value) && existingEnv.TryGetValue(kv.Key, out var kept))
                mergedEnv[kv.Key] = kept;
            else
                mergedEnv[kv.Key] = kv.Value ?? string.Empty;
        }

        var composeToDeploy = !string.IsNullOrWhiteSpace(request.ComposeYaml)
            ? request.ComposeYaml
            : instance.ComposeYamlSnapshot;

        instance.RegistryId = request.RegistryId;
        instance.ProxyEnabled = request.ProxyEnabled;
        instance.DomainName = string.IsNullOrWhiteSpace(request.DomainName) ? null : request.DomainName.Trim();
        instance.ComposeYamlSnapshot = composeToDeploy;
        instance.EncryptedEnvJson = _protector.Protect(JsonSerializer.Serialize(mergedEnv));
        instance.ExtraEnvRaw = request.ExtraEnvRaw;
        instance.AssignedPortsJson = JsonSerializer.Serialize(ExtractAssignedPorts(instance.Template, mergedEnv));
        instance.UpdatedAt = DateTime.UtcNow;

        var job = new DockerAppJob
        {
            DockerAppInstanceId = instance.Id,
            Action = DockerAppJobAction.ApplyConfig,
            Status = ProvisioningJobStatus.Running,
            TriggeredByUserId = userId
        };
        _db.DockerAppJobs.Add(job);
        await _db.SaveChangesAsync(ct);

        var registries = await BuildRegistryAuthsAsync(instance.RegistryId, ct);
        var result = await ExecuteSafeAgentCallAsync(() => _agent.DeployStackAsync(instance.DockerHostNode, new DockerAgentDeployRequest
        {
            StackSlug = instance.StackSlug,
            ComposeYaml = composeToDeploy,
            EnvVars = mergedEnv,
            ExtraEnvRaw = request.ExtraEnvRaw,
            StacksBasePath = instance.DockerHostNode.DockerStacksPath,
            Registries = registries,
            PullImages = false
        }, ct));

        ApplyJobAndInstanceResult(instance, job, result, isDeploy: false);
        await _db.SaveChangesAsync(ct);
        return result;
    }

    public async Task<DockerAgentLogsResponse> GetLogsAsync(Guid instanceId, string? service = null, int tail = 200, CancellationToken ct = default)
    {
        var instance = await LoadInstanceAsync(instanceId, ct);
        return await _agent.GetStackLogsAsync(instance.DockerHostNode, instance.StackSlug, service, tail, ct);
    }

    public async Task<DockerAgentStackInfo?> SyncInstanceStatusAsync(Guid instanceId, CancellationToken ct = default)
    {
        var instance = await LoadInstanceAsync(instanceId, ct);
        try
        {
            var stack = await _agent.GetStackAsync(instance.DockerHostNode, instance.StackSlug, ct);
            if (stack != null)
            {
                instance.Status = MapStackStatus(stack.Status);
                if (stack.BoundPorts.Count > 0)
                    instance.AssignedPortsJson = JsonSerializer.Serialize(stack.BoundPorts);
                instance.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
            return stack;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not sync stack status for {Slug}", instance.StackSlug);
            return null;
        }
    }

    public async Task<DockerAgentCommandResult> UninstallAppAsync(Guid instanceId, bool removeVolumes, string userId, CancellationToken ct = default)
    {
        var instance = await LoadInstanceAsync(instanceId, ct);
        instance.Status = DockerAppStatus.Deleting;
        var job = new DockerAppJob
        {
            DockerAppInstanceId = instance.Id,
            Action = DockerAppJobAction.Uninstall,
            Status = ProvisioningJobStatus.Running,
            TriggeredByUserId = userId
        };
        _db.DockerAppJobs.Add(job);
        await _db.SaveChangesAsync(ct);

        var result = await ExecuteSafeAgentCallAsync(() => _agent.DeleteStackAsync(instance.DockerHostNode, instance.StackSlug, removeVolumes, ct));

        job.Status = result.Success ? ProvisioningJobStatus.Completed : ProvisioningJobStatus.Failed;
        job.OutputLog = result.Output;
        job.ErrorMessage = result.ErrorMessage;
        job.CompletedAt = DateTime.UtcNow;

        if (result.Success)
        {
            instance.Status = DockerAppStatus.Deleted;
            instance.StackSlug = $"{instance.StackSlug}-del-{DateTime.UtcNow:yyyyMMddHHmmss}";
            instance.LastError = null;
        }
        else
        {
            instance.Status = DockerAppStatus.Error;
            instance.LastError = result.ErrorMessage;
        }

        instance.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return result;
    }

    public Dictionary<string, string> DecryptEnvVars(DockerAppInstance instance)
    {
        if (string.IsNullOrWhiteSpace(instance.EncryptedEnvJson))
            return new Dictionary<string, string>(StringComparer.Ordinal);

        var json = _protector.Unprotect(instance.EncryptedEnvJson);
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private async Task<DockerAppInstance> LoadInstanceAsync(Guid instanceId, CancellationToken ct) =>
        await _db.DockerAppInstances
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template).ThenInclude(t => t!.Variables)
            .Include(i => i.Registry)
            .FirstOrDefaultAsync(i => i.Id == instanceId && i.Status != DockerAppStatus.Deleted, ct)
        ?? throw new InvalidOperationException("DockerApp instance not found.");

    private async Task<string> EnsureUniqueStackSlugAsync(Guid nodeId, string rawName, CancellationToken ct)
    {
        var baseSlug = ComposeHelper.NormalizeSlug(rawName);
        var slug = baseSlug;
        var suffix = 2;
        while (await _db.DockerAppInstances.AnyAsync(i => i.DockerHostNodeId == nodeId && i.StackSlug == slug, ct))
        {
            slug = $"{baseSlug}-{suffix++}";
        }
        return slug;
    }

    private async Task<List<DockerAgentRegistryAuth>> BuildRegistryAuthsAsync(Guid? registryId, CancellationToken ct)
    {
        if (!registryId.HasValue) return new List<DockerAgentRegistryAuth>();
        var reg = await _db.DockerRegistries.FirstOrDefaultAsync(r => r.Id == registryId.Value && r.IsActive, ct);
        if (reg == null) return new List<DockerAgentRegistryAuth>();

        return
        [
            new DockerAgentRegistryAuth
            {
                ServerUrl = reg.ServerUrl,
                Username = reg.Username,
                Password = _protector.Unprotect(reg.EncryptedPassword)
            }
        ];
    }

    private static Dictionary<string, string> MergeAutoGeneratedEnv(DockerAppTemplate? template, Dictionary<string, string> supplied)
    {
        var merged = new Dictionary<string, string>(supplied, StringComparer.Ordinal);
        if (template == null) return merged;

        foreach (var v in template.Variables)
        {
            if (!merged.TryGetValue(v.Key, out var val) || string.IsNullOrWhiteSpace(val))
            {
                if (v.Type == DockerAppVariableType.Secret && v.AutoGenerate)
                    merged[v.Key] = ComposeHelper.GenerateSecret(24);
                else if (v.DefaultValue != null)
                    merged[v.Key] = v.DefaultValue;
            }
        }
        return merged;
    }

    private static List<int> ExtractAssignedPorts(DockerAppTemplate? template, Dictionary<string, string> envVars)
    {
        var ports = new HashSet<int>();
        var portKeys = template?.Variables
            .Where(v => v.Type == DockerAppVariableType.Port)
            .Select(v => v.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in envVars)
        {
            if ((portKeys.Contains(kv.Key) || kv.Key.Contains("PORT", StringComparison.OrdinalIgnoreCase)) &&
                int.TryParse(kv.Value, out var p) && p > 0 && p <= 65535)
            {
                ports.Add(p);
            }
        }
        return ports.OrderBy(p => p).ToList();
    }

    private static async Task<DockerAgentCommandResult> ExecuteSafeAgentCallAsync(Func<Task<DockerAgentCommandResult>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex)
        {
            return new DockerAgentCommandResult { Success = false, ExitCode = -1, ErrorMessage = ex.Message };
        }
    }

    private static void ApplyJobAndInstanceResult(DockerAppInstance instance, DockerAppJob job, DockerAgentCommandResult result, bool isDeploy)
    {
        job.Status = result.Success ? ProvisioningJobStatus.Completed : ProvisioningJobStatus.Failed;
        job.OutputLog = result.Output;
        job.ErrorMessage = result.ErrorMessage;
        job.CompletedAt = DateTime.UtcNow;

        if (result.Success)
        {
            instance.Status = result.Stack != null ? MapStackStatus(result.Stack.Status) : DockerAppStatus.Running;
            instance.LastError = null;
            if (isDeploy) instance.DeployedAtUtc = DateTime.UtcNow;
            if (result.Stack?.BoundPorts.Count > 0)
                instance.AssignedPortsJson = JsonSerializer.Serialize(result.Stack.BoundPorts);
        }
        else
        {
            instance.Status = DockerAppStatus.Error;
            instance.LastError = result.ErrorMessage;
        }
        instance.UpdatedAt = DateTime.UtcNow;
    }

    private static DockerAppStatus MapStackStatus(string? status) => (status ?? string.Empty).ToLowerInvariant() switch
    {
        "running" => DockerAppStatus.Running,
        "partial" => DockerAppStatus.Partial,
        "stopped" => DockerAppStatus.Stopped,
        _ => DockerAppStatus.Stopped
    };

    private static List<int> DeserializeIntList(string json)
    {
        try { return JsonSerializer.Deserialize<List<int>>(json) ?? new(); }
        catch { return new(); }
    }
}

