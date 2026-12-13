using EazyHost.Core.Models;
using EazyHost.HyperVAgent.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService();
builder.Services.AddSingleton<HyperVManager>();

var app = builder.Build();

var configuredApiKey = app.Configuration["HyperVAgent:ApiKey"] ?? string.Empty;
var enableClustering = app.Configuration.GetValue<bool>("HyperVAgent:EnableFailoverClustering", true);

// Return actionable error details if PowerShell fails
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex)
    {
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ctx.Response.WriteAsync(ex.Message);
    }
});

// API Key authentication middleware
app.Use(async (ctx, next) =>
{
    if (string.IsNullOrWhiteSpace(configuredApiKey) || configuredApiKey.StartsWith("CHANGE-ME"))
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await ctx.Response.WriteAsync("HyperVAgent ApiKey is not configured.");
        return;
    }

    if (!ctx.Request.Headers.TryGetValue("X-Api-Key", out var provided) ||
        !string.Equals(provided.ToString(), configuredApiKey, StringComparison.Ordinal))
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsync("Invalid or missing X-Api-Key.");
        return;
    }

    await next();
});

app.MapGet("/api/v1/host/status", async (HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.GetHostStatusAsync(ct)));

app.MapGet("/api/v1/vms", async (HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.ListVmsAsync(ct)));

app.MapGet("/api/v1/vms/{id}/stats", async (string id, HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.GetVmStatsAsync(id, ct)));

app.MapPost("/api/v1/vms/provision", async (HyperVProvisionRequest req, HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.ProvisionVmAsync(req, enableClustering, ct)));

app.MapPost("/api/v1/vms/{id}/power", async (string id, PowerCommandRequest body, HyperVManager hv, CancellationToken ct) =>
{
    await hv.PowerActionAsync(id, body.Action, ct);
    return Results.Ok(new { ok = true });
});

app.MapDelete("/api/v1/vms/{id}", async (string id, HyperVManager hv, CancellationToken ct) =>
{
    await hv.DeleteVmAsync(id, ct);
    return Results.Ok(new { ok = true });
});

app.Run();

public record PowerCommandRequest(string Action);
