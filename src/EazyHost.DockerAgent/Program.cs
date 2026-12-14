using EazyHost.Core.Models;
using EazyHost.DockerAgent.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<DockerComposeRunner>();

var app = builder.Build();
var configuredApiKey = app.Configuration["DockerAgent:ApiKey"] ?? string.Empty;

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

app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase))
    {
        await next();
        return;
    }

    if (string.IsNullOrWhiteSpace(configuredApiKey) || configuredApiKey.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await ctx.Response.WriteAsync("DockerAgent ApiKey is not configured.");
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

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "EazyHost.DockerAgent" }));

app.MapGet("/api/v1/host/status", async (DockerComposeRunner runner, CancellationToken ct) =>
    Results.Ok(await runner.GetHostStatusAsync(ct)));

app.MapGet("/api/v1/stacks", async (DockerComposeRunner runner, CancellationToken ct) =>
    Results.Ok(await runner.ListStacksAsync(ct)));

app.MapGet("/api/v1/stacks/{slug}", async (string slug, DockerComposeRunner runner, CancellationToken ct) =>
{
    var stack = await runner.GetStackAsync(slug, null, ct);
    return stack is null ? Results.NotFound(new { error = $"Stack '{slug}' not found." }) : Results.Ok(stack);
});

app.MapPost("/api/v1/stacks/{slug}/deploy", async (string slug, DockerAgentDeployRequest req, DockerComposeRunner runner, CancellationToken ct) =>
{
    req.StackSlug = slug;
    var result = await runner.DeployStackAsync(req, ct);
    return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
});

app.MapPost("/api/v1/stacks/{slug}/action", async (string slug, DockerAgentStackActionRequest req, DockerComposeRunner runner, CancellationToken ct) =>
{
    var result = await runner.ExecuteActionAsync(slug, req, ct);
    return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
});

app.MapGet("/api/v1/stacks/{slug}/logs", async (string slug, string? service, int? tail, string? stacksBasePath, DockerComposeRunner runner, CancellationToken ct) =>
    Results.Ok(await runner.GetLogsAsync(slug, service, tail ?? 200, stacksBasePath, ct)));

app.MapDelete("/api/v1/stacks/{slug}", async (string slug, bool? removeVolumes, string? stacksBasePath, DockerComposeRunner runner, CancellationToken ct) =>
{
    var result = await runner.DeleteStackAsync(slug, removeVolumes ?? false, stacksBasePath, ct);
    return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
});

app.Run();

