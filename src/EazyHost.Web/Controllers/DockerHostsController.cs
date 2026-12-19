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
public class DockerHostsController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly ISecretProtector _protector;

    public DockerHostsController(EazyHostDbContext db, ISecretProtector protector)
    {
        _db = db;
        _protector = protector;
    }

    [HttpGet("/DockerHosts")]
    public async Task<IActionResult> Index(Guid? clusterId = null)
    {
        var clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync();
        ProxmoxCluster? selectedCluster = null;

        var query = _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Include(n => n.IpAddresses)
            .Where(n => n.HypervisorType == HypervisorType.DockerHost);

        if (clusterId.HasValue)
        {
            selectedCluster = clusters.FirstOrDefault(c => c.Id == clusterId.Value);
            if (selectedCluster == null) return NotFound();
            query = query.Where(n => n.ProxmoxClusterId == clusterId.Value);
        }

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Docker Hosts")
        };

        var model = new AdminNodesViewModel
        {
            Nodes = await query.OrderBy(n => n.ProxmoxClusterId).ThenBy(n => n.Id).ToListAsync(),
            Clusters = clusters,
            SelectedClusterId = clusterId,
            SelectedCluster = selectedCluster
        };
        return View("~/Views/DockerHosts/Index.cshtml", model);
    }

    [HttpPost("/DockerHosts/Add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(ProxmoxNode node, string? sshPassword = null, string? sshPrivateKey = null, string? returnUrl = null)
    {
        var cluster = node.ProxmoxClusterId.HasValue
            ? await _db.ProxmoxClusters.FindAsync(node.ProxmoxClusterId.Value)
            : await _db.ProxmoxClusters.OrderBy(c => c.Id).FirstOrDefaultAsync();

        if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Host) || string.IsNullOrWhiteSpace(node.NodeName))
        {
            TempData["Error"] = "Name, Host, and Node Name are required.";
            return RedirectToAction(nameof(Index));
        }

        node.HypervisorType = HypervisorType.DockerHost;
        node.ProxmoxClusterId = cluster?.Id;
        if (node.Port <= 0) node.Port = string.IsNullOrWhiteSpace(node.ApiTokenSecret) ? 2375 : 9443;
        if (node.SshPort <= 0) node.SshPort = 22;
        if (!string.IsNullOrWhiteSpace(node.SshUsername)) node.SshUsername = node.SshUsername.Trim();
        if (!string.IsNullOrWhiteSpace(node.DockerStacksPath)) node.DockerStacksPath = node.DockerStacksPath.Trim();
        if (!string.IsNullOrWhiteSpace(node.DockerAgentUrl)) node.DockerAgentUrl = node.DockerAgentUrl.Trim();
        if (!string.IsNullOrWhiteSpace(node.DockerBaseDomain)) node.DockerBaseDomain = node.DockerBaseDomain.Trim();
        if (!string.IsNullOrWhiteSpace(node.DockerProxyNetwork)) node.DockerProxyNetwork = node.DockerProxyNetwork.Trim();
        if (!string.IsNullOrWhiteSpace(sshPassword)) node.EncryptedSshPassword = _protector.Protect(sshPassword);
        if (!string.IsNullOrWhiteSpace(sshPrivateKey)) node.EncryptedSshPrivateKey = _protector.Protect(sshPrivateKey.Trim());
        node.CreatedAt = DateTime.UtcNow;
        node.IsActive = true;

        _db.ProxmoxNodes.Add(node);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added Docker host '{node.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    [HttpPost("/DockerHosts/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        Guid id, Guid? proxmoxClusterId, string name, string host, int port, string nodeName,
        string? apiTokenSecret = null, string? dockerAgentUrl = null, string? dockerStacksPath = null,
        int? dockerPortRangeStart = null, int? dockerPortRangeEnd = null,
        DockerReverseProxyType? dockerReverseProxy = null, string? dockerBaseDomain = null, string? dockerProxyNetwork = null,
        int? sshPort = null, string? sshUsername = null, string? sshPassword = null, string? sshPrivateKey = null,
        string? returnUrl = null)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return RedirectToAction(nameof(Index));

        if (proxmoxClusterId.HasValue)
        {
            var targetCluster = await _db.ProxmoxClusters.FindAsync(proxmoxClusterId.Value);
            if (targetCluster != null) node.ProxmoxClusterId = targetCluster.Id;
        }
        else
        {
            node.ProxmoxClusterId = null;
        }

        if (!string.IsNullOrWhiteSpace(name)) node.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(host)) node.Host = host.Trim();
        if (port > 0) node.Port = port;
        if (!string.IsNullOrWhiteSpace(nodeName)) node.NodeName = nodeName.Trim();
        if (!string.IsNullOrWhiteSpace(apiTokenSecret)) node.ApiTokenSecret = apiTokenSecret.Trim();
        if (dockerAgentUrl != null) node.DockerAgentUrl = string.IsNullOrWhiteSpace(dockerAgentUrl) ? null : dockerAgentUrl.Trim();
        if (!string.IsNullOrWhiteSpace(dockerStacksPath)) node.DockerStacksPath = dockerStacksPath.Trim();
        if (dockerPortRangeStart is > 1024) node.DockerPortRangeStart = dockerPortRangeStart.Value;
        if (dockerPortRangeEnd is > 1024) node.DockerPortRangeEnd = dockerPortRangeEnd.Value;
        if (dockerReverseProxy.HasValue) node.DockerReverseProxy = dockerReverseProxy.Value;
        if (dockerBaseDomain != null) node.DockerBaseDomain = string.IsNullOrWhiteSpace(dockerBaseDomain) ? null : dockerBaseDomain.Trim();
        if (dockerProxyNetwork != null) node.DockerProxyNetwork = string.IsNullOrWhiteSpace(dockerProxyNetwork) ? null : dockerProxyNetwork.Trim();
        if (sshPort is > 0 and <= 65535) node.SshPort = sshPort.Value;
        if (sshUsername != null) node.SshUsername = string.IsNullOrWhiteSpace(sshUsername) ? null : sshUsername.Trim();
        if (!string.IsNullOrWhiteSpace(sshPassword)) node.EncryptedSshPassword = _protector.Protect(sshPassword);
        if (!string.IsNullOrWhiteSpace(sshPrivateKey)) node.EncryptedSshPrivateKey = _protector.Protect(sshPrivateKey.Trim());

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated Docker host '{node.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    [HttpPost("/DockerHosts/Toggle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(Guid id, string? returnUrl = null)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node != null)
        {
            node.IsActive = !node.IsActive;
            await _db.SaveChangesAsync();
        }
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }
}
