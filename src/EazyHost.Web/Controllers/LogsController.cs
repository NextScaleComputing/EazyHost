using System.Text;
using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class LogsController : Controller
{
    private readonly EazyHostDbContext _db;

    public LogsController(EazyHostDbContext db)
    {
        _db = db;
    }

    [HttpGet("/Logs")]
    public async Task<IActionResult> Index(string? level = null, string? category = null, string? source = null, string? q = null, int days = 7, int page = 1)
    {
        days = days is 1 or 7 or 30 ? days : 7;
        page = Math.Max(1, page);
        const int pageSize = 50;

        var query = BuildFilteredQuery(level, category, source, q, days);
        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var since24h = DateTime.UtcNow.AddHours(-24);
        var errors24h = await _db.SystemLogs.CountAsync(l => l.CreatedAtUtc >= since24h && l.Level == "Error");
        var warnings24h = await _db.SystemLogs.CountAsync(l => l.CreatedAtUtc >= since24h && l.Level == "Warning");
        var audit24h = await _db.SystemLogs.CountAsync(l => l.CreatedAtUtc >= since24h && l.HttpMethod != null);

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Dashboard", "/Dashboard"),
            new("System Logs")
        };

        return View(new SystemLogsViewModel
        {
            Logs = items,
            TotalCount = total,
            ErrorCount24h = errors24h,
            WarningCount24h = warnings24h,
            AuditCount24h = audit24h,
            Level = level,
            Category = category,
            Source = source,
            Query = q,
            Days = days,
            Page = page,
            PageSize = pageSize
        });
    }

    [HttpGet("/Logs/Export")]
    public async Task<IActionResult> Export(string? level = null, string? category = null, string? source = null, string? q = null, int days = 7)
    {
        days = days is 1 or 7 or 30 ? days : 7;
        var rows = await BuildFilteredQuery(level, category, source, q, days)
            .OrderByDescending(l => l.CreatedAtUtc)
            .Take(5000)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("TimestampUtc,Level,Category,Source,UserName,IpAddress,HttpMethod,RequestPath,StatusCode,DurationMs,Action,Message");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(",",
                Csv(r.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss")),
                Csv(r.Level),
                Csv(r.Category),
                Csv(r.Source),
                Csv(r.UserName),
                Csv(r.IpAddress),
                Csv(r.HttpMethod),
                Csv(r.RequestPath),
                r.StatusCode?.ToString() ?? "",
                r.DurationMs?.ToString() ?? "",
                Csv(r.Action),
                Csv(r.Message)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"eazyhost-logs-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    [HttpPost("/Logs/Prune")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Prune(int olderThanDays = 30)
    {
        olderThanDays = Math.Clamp(olderThanDays, 1, 365);
        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
        var deleted = await _db.SystemLogs.Where(l => l.CreatedAtUtc < cutoff).ExecuteDeleteAsync();
        TempData["Success"] = $"Pruned {deleted} log entries older than {olderThanDays} days.";
        return RedirectToAction(nameof(Index));
    }

    private IQueryable<SystemLog> BuildFilteredQuery(string? level, string? category, string? source, string? q, int days)
    {
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var query = _db.SystemLogs.AsNoTracking().Where(l => l.CreatedAtUtc >= cutoff);

        if (!string.IsNullOrWhiteSpace(level))
            query = query.Where(l => l.Level == level.Trim());
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(l => l.Category == category.Trim());
        if (!string.IsNullOrWhiteSpace(source))
            query = query.Where(l => l.Source == source.Trim());
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(l =>
                l.Message.ToLower().Contains(term) ||
                l.Action.ToLower().Contains(term) ||
                (l.UserName != null && l.UserName.ToLower().Contains(term)) ||
                (l.RequestPath != null && l.RequestPath.ToLower().Contains(term)) ||
                (l.IpAddress != null && l.IpAddress.ToLower().Contains(term)));
        }

        return query;
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var escaped = value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ");
        return $"\"{escaped}\"";
    }
}
