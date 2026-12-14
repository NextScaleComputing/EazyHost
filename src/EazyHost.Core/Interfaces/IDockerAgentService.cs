using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IDockerAgentService
{
    Task<DockerAgentHostStatus> GetHostStatusAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<List<DockerAgentStackInfo>> ListStacksAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<DockerAgentStackInfo?> GetStackAsync(ProxmoxNode node, string slug, CancellationToken ct = default);
    Task<DockerAgentCommandResult> DeployStackAsync(ProxmoxNode node, DockerAgentDeployRequest request, CancellationToken ct = default);
    Task<DockerAgentCommandResult> StackActionAsync(ProxmoxNode node, string slug, DockerAgentStackActionRequest request, CancellationToken ct = default);
    Task<DockerAgentLogsResponse> GetStackLogsAsync(ProxmoxNode node, string slug, string? service = null, int tail = 200, CancellationToken ct = default);
    Task<DockerAgentCommandResult> DeleteStackAsync(ProxmoxNode node, string slug, bool removeVolumes = false, CancellationToken ct = default);
}

