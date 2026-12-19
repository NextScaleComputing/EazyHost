using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class DockerHostController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IDockerHostService _docker;
    private readonly IDockerAgentService _dockerAgent;
    private readonly ILogger<DockerHostController> _logger;

    public DockerHostController(EazyHostDbContext db, IDockerHostService docker, IDockerAgentService dockerAgent, ILogger<DockerHostController> logger)
    {
        _db = db;
        _docker = docker;
        _dockerAgent = dockerAgent;
        _logger = logger;
    }

    private static bool IsAgentNode(ProxmoxNode node) =>
        !string.IsNullOrWhiteSpace(node.DockerAgentUrl) || node.Port == 8543;

    [HttpGet("/DockerHosts/{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var node = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Include(n => n.IpAddresses)
            .FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Docker Hosts", "/DockerHosts"),
            new(node.Name)
        };

        if (IsAgentNode(node))
        {
            var agentStatus = await _dockerAgent.GetHostStatusAsync(node);
            var agentStacks = new List<EazyHost.Core.Models.DockerAgentStackInfo>();
            if (agentStatus.IsOnline)
            {
                try
                {
                    agentStacks = await _dockerAgent.ListStacksAsync(node);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to list DockerAgent stacks for {Node}", node.Name);
                }
            }

            return View("~/Views/DockerHosts/Details.cshtml", new AdminNodeDetailsViewModel
            {
                Node = node,
                LiveStatus = new EazyHost.Core.Models.ProxmoxNodeStatus
                {
                    IsOnline = agentStatus.IsOnline,
                    ErrorMessage = agentStatus.ErrorMessage,
                    Version = $"Docker {agentStatus.DockerVersion} · Agent {agentStatus.AgentVersion}",
                    CpuCores = agentStatus.CpuCores,
                    CpuModel = $"{agentStatus.OperatingSystem} ({agentStatus.Architecture})",
                    MemoryTotalBytes = agentStatus.MemoryTotalBytes
                },
                Vms = new List<VirtualMachine>(),
                AgentStatus = agentStatus,
                AgentStacks = agentStacks,
                TotalIpCount = node.IpAddresses.Count,
                FreeIpCount = node.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
            });
        }

        var liveStatus = await _docker.TestConnectionAsync(node);
        var dockerOverview = liveStatus.IsOnline
            ? await _docker.GetOverviewAsync(node)
            : null;

        return View("~/Views/DockerHosts/Details.cshtml", new AdminNodeDetailsViewModel
        {
            Node = node,
            LiveStatus = liveStatus,
            Vms = new List<VirtualMachine>(),
            Docker = dockerOverview,
            TotalIpCount = node.IpAddresses.Count,
            FreeIpCount = node.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
        });
    }

    [HttpGet("/DockerHosts/{id:guid}/Test")]
    public async Task<IActionResult> Test(Guid id)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound(new { isOnline = false, errorMessage = "Docker host not found." });
        if (IsAgentNode(node))
        {
            var agentStatus = await _dockerAgent.GetHostStatusAsync(node);
            return Json(new EazyHost.Core.Models.ProxmoxNodeStatus
            {
                IsOnline = agentStatus.IsOnline,
                ErrorMessage = agentStatus.ErrorMessage,
                Version = $"Docker {agentStatus.DockerVersion} · Agent {agentStatus.AgentVersion}",
                CpuCores = agentStatus.CpuCores,
                CpuModel = $"{agentStatus.OperatingSystem} ({agentStatus.Architecture})",
                MemoryTotalBytes = agentStatus.MemoryTotalBytes
            });
        }
        return Json(await _docker.TestConnectionAsync(node));
    }

    [HttpPost("/DockerHosts/{id:guid}/Docker/ContainerAction")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ContainerAction(Guid id, string containerId, string action)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            await _docker.ContainerActionAsync(node, containerId, action);
            TempData["Success"] = $"Container action '{action}' completed.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("/DockerHosts/{id:guid}/Docker/ContainerLogs")]
    public async Task<IActionResult> ContainerLogs(Guid id, string containerId, int tail = 200)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound(new { error = "Docker host not found." });
        try
        {
            var logs = await _docker.GetContainerLogsAsync(node, containerId, tail);
            return Json(new { logs });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/DockerHosts/{id:guid}/Docker/PullImage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PullImage(Guid id, string imageName)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        if (string.IsNullOrWhiteSpace(imageName))
        {
            TempData["Error"] = "Image name is required (e.g. nginx:latest).";
        }
        else
        {
            try
            {
                await _docker.PullImageAsync(node, imageName);
                TempData["Success"] = $"Pulled image '{imageName.Trim()}'.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/DockerHosts/{id:guid}/Docker/PruneImages")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PruneImages(Guid id)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            var reclaimed = await _docker.PruneImagesAsync(node);
            var mb = reclaimed / (1024.0 * 1024.0);
            TempData["Success"] = $"Pruned unused Docker images (reclaimed {mb:F1} MB).";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/DockerHosts/{id:guid}/Docker/RestartStack")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestartStack(Guid id, string stackName)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            var count = await _docker.RestartStackAsync(node, stackName);
            TempData["Success"] = $"Restarted stack '{stackName}' ({count} container(s)).";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/DockerHosts/{id:guid}/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return Redirect("/DockerHosts");

        var hasApps = await _db.DockerAppInstances.AnyAsync(a => a.DockerHostNodeId == node.Id);
        if (hasApps)
        {
            TempData["Error"] = $"Cannot delete '{node.Name}' because Docker Apps are still linked to it.";
            return RedirectToAction(nameof(Details), new { id });
        }

        _db.ProxmoxNodes.Remove(node);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Deleted Docker host '{node.Name}'.";
        return Redirect("/DockerHosts");
    }
}
