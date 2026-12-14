using System.Diagnostics;
using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;

namespace EazyHost.Web.Middleware;

public class AuditLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ISystemLogWriter _writer;
    private readonly string _source;

    public AuditLoggingMiddleware(RequestDelegate next, ISystemLogWriter writer, string source = "Web")
    {
        _next = next;
        _writer = writer;
        _source = source;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "/";
        if (IsStaticOrNoisePath(path))
        {
            await _next(context);
            return;
        }

        var sw = Stopwatch.StartNew();
        Exception? unhandled = null;
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            unhandled = ex;
            throw;
        }
        finally
        {
            sw.Stop();
            var method = context.Request.Method;
            var status = unhandled != null ? 500 : context.Response.StatusCode;
            var isMutation = method is "POST" or "PUT" or "PATCH" or "DELETE";
            var isError = unhandled != null || status >= 400;

            if (isMutation || isError)
            {
                var (category, entityType, entityId) = ClassifyRoute(path);
                var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
                var userName = context.User.Identity?.Name;
                var level = unhandled != null || status >= 500 ? "Error" : status >= 400 ? "Warning" : "Info";
                var msg = unhandled != null
                    ? $"{method} {path} threw {unhandled.GetType().Name}: {unhandled.Message}"
                    : $"{method} {path} completed with HTTP {status}";

                _writer.Enqueue(new SystemLog
                {
                    CreatedAtUtc = DateTime.UtcNow,
                    Level = level,
                    Category = category,
                    Action = $"{method} {path}",
                    Message = msg,
                    Details = unhandled?.ToString() ?? BuildRequestDetails(context),
                    UserId = userId,
                    UserName = userName,
                    EntityType = entityType,
                    EntityId = entityId,
                    HttpMethod = method,
                    RequestPath = path,
                    StatusCode = status,
                    DurationMs = (int)sw.ElapsedMilliseconds,
                    IpAddress = ResolveClientIp(context),
                    Source = _source
                });
            }
        }
    }

    private static bool IsStaticOrNoisePath(string path) =>
        path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/favicon", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/Vms/Stats/", StringComparison.OrdinalIgnoreCase);

    private static string ResolveClientIp(HttpContext ctx)
    {
        if (ctx.Request.Headers.TryGetValue("CF-Connecting-IP", out var cf) && !string.IsNullOrWhiteSpace(cf))
            return cf.ToString().Split(',')[0].Trim();
        if (ctx.Request.Headers.TryGetValue("X-Forwarded-For", out var xff) && !string.IsNullOrWhiteSpace(xff))
            return xff.ToString().Split(',')[0].Trim();
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "";
    }

    private static string? BuildRequestDetails(HttpContext ctx)
    {
        var parts = new List<string>();
        if (ctx.Request.QueryString.HasValue)
            parts.Add($"Query: {ctx.Request.QueryString.Value}");
        if (ctx.Request.Headers.TryGetValue("User-Agent", out var ua) && !string.IsNullOrWhiteSpace(ua))
            parts.Add($"User-Agent: {ua}");
        return parts.Count > 0 ? string.Join("\n", parts) : null;
    }

    private static (string Category, string? EntityType, string? EntityId) ClassifyRoute(string path)
    {
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var first = segs.Length > 0 ? segs[0].ToLowerInvariant() : "";
        var idSeg = segs.FirstOrDefault(s => Guid.TryParse(s, out _));

        return first switch
        {
            "account" => ("Auth", "User", null),
            "vms" or "vm" => ("VM", "VM", idSeg),
            "clusters" => ("Cluster", "Cluster", idSeg),
            "nodes" => ("Node", "Node", idSeg),
            "storage" => ("Storage", "NAS", idSeg),
            "projects" => ("Project", "Project", idSeg),
            "users" => ("User", "User", segs.Length > 1 ? segs[1] : null),
            "admin" => ClassifyAdminRoute(segs, idSeg),
            _ => ("System", null, idSeg)
        };
    }

    private static (string Category, string? EntityType, string? EntityId) ClassifyAdminRoute(string[] segs, string? idSeg)
    {
        var second = segs.Length > 1 ? segs[1].ToLowerInvariant() : "";
        if (second.Contains("ip")) return ("IPAM", "IpAddress", idSeg);
        if (second.Contains("cluster")) return ("Cluster", "Cluster", idSeg);
        if (second.Contains("node")) return ("Node", "Node", idSeg);
        if (second.Contains("user")) return ("User", "User", idSeg);
        if (second.Contains("plan") || second.Contains("template")) return ("VM", null, idSeg);
        return ("System", null, idSeg);
    }
}
