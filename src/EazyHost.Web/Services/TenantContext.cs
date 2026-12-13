using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Services;

public interface ITenantContext
{
    Task<List<ProxmoxCluster>> GetAvailableClustersAsync(ClaimsPrincipal user, CancellationToken ct = default);
    Task<ProxmoxCluster?> GetActiveClusterAsync(ClaimsPrincipal user, CancellationToken ct = default);
    void SetActiveClusterCookie(int clusterId);
}

public class TenantContext : ITenantContext
{
    public const string ClusterCookieName = "eazyhost_cluster_id";
    private readonly EazyHostDbContext _db;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private List<ProxmoxCluster>? _cachedClusters;
    private ProxmoxCluster? _cachedActive;
    private bool _activeResolved;

    public TenantContext(EazyHostDbContext db, IHttpContextAccessor httpContextAccessor)
    {
        _db = db;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<List<ProxmoxCluster>> GetAvailableClustersAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (_cachedClusters != null) return _cachedClusters;

        if (user.IsInRole(DbSeeder.AdminRole))
        {
            _cachedClusters = await _db.ProxmoxClusters
                .Where(c => c.IsActive)
                .OrderBy(c => c.Id)
                .ToListAsync(ct);
            return _cachedClusters;
        }

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return new List<ProxmoxCluster>();

        _cachedClusters = await _db.ProxmoxClusters
            .Where(c => c.IsActive && c.UserAccesses.Any(a => a.UserId == userId))
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        return _cachedClusters;
    }

    public async Task<ProxmoxCluster?> GetActiveClusterAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (_activeResolved) return _cachedActive;

        var clusters = await GetAvailableClustersAsync(user, ct);
        var cookieVal = _httpContextAccessor.HttpContext?.Request.Cookies[ClusterCookieName];

        if (int.TryParse(cookieVal, out var cookieClusterId))
        {
            _cachedActive = clusters.FirstOrDefault(c => c.Id == cookieClusterId);
        }

        _cachedActive ??= clusters.FirstOrDefault();
        _activeResolved = true;
        return _cachedActive;
    }

    public void SetActiveClusterCookie(int clusterId)
    {
        _httpContextAccessor.HttpContext?.Response.Cookies.Append(
            ClusterCookieName,
            clusterId.ToString(),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddDays(30)
            });
    }
}
