using System.Security.Claims;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;

namespace EazyHost.Api.Mcp;

public interface IMcpUserContext
{
    bool IsAuthenticated { get; }
    string UserId { get; }
    string DisplayName { get; }
    bool IsAdmin { get; }
    McpApiKeyScope? KeyScope { get; }
    void RequireAuthenticated();
    void RequireWrite();
    void RequireAdmin(bool writeOperation = false);
    Task<bool> HasProjectRoleAsync(EazyHostDbContext db, Guid projectId, ProjectRole minimumRole, CancellationToken ct = default);
}

public class HttpContextMcpUserContext : IMcpUserContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextMcpUserContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? Principal => _httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(UserId);

    public string UserId => Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    public string DisplayName =>
        Principal?.FindFirstValue(ClaimTypes.Name)
        ?? Principal?.FindFirstValue(ClaimTypes.Email)
        ?? UserId;

    public bool IsAdmin => Principal?.IsInRole(DbSeeder.AdminRole) == true;

    public McpApiKeyScope? KeyScope
    {
        get
        {
            var raw = Principal?.FindFirstValue(McpClaimTypes.Scope);
            return Enum.TryParse<McpApiKeyScope>(raw, ignoreCase: true, out var parsed) ? parsed : null;
        }
    }

    public void RequireAuthenticated()
    {
        if (!IsAuthenticated)
            throw new McpException("Authentication is required to invoke EazyHost MCP tools.");
    }

    public void RequireWrite()
    {
        RequireAuthenticated();
        if (KeyScope == McpApiKeyScope.ReadOnly)
            throw new McpException("This MCP API key has ReadOnly scope and cannot perform write operations.");
    }

    public void RequireAdmin(bool writeOperation = false)
    {
        RequireAuthenticated();
        if (!IsAdmin)
            throw new McpException("Administrator role is required for this operation.");

        if (writeOperation)
        {
            RequireWrite();
            if (KeyScope.HasValue && KeyScope.Value != McpApiKeyScope.FullAdmin)
                throw new McpException("This operation requires an MCP API key with FullAdmin scope.");
        }
    }

    public async Task<bool> HasProjectRoleAsync(EazyHostDbContext db, Guid projectId, ProjectRole minimumRole, CancellationToken ct = default)
    {
        RequireAuthenticated();
        if (IsAdmin) return true;

        var member = await db.ProjectMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == UserId, ct);

        return member != null && member.Role >= minimumRole;
    }
}
