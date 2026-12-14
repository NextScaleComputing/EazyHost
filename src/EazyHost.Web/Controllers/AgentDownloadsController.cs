using System.Security.Cryptography;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

public class AgentDownloadsController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly HyperVAgentPackageService _packages;

    public AgentDownloadsController(EazyHostDbContext db, HyperVAgentPackageService packages)
    {
        _db = db;
        _packages = packages;
    }

    [HttpGet("/Agents/HyperV/Info")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> HyperVInfo([FromQuery] Guid? nodeId = null, CancellationToken ct = default)
    {
        SetNoCacheHeaders();
        var pkg = _packages.GetCurrentPackage();
        if (pkg == null)
        {
            return Json(new
            {
                available = false,
                message = "Hyper-V Agent bundle is not packaged in this local build. It is built and packed automatically inside the Docker Web image."
            });
        }

        var hvNodes = await _db.ProxmoxNodes
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.HyperV)
            .OrderBy(n => n.Name)
            .Select(n => new { id = n.Id, name = n.Name, host = n.Host })
            .ToListAsync(ct);

        Guid? effectiveNodeId = null;
        string? syncedNodeName = null;
        if (nodeId.HasValue)
        {
            var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(
                n => n.Id == nodeId.Value && n.HypervisorType == HypervisorType.HyperV, ct);
            if (node != null)
            {
                if (string.IsNullOrWhiteSpace(node.ApiTokenSecret) || node.ApiTokenSecret.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase))
                {
                    node.ApiTokenSecret = GenerateStrongApiKey();
                    await _db.SaveChangesAsync(ct);
                }
                effectiveNodeId = node.Id;
                syncedNodeName = node.Name;
            }
        }

        var (token, expiresAtUtc) = _packages.CreateSignedToken(pkg.FileName, effectiveNodeId, TimeSpan.FromHours(24));
        var encodedToken = Uri.EscapeDataString(token);
        var downloadUrl = $"/Agents/HyperV/Download/{Uri.EscapeDataString(pkg.FileName)}";
        var scriptPath = $"/Agents/HyperV/UpdateScript?token={encodedToken}";
        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        var scriptUrl = $"{baseUrl}{scriptPath}";
        var psOneLiner = $"irm '{scriptUrl}' | iex";

        return Json(new
        {
            available = true,
            version = pkg.Version,
            fileName = pkg.FileName,
            sizeBytes = pkg.SizeBytes,
            sha256 = pkg.Sha256,
            builtAtUtc = pkg.BuiltAtUtc,
            downloadUrl,
            scriptPath,
            scriptUrl,
            psOneLiner,
            tokenExpiresAtUtc = expiresAtUtc,
            selectedNodeId = effectiveNodeId?.ToString() ?? string.Empty,
            syncedNodeName,
            nodes = hvNodes
        });
    }

    [HttpGet("/Agents/HyperV/Download/{fileName}")]
    [AllowAnonymous]
    public IActionResult DownloadHyperVAgent(string fileName, [FromQuery] string? token = null)
    {
        SetNoCacheHeaders();
        var pkg = _packages.GetCurrentPackage();
        if (pkg == null) return NotFound("Hyper-V Agent package is not available.");

        var isAdmin = User.Identity?.IsAuthenticated == true && User.IsInRole(DbSeeder.AdminRole);
        var hasValidToken = _packages.ValidateSignedToken(token, pkg.FileName, out _);
        if (!isAdmin && !hasValidToken)
            return Unauthorized("Admin session or valid signed download token is required.");

        if (!string.Equals(fileName, pkg.FileName, StringComparison.OrdinalIgnoreCase))
            return NotFound($"Requested version '{fileName}' does not match current bundled version '{pkg.FileName}'.");

        return PhysicalFile(pkg.FullPath, "application/zip", pkg.FileName, enableRangeProcessing: true);
    }

    [HttpGet("/Agents/HyperV/UpdateScript")]
    [AllowAnonymous]
    public async Task<IActionResult> HyperVUpdateScript([FromQuery] string? token = null, [FromQuery] string? proto = null, CancellationToken ct = default)
    {
        SetNoCacheHeaders();
        var pkg = _packages.GetCurrentPackage();
        if (pkg == null) return NotFound("# Hyper-V Agent package is not available in this build.");

        var isAdmin = User.Identity?.IsAuthenticated == true && User.IsInRole(DbSeeder.AdminRole);
        var hasValidToken = _packages.ValidateSignedToken(token, pkg.FileName, out var nodeId);
        if (!isAdmin && !hasValidToken)
            return Unauthorized("# Admin session or valid signed token is required.");

        string? apiKeyToSync = null;
        if (nodeId.HasValue)
        {
            var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(
                n => n.Id == nodeId.Value && n.HypervisorType == HypervisorType.HyperV, ct);
            if (node != null && !string.IsNullOrWhiteSpace(node.ApiTokenSecret))
                apiKeyToSync = node.ApiTokenSecret;
        }

        var effectiveToken = hasValidToken ? token! : _packages.CreateSignedToken(pkg.FileName, nodeId, TimeSpan.FromHours(24)).Token;
        var scheme = string.Equals(Request.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(proto, "https", StringComparison.OrdinalIgnoreCase)
            ? "https"
            : "http";
        var baseUrl = $"{scheme}://{Request.Host}";
        var downloadUrl = $"{baseUrl}/Agents/HyperV/Download/{Uri.EscapeDataString(pkg.FileName)}?token={Uri.EscapeDataString(effectiveToken)}";
        var script = _packages.BuildUpdatePowerShellScript(downloadUrl, pkg, apiKeyToSync);

        return Content(script, "text/plain; charset=utf-8");
    }

    private static string GenerateStrongApiKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private void SetNoCacheHeaders()
    {
        Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
        Response.Headers["Pragma"] = "no-cache";
        Response.Headers["Expires"] = "0";
    }
}
