using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IDockerAppService
{
    Task<List<ProxmoxNode>> GetAccessibleDockerHostsAsync(string userId, bool isSystemAdmin, CancellationToken ct = default);
    Task<Dictionary<string, string>> BuildDeployDefaultsAsync(DockerAppTemplate template, ProxmoxNode? targetNode, CancellationToken ct = default);
    Task<int> SuggestFreePortAsync(ProxmoxNode node, HashSet<int>? reserved = null, CancellationToken ct = default);
    Task<ParsedComposeResult> ParseComposeYamlAsync(string composeYaml);
    Task<ParsedComposeResult> ImportComposeFromUrlAsync(string sourceUrl, CancellationToken ct = default);
    string RenderComposePreview(string baseComposeYaml, ProxmoxNode? node, string stackSlug, bool proxyEnabled, string? domainName, string? primaryService, int? primaryContainerPort);

    Task<DockerAppInstance> DeployAppAsync(DeployDockerAppRequest request, string userId, CancellationToken ct = default);
    Task<DockerAgentCommandResult> ExecuteActionAsync(Guid instanceId, DockerAppJobAction action, string userId, CancellationToken ct = default);
    Task<DockerAgentCommandResult> UpdateConfigAndApplyAsync(Guid instanceId, UpdateDockerAppConfigRequest request, string userId, CancellationToken ct = default);
    Task<DockerAgentLogsResponse> GetLogsAsync(Guid instanceId, string? service = null, int tail = 200, CancellationToken ct = default);
    Task<DockerAgentStackInfo?> SyncInstanceStatusAsync(Guid instanceId, CancellationToken ct = default);
    Task<DockerAgentCommandResult> UninstallAppAsync(Guid instanceId, bool removeVolumes, string userId, CancellationToken ct = default);

    Dictionary<string, string> DecryptEnvVars(DockerAppInstance instance);
}

