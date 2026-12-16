using System.Security.Claims;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/mcp-keys")]
public class McpKeysController : ControllerBase
{
    private readonly IMcpApiKeyService _keys;

    public McpKeysController(IMcpApiKeyService keys)
    {
        _keys = keys;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool all = false, CancellationToken ct = default)
    {
        var items = await _keys.ListAsync(UserId, includeAllForAdmin: all && IsAdmin, ct);
        return Ok(items);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateMcpApiKeyRequest request, CancellationToken ct = default)
    {
        var res = await _keys.CreateAsync(UserId, IsAdmin, request, ct);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(res.Data);
    }

    [HttpPost("{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct = default)
    {
        var res = await _keys.RevokeAsync(id, UserId, IsAdmin, ct);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { revoked = true });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct = default)
    {
        var res = await _keys.DeleteAsync(id, UserId, IsAdmin, ct);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return NoContent();
    }
}
