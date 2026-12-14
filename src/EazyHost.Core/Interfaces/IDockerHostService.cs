using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IDockerHostService
{
    Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<DockerHostOverview> GetOverviewAsync(ProxmoxNode node, CancellationToken ct = default);
    Task ContainerActionAsync(ProxmoxNode node, string containerId, string action, CancellationToken ct = default);
    Task<string> GetContainerLogsAsync(ProxmoxNode node, string containerId, int tail = 200, CancellationToken ct = default);
    Task PullImageAsync(ProxmoxNode node, string imageName, CancellationToken ct = default);
    Task<long> PruneImagesAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<int> RestartStackAsync(ProxmoxNode node, string stackName, CancellationToken ct = default);
}
