using EazyHost.Core.Models;
using EazyHost.Core.Security;
using EazyHost.HyperVAgent.Services;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();
builder.Host.UseWindowsService();
builder.Services.AddSingleton<HyperVExportSessionStore>();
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
    catch (ArgumentException ex)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        await ctx.Response.WriteAsync(ex.Message);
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
    if (!ApiKeyValidator.IsConfigured(configuredApiKey))
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await ctx.Response.WriteAsync("HyperVAgent ApiKey is not configured.");
        return;
    }

    if (!ctx.Request.Headers.TryGetValue("X-Api-Key", out var provided) ||
        !ApiKeyValidator.IsValid(provided.ToString(), configuredApiKey))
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

app.MapGet("/api/v1/vms/{id}/inspect", async (string id, HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.InspectVmAsync(id, ct)));

app.MapPost("/api/v1/vms/{id}/export-session", async (string id, HyperVExportSessionRequest? req, HyperVManager hv, CancellationToken ct) =>
    Results.Ok(await hv.CreateExportSessionAsync(id, req ?? new HyperVExportSessionRequest(), ct)));

app.MapGet("/api/v1/export/{token}", (string token, HyperVExportSessionStore store) =>
{
    if (!store.TryResolveToken(token, out var entry) || entry == null)
        return Results.NotFound("Export token is invalid, expired, or file is missing.");

    return Results.File(
        entry.FilePath,
        contentType: "application/octet-stream",
        fileDownloadName: entry.FileName,
        enableRangeProcessing: true);
});

app.MapDelete("/api/v1/export/{sessionId}", (string sessionId, HyperVManager hv) =>
{
    hv.CloseExportSession(sessionId);
    return Results.Ok(new { ok = true });
});

app.Run();

public record PowerCommandRequest(string Action);
