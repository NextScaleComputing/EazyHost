namespace EazyHost.Api.Mcp;

public class McpOptions
{
    public const string SectionName = "Mcp";

    public bool Enabled { get; set; } = true;
    public string Route { get; set; } = "/mcp";
    public string? ApiKey { get; set; }
    public string ApiKeyUserEmail { get; set; } = "admin@eazyhost.local";
    public string ServerName { get; set; } = "EazyHost";
    public string ServerVersion { get; set; } = "1.0.0";
}
