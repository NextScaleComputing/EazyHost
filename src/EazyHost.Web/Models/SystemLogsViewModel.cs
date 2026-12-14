using EazyHost.Core.Entities;

namespace EazyHost.Web.Models;

public class SystemLogsViewModel
{
    public List<SystemLog> Logs { get; set; } = new();
    public int TotalCount { get; set; }
    public int ErrorCount24h { get; set; }
    public int WarningCount24h { get; set; }
    public int AuditCount24h { get; set; }
    public string? Level { get; set; }
    public string? Category { get; set; }
    public string? Source { get; set; }
    public string? Query { get; set; }
    public int Days { get; set; } = 7;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}
