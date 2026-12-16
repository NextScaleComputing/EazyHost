using ModelContextProtocol.Protocol;

namespace EazyHost.Api.Mcp;

public static class McpExtensions
{
    public static IServiceCollection AddEazyHostMcp(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<McpOptions>(configuration.GetSection(McpOptions.SectionName));
        services.AddHttpContextAccessor();
        services.AddScoped<IMcpUserContext, HttpContextMcpUserContext>();

        var mcpOptions = configuration.GetSection(McpOptions.SectionName).Get<McpOptions>() ?? new McpOptions();
        if (!mcpOptions.Enabled)
            return services;

        services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation
            {
                Name = string.IsNullOrWhiteSpace(mcpOptions.ServerName) ? "EazyHost" : mcpOptions.ServerName,
                Version = string.IsNullOrWhiteSpace(mcpOptions.ServerVersion) ? "1.0.0" : mcpOptions.ServerVersion
            };
        })
        .WithHttpTransport()
        .WithToolsFromAssembly(typeof(McpExtensions).Assembly);

        return services;
    }

    public static WebApplication MapEazyHostMcp(this WebApplication app)
    {
        var mcpOptions = app.Configuration.GetSection(McpOptions.SectionName).Get<McpOptions>() ?? new McpOptions();
        if (!mcpOptions.Enabled)
            return app;

        var route = string.IsNullOrWhiteSpace(mcpOptions.Route) ? "/mcp" : mcpOptions.Route.Trim();
        if (!route.StartsWith('/'))
            route = "/" + route;

        app.MapMcp(route)
            .RequireAuthorization(McpApiKeyAuthenticationDefaults.PolicyName);

        return app;
    }
}
