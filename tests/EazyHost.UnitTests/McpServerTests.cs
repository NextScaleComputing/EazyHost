using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using EazyHost.Api.Mcp;
using EazyHost.Api.Mcp.Tools;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Xunit;

namespace EazyHost.UnitTests;

public class McpServerTests
{
    [Fact]
    public void McpToolDiscovery_FindsAllDomainToolsWithUniqueNames()
    {
        var toolMethods = typeof(McpExtensions).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .Where(attr => attr != null)
            .ToList();

        Assert.NotEmpty(toolMethods);
        var names = toolMethods.Select(a => a!.Name).ToList();
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());

        Assert.Contains("list_vms", names);
        Assert.Contains("deploy_vm", names);
        Assert.Contains("vm_power_action", names);
        Assert.Contains("create_vm_snapshot", names);
        Assert.Contains("list_docker_apps", names);
        Assert.Contains("deploy_docker_app", names);
        Assert.Contains("run_vm_script", names);
        Assert.Contains("list_vm_plans", names);
        Assert.Contains("list_os_templates", names);
        Assert.Contains("get_monitoring_overview", names);
        Assert.Contains("list_alert_incidents", names);
        Assert.Contains("get_admin_overview", names);
        Assert.Contains("list_nodes", names);
        Assert.Contains("list_ip_groups", names);
    }

    [Fact]
    public async Task McpApiKeyAuthHandler_ValidXApiKey_AuthenticatesAsConfiguredAdmin()
    {
        using var db = TestDbFactory.Create();
        var admin = new ApplicationUser
        {
            Id = "admin-1",
            UserName = "admin@eazyhost.local",
            NormalizedUserName = "ADMIN@EAZYHOST.LOCAL",
            Email = "admin@eazyhost.local",
            NormalizedEmail = "ADMIN@EAZYHOST.LOCAL",
            FullName = "Platform Admin"
        };
        db.Users.Add(admin);
        await db.SaveChangesAsync();

        var handler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "mcp-secret-key-2026", ApiKeyUserEmail = "admin@eazyhost.local" },
            ctx => ctx.Request.Headers[McpApiKeyAuthenticationDefaults.HeaderName] = "mcp-secret-key-2026");

        var result = await handler.AuthenticateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal("admin-1", result.Principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.True(result.Principal!.IsInRole(DbSeeder.AdminRole));
        Assert.Equal("mcp_static_key", result.Principal!.FindFirstValue("auth_method"));
    }

    [Fact]
    public async Task McpApiKeyAuthHandler_ValidBearerApiKey_Authenticates()
    {
        using var db = TestDbFactory.Create();
        var handler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "mcp-secret-key-2026" },
            ctx => ctx.Request.Headers.Authorization = "Bearer mcp-secret-key-2026");

        var result = await handler.AuthenticateAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.Principal!.IsInRole(DbSeeder.AdminRole));
    }

    [Fact]
    public async Task McpApiKeyAuthHandler_InvalidXApiKey_FailsClosed()
    {
        using var db = TestDbFactory.Create();
        var handler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "mcp-secret-key-2026" },
            ctx => ctx.Request.Headers[McpApiKeyAuthenticationDefaults.HeaderName] = "wrong-key");

        var result = await handler.AuthenticateAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task McpApiKeyAuthHandler_JwtBearerToken_ReturnsNoResultForJwtHandler()
    {
        using var db = TestDbFactory.Create();
        var handler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "mcp-secret-key-2026" },
            ctx => ctx.Request.Headers.Authorization = "Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig");

        var result = await handler.AuthenticateAsync();

        Assert.True(result.None);
    }

    [Fact]
    public async Task VmMcpTools_ScopesListVmsByRbacAndValidatesActions()
    {
        using var db = TestDbFactory.Create();
        var (owner, other, node, plan, template) = await SeedBaseInfrastructureAsync(db);

        var vmOwned = new VirtualMachine
        {
            UserId = owner.Id,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "owner-vm",
            Status = VmStatus.Running,
            ProxmoxVmId = 201
        };
        var vmOther = new VirtualMachine
        {
            UserId = other.Id,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "private-other-vm",
            Status = VmStatus.Running,
            ProxmoxVmId = 202
        };
        db.VirtualMachines.AddRange(vmOwned, vmOther);
        await db.SaveChangesAsync();

        var userTools = new VmMcpTools(db, new StubVmService(), new StubProxmoxService(), new FakeMcpUserContext(owner.Id, owner.FullName, isAdmin: false));
        var adminTools = new VmMcpTools(db, new StubVmService(), new StubProxmoxService(), new FakeMcpUserContext("admin-1", "Admin", isAdmin: true));

        var userJson = await userTools.ListVmsAsync();
        using (var doc = JsonDocument.Parse(userJson))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
            Assert.Equal("owner-vm", doc.RootElement.GetProperty("vms")[0].GetProperty("hostname").GetString());
        }

        var adminJson = await adminTools.ListVmsAsync();
        using (var doc = JsonDocument.Parse(adminJson))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("count").GetInt32());
        }

        await Assert.ThrowsAsync<McpException>(() => userTools.GetVmAsync(vmOther.Id));
        await Assert.ThrowsAsync<McpException>(() => userTools.PowerActionAsync(vmOwned.Id, "Explode"));
    }

    [Fact]
    public async Task AdminInfrastructureMcpTools_EnforcesAdminRoleAndReturnsCounts()
    {
        using var db = TestDbFactory.Create();
        var (owner, _, node, _, _) = await SeedBaseInfrastructureAsync(db);

        var group = new IpGroup { Name = "LAN Pool", NetworkCidr = "10.0.10.0/24", CidrPrefix = 24, Gateway = "10.0.10.1" };
        db.IpGroups.Add(group);
        db.IpAddresses.AddRange(
            new IpAddress { Address = "10.0.10.10", Gateway = "10.0.10.1", CidrPrefix = 24, IpGroupId = group.Id, ProxmoxNodeId = node.Id },
            new IpAddress { Address = "10.0.10.11", Gateway = "10.0.10.1", CidrPrefix = 24, IpGroupId = group.Id, ProxmoxNodeId = node.Id, IsReserved = true });
        await db.SaveChangesAsync();

        var userTools = new AdminInfrastructureMcpTools(db, new StubProxmoxService(), new StubVmService(), new FakeMcpUserContext(owner.Id, owner.FullName, isAdmin: false));
        await Assert.ThrowsAsync<McpException>(() => userTools.GetAdminOverviewAsync());
        await Assert.ThrowsAsync<McpException>(() => userTools.ListIpGroupsAsync());

        var adminTools = new AdminInfrastructureMcpTools(db, new StubProxmoxService(), new StubVmService(), new FakeMcpUserContext("admin-1", "Admin", isAdmin: true));
        var overviewJson = await adminTools.GetAdminOverviewAsync();
        using (var doc = JsonDocument.Parse(overviewJson))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("totalIps").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("freeIps").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("activeNodes").GetInt32());
        }

        var groupsJson = await adminTools.ListIpGroupsAsync();
        using (var doc = JsonDocument.Parse(groupsJson))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("count").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("groups")[0].GetProperty("freeIps").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("groups")[0].GetProperty("reservedIps").GetInt32());
        }
    }

    [Fact]
    public async Task DockerAppMcpTools_MasksSecretsAndEnforcesProjectMembership()
    {
        using var db = TestDbFactory.Create();
        var (member, outsider, node, _, _) = await SeedBaseInfrastructureAsync(db);

        var project = new Project { Name = "Core Apps", Slug = "core-apps", CreatedByUserId = member.Id };
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = member.Id, Role = ProjectRole.Viewer });

        var tpl = new DockerAppTemplate
        {
            Name = "Postgres",
            Slug = "postgres",
            Category = "Databases",
            ComposeYaml = "services:\n  db:\n    image: postgres:16\n",
            Variables =
            {
                new DockerAppVariable { Key = "POSTGRES_USER", Label = "User", Type = DockerAppVariableType.String },
                new DockerAppVariable { Key = "POSTGRES_PASSWORD", Label = "Password", Type = DockerAppVariableType.Secret }
            }
        };
        db.DockerAppTemplates.Add(tpl);

        var instance = new DockerAppInstance
        {
            ProjectId = project.Id,
            DockerHostNodeId = node.Id,
            TemplateId = tpl.Id,
            Name = "Primary DB",
            StackSlug = "primary-db",
            Status = DockerAppStatus.Running
        };
        db.DockerAppInstances.Add(instance);
        await db.SaveChangesAsync();

        var dockerSvc = new StubDockerAppService(new Dictionary<string, string>
        {
            ["POSTGRES_USER"] = "appuser",
            ["POSTGRES_PASSWORD"] = "super-secret-db-pass"
        });

        var memberTools = new DockerAppMcpTools(db, dockerSvc, new FakeMcpUserContext(member.Id, member.FullName, isAdmin: false));
        var outsiderTools = new DockerAppMcpTools(db, dockerSvc, new FakeMcpUserContext(outsider.Id, outsider.FullName, isAdmin: false));

        var appJson = await memberTools.GetDockerAppAsync(instance.Id);
        Assert.DoesNotContain("super-secret-db-pass", appJson);
        using (var doc = JsonDocument.Parse(appJson))
        {
            var envVars = doc.RootElement.GetProperty("envVars");
            Assert.Equal("appuser", envVars.GetProperty("POSTGRES_USER").GetString());
            Assert.Equal("••••••••", envVars.GetProperty("POSTGRES_PASSWORD").GetString());
        }

        await Assert.ThrowsAsync<McpException>(() => outsiderTools.GetDockerAppAsync(instance.Id));
        await Assert.ThrowsAsync<McpException>(() => memberTools.ExecuteDockerAppActionAsync(instance.Id, "Uninstall"));
    }

    [Fact]
    public async Task McpApiKeyService_CreateValidateRevokeAndExpirationLifecycle()
    {
        using var db = TestDbFactory.Create();
        var user = new ApplicationUser
        {
            Id = "u-key-1",
            UserName = "dev@eazyhost.local",
            NormalizedUserName = "DEV@EAZYHOST.LOCAL",
            Email = "dev@eazyhost.local",
            NormalizedEmail = "DEV@EAZYHOST.LOCAL",
            FullName = "Dev User"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var userManager = CreateUserManager(db);
        var svc = new McpApiKeyService(db, userManager);

        // Non-admin cannot create FullAdmin key
        var denied = await svc.CreateAsync(user.Id, isAdmin: false, new CreateMcpApiKeyRequest
        {
            Name = "Escalation Attempt",
            Scope = McpApiKeyScope.FullAdmin
        });
        Assert.False(denied.Success);

        // Valid ReadOnly key creation
        var created = await svc.CreateAsync(user.Id, isAdmin: false, new CreateMcpApiKeyRequest
        {
            Name = "Cursor IDE",
            Scope = McpApiKeyScope.ReadOnly,
            ExpiresInDays = 30
        });
        Assert.True(created.Success);
        Assert.StartsWith(McpApiKeyService.KeyTokenPrefix, created.Data!.PlaintextKey);

        // Plaintext key is NOT stored in DB; only SHA-256 hash is stored
        var stored = await db.McpApiKeys.SingleAsync();
        Assert.NotEqual(created.Data.PlaintextKey, stored.KeyHash);
        Assert.Equal(64, stored.KeyHash.Length);

        // Validate succeeds and records LastUsedAtUtc / LastUsedIp
        var validated = await svc.ValidateKeyAsync(created.Data.PlaintextKey, "10.0.0.42");
        Assert.NotNull(validated);
        Assert.Equal(user.Id, validated!.UserId);
        Assert.Equal(McpApiKeyScope.ReadOnly, validated.Scope);
        Assert.Equal("10.0.0.42", (await db.McpApiKeys.SingleAsync()).LastUsedIp);

        // Wrong key returns null
        Assert.Null(await svc.ValidateKeyAsync("ezm_definitely_invalid_key"));

        // Non-owner non-admin cannot revoke
        var revokeDenied = await svc.RevokeAsync(stored.Id, "other-user", isAdmin: false);
        Assert.False(revokeDenied.Success);

        // Owner revokes -> validation fails
        var revoked = await svc.RevokeAsync(stored.Id, user.Id, isAdmin: false);
        Assert.True(revoked.Success);
        Assert.Null(await svc.ValidateKeyAsync(created.Data.PlaintextKey));

        // Expired key fails validation
        var expCreated = await svc.CreateAsync(user.Id, isAdmin: false, new CreateMcpApiKeyRequest
        {
            Name = "Expiring Key",
            Scope = McpApiKeyScope.ReadWrite,
            ExpiresInDays = 1
        });
        var expEntity = await db.McpApiKeys.FirstAsync(k => k.Id == expCreated.Data!.Key.Id);
        expEntity.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5);
        await db.SaveChangesAsync();

        Assert.Null(await svc.ValidateKeyAsync(expCreated.Data!.PlaintextKey));
    }

    [Fact]
    public async Task McpApiKeyAuthHandler_DatabaseKey_AuthenticatesUserAndPreservesScope()
    {
        using var db = TestDbFactory.Create();
        var user = new ApplicationUser
        {
            Id = "u-db-1",
            UserName = "ops@eazyhost.local",
            NormalizedUserName = "OPS@EAZYHOST.LOCAL",
            Email = "ops@eazyhost.local",
            NormalizedEmail = "OPS@EAZYHOST.LOCAL",
            FullName = "Ops Engineer"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var svc = new McpApiKeyService(db, CreateUserManager(db));
        var created = await svc.CreateAsync(user.Id, isAdmin: false, new CreateMcpApiKeyRequest
        {
            Name = "Monitoring Agent",
            Scope = McpApiKeyScope.ReadOnly
        });
        var plaintext = created.Data!.PlaintextKey;

        // X-Api-Key works
        var xHeaderHandler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "" },
            ctx => ctx.Request.Headers[McpApiKeyAuthenticationDefaults.HeaderName] = plaintext);
        var xResult = await xHeaderHandler.AuthenticateAsync();
        Assert.True(xResult.Succeeded);
        Assert.Equal(user.Id, xResult.Principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(McpApiKeyScope.ReadOnly.ToString(), xResult.Principal!.FindFirstValue(McpClaimTypes.Scope));
        Assert.Equal("mcp_db_key", xResult.Principal!.FindFirstValue("auth_method"));

        // Authorization: Bearer ezm_... works
        var bearerHandler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "" },
            ctx => ctx.Request.Headers.Authorization = $"Bearer {plaintext}");
        var bearerResult = await bearerHandler.AuthenticateAsync();
        Assert.True(bearerResult.Succeeded);
        Assert.Equal(user.Id, bearerResult.Principal!.FindFirstValue(ClaimTypes.NameIdentifier));

        // Revoked ezm_... key fails closed
        await svc.RevokeAsync(created.Data.Key.Id, user.Id, isAdmin: false);
        var revokedHandler = await CreateAuthHandlerAsync(
            db,
            new McpOptions { ApiKey = "" },
            ctx => ctx.Request.Headers.Authorization = $"Bearer {plaintext}");
        var revokedResult = await revokedHandler.AuthenticateAsync();
        Assert.False(revokedResult.Succeeded);
        Assert.NotNull(revokedResult.Failure);
    }

    [Fact]
    public async Task McpScopeEnforcement_ReadOnlyBlocksMutationsAndReadWriteBlocksFullAdminWrites()
    {
        using var db = TestDbFactory.Create();
        var (owner, _, node, plan, template) = await SeedBaseInfrastructureAsync(db);
        var vm = new VirtualMachine
        {
            UserId = owner.Id,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = "scope-vm",
            Status = VmStatus.Running,
            ProxmoxVmId = 205
        };
        db.VirtualMachines.Add(vm);
        await db.SaveChangesAsync();

        var readOnlyCtx = new FakeMcpUserContext("admin-1", "Admin", isAdmin: true, keyScope: McpApiKeyScope.ReadOnly);
        var readWriteCtx = new FakeMcpUserContext("admin-1", "Admin", isAdmin: true, keyScope: McpApiKeyScope.ReadWrite);
        var fullAdminCtx = new FakeMcpUserContext("admin-1", "Admin", isAdmin: true, keyScope: McpApiKeyScope.FullAdmin);

        var roVmTools = new VmMcpTools(db, new StubVmService(), new StubProxmoxService(), readOnlyCtx);
        var roAdminTools = new AdminInfrastructureMcpTools(db, new StubProxmoxService(), new StubVmService(), readOnlyCtx);
        var rwAdminTools = new AdminInfrastructureMcpTools(db, new StubProxmoxService(), new StubVmService(), readWriteCtx);
        var faAdminTools = new AdminInfrastructureMcpTools(db, new StubProxmoxService(), new StubVmService(), fullAdminCtx);

        // ReadOnly admin can read VMs and admin overview, but cannot mutate
        Assert.Contains("scope-vm", await roVmTools.ListVmsAsync());
        Assert.Contains("activeNodes", await roAdminTools.GetAdminOverviewAsync());
        await Assert.ThrowsAsync<McpException>(() => roVmTools.PowerActionAsync(vm.Id, "Reboot"));
        await Assert.ThrowsAsync<McpException>(() => roVmTools.DeleteVmAsync(vm.Id));

        // ReadWrite admin cannot call FullAdmin write tool; FullAdmin succeeds
        await Assert.ThrowsAsync<McpException>(() => rwAdminTools.ImportProxmoxVmsAsync());
        Assert.Contains("imported", await faAdminTools.ImportProxmoxVmsAsync());
    }

    [Fact]
    public async Task StreamableHttpMcpEndpoint_EnforcesAuthAndListsToolsOverJsonRpc()
    {
        var dbName = $"McpHttpTest-{Guid.NewGuid():N}";
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mcp:Enabled"] = "true",
            ["Mcp:Route"] = "/mcp",
            ["Mcp:ApiKey"] = "e2e-mcp-key-2026",
            ["Mcp:ServerName"] = "EazyHost"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Services.AddDbContext<EazyHostDbContext>(o => o.UseInMemoryDatabase(dbName));
        builder.Services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<EazyHostDbContext>();
        builder.Services.AddScoped<IMcpApiKeyService, McpApiKeyService>();
        builder.Services.AddSingleton<IVmService, StubVmService>();
        builder.Services.AddSingleton<IProxmoxService, StubProxmoxService>();
        builder.Services.AddSingleton<IDockerAppService>(_ => new StubDockerAppService(new()));
        builder.Services.AddEazyHostMcp(builder.Configuration);

        builder.Services.AddAuthentication(McpApiKeyAuthenticationDefaults.AuthenticationScheme)
            .AddScheme<McpApiKeyAuthenticationOptions, McpApiKeyAuthenticationHandler>(
                McpApiKeyAuthenticationDefaults.AuthenticationScheme,
                _ => { });

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(McpApiKeyAuthenticationDefaults.PolicyName, policy =>
            {
                policy.AddAuthenticationSchemes(McpApiKeyAuthenticationDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
            });
        });

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapEazyHostMcp();

        // Seed a DB-backed MCP key before starting requests
        string dbPlaintextKey;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
            var user = new ApplicationUser
            {
                Id = "http-user-1",
                UserName = "http@eazyhost.local",
                NormalizedUserName = "HTTP@EAZYHOST.LOCAL",
                Email = "http@eazyhost.local",
                NormalizedEmail = "HTTP@EAZYHOST.LOCAL",
                FullName = "HTTP User"
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var keySvc = scope.ServiceProvider.GetRequiredService<IMcpApiKeyService>();
            var created = await keySvc.CreateAsync(user.Id, isAdmin: false, new CreateMcpApiKeyRequest
            {
                Name = "E2E DB Key",
                Scope = McpApiKeyScope.ReadOnly
            });
            dbPlaintextKey = created.Data!.PlaintextKey;
        }

        await app.StartAsync();
        try
        {
            var baseAddress = app.Urls.Single();
            using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

            const string listToolsRpc = """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""";

            // 1. Unauthenticated request is rejected with 401
            using (var unauthReq = new HttpRequestMessage(HttpMethod.Post, "/mcp"))
            {
                unauthReq.Headers.Accept.ParseAdd("application/json");
                unauthReq.Headers.Accept.ParseAdd("text/event-stream");
                unauthReq.Content = new StringContent(listToolsRpc, System.Text.Encoding.UTF8, "application/json");
                var unauthResp = await client.SendAsync(unauthReq);
                Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthResp.StatusCode);
            }

            // 2. Wrong API key is rejected with 401
            using (var badReq = new HttpRequestMessage(HttpMethod.Post, "/mcp"))
            {
                badReq.Headers.Add(McpApiKeyAuthenticationDefaults.HeaderName, "wrong-key");
                badReq.Headers.Accept.ParseAdd("application/json");
                badReq.Headers.Accept.ParseAdd("text/event-stream");
                badReq.Content = new StringContent(listToolsRpc, System.Text.Encoding.UTF8, "application/json");
                var badResp = await client.SendAsync(badReq);
                Assert.Equal(System.Net.HttpStatusCode.Unauthorized, badResp.StatusCode);
            }

            // 3. Valid static X-Api-Key succeeds and returns registered MCP tools
            using (var okReq = new HttpRequestMessage(HttpMethod.Post, "/mcp"))
            {
                okReq.Headers.Add(McpApiKeyAuthenticationDefaults.HeaderName, "e2e-mcp-key-2026");
                okReq.Headers.Accept.ParseAdd("application/json");
                okReq.Headers.Accept.ParseAdd("text/event-stream");
                okReq.Content = new StringContent(listToolsRpc, System.Text.Encoding.UTF8, "application/json");
                var okResp = await client.SendAsync(okReq);
                var body = await okResp.Content.ReadAsStringAsync();

                Assert.Equal(System.Net.HttpStatusCode.OK, okResp.StatusCode);
                Assert.Contains("list_vms", body);
                Assert.Contains("deploy_docker_app", body);
                Assert.Contains("get_monitoring_overview", body);
            }

            // 4. Valid database-backed MCP API key succeeds via X-Api-Key
            using (var dbKeyReq = new HttpRequestMessage(HttpMethod.Post, "/mcp"))
            {
                dbKeyReq.Headers.Add(McpApiKeyAuthenticationDefaults.HeaderName, dbPlaintextKey);
                dbKeyReq.Headers.Accept.ParseAdd("application/json");
                dbKeyReq.Headers.Accept.ParseAdd("text/event-stream");
                dbKeyReq.Content = new StringContent(listToolsRpc, System.Text.Encoding.UTF8, "application/json");
                var dbKeyResp = await client.SendAsync(dbKeyReq);
                var body = await dbKeyResp.Content.ReadAsStringAsync();

                Assert.Equal(System.Net.HttpStatusCode.OK, dbKeyResp.StatusCode);
                Assert.Contains("list_vms", body);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static UserManager<ApplicationUser> CreateUserManager(EazyHostDbContext db)
    {
        var store = new UserStore<ApplicationUser>(db);
        return new UserManager<ApplicationUser>(
            store,
            Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<ApplicationUser>>.Instance);
    }

    private static async Task<McpApiKeyAuthenticationHandler> CreateAuthHandlerAsync(
        EazyHostDbContext db,
        McpOptions mcpOptions,
        Action<HttpContext> configureRequest)
    {
        var userManager = CreateUserManager(db);
        var apiKeyService = new McpApiKeyService(db, userManager);

        var optionsMonitor = new StaticOptionsMonitor<McpApiKeyAuthenticationOptions>(new McpApiKeyAuthenticationOptions());
        var mcpOptionsMonitor = new StaticOptionsMonitor<McpOptions>(mcpOptions);

        var handler = new McpApiKeyAuthenticationHandler(
            optionsMonitor,
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            mcpOptionsMonitor,
            userManager,
            apiKeyService);

        var context = new DefaultHttpContext();
        configureRequest(context);

        await handler.InitializeAsync(
            new AuthenticationScheme(
                McpApiKeyAuthenticationDefaults.AuthenticationScheme,
                null,
                typeof(McpApiKeyAuthenticationHandler)),
            context);

        return handler;
    }

    private static async Task<(ApplicationUser Owner, ApplicationUser Other, ProxmoxNode Node, VmPlan Plan, OsTemplate Template)> SeedBaseInfrastructureAsync(EazyHostDbContext db)
    {
        var owner = new ApplicationUser { Id = "user-1", Email = "owner@eazyhost.local", UserName = "owner@eazyhost.local", FullName = "Owner User" };
        var other = new ApplicationUser { Id = "user-2", Email = "other@eazyhost.local", UserName = "other@eazyhost.local", FullName = "Other User" };
        var cluster = new ProxmoxCluster { Name = "Primary", Slug = "primary", HypervisorType = HypervisorType.Proxmox };
        var node = new ProxmoxNode { Name = "PVE-01", Host = "10.0.0.10", NodeName = "pve1", ProxmoxClusterId = cluster.Id, IsActive = true };
        var plan = new VmPlan { Name = "Starter", Slug = "starter", CpuCores = 2, MemoryMb = 2048, DiskGb = 40, IsActive = true };
        var template = new OsTemplate { Name = "Ubuntu 24.04", Slug = "ubuntu-2404", ProxmoxClusterId = cluster.Id, ProxmoxTemplateVmId = 9000, IsActive = true };

        db.Users.AddRange(owner, other);
        db.ProxmoxClusters.Add(cluster);
        db.ProxmoxNodes.Add(node);
        db.VmPlans.Add(plan);
        db.OsTemplates.Add(template);
        await db.SaveChangesAsync();

        return (owner, other, node, plan, template);
    }

    private sealed class FakeMcpUserContext(string userId, string displayName, bool isAdmin, McpApiKeyScope? keyScope = null) : IMcpUserContext
    {
        public bool IsAuthenticated => !string.IsNullOrWhiteSpace(userId);
        public string UserId => userId;
        public string DisplayName => displayName;
        public bool IsAdmin => isAdmin;
        public McpApiKeyScope? KeyScope => keyScope;

        public void RequireAuthenticated()
        {
            if (!IsAuthenticated) throw new McpException("Authentication required.");
        }

        public void RequireWrite()
        {
            RequireAuthenticated();
            if (KeyScope == McpApiKeyScope.ReadOnly)
                throw new McpException("ReadOnly key cannot perform write operations.");
        }

        public void RequireAdmin(bool writeOperation = false)
        {
            RequireAuthenticated();
            if (!IsAdmin) throw new McpException("Administrator role is required.");
            if (writeOperation)
            {
                RequireWrite();
                if (KeyScope.HasValue && KeyScope.Value != McpApiKeyScope.FullAdmin)
                    throw new McpException("FullAdmin scope is required.");
            }
        }

        public async Task<bool> HasProjectRoleAsync(EazyHostDbContext db, Guid projectId, ProjectRole minimumRole, CancellationToken ct = default)
        {
            RequireAuthenticated();
            if (IsAdmin) return true;
            var member = db.ProjectMembers.FirstOrDefault(m => m.ProjectId == projectId && m.UserId == UserId);
            await Task.CompletedTask;
            return member != null && member.Role >= minimumRole;
        }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubVmService : IVmService
    {
        public Task<ServiceResult<VirtualMachine>> DeployVmAsync(string userId, VmDeployRequest request, CancellationToken ct = default) => Task.FromResult(ServiceResult<VirtualMachine>.Fail("Not implemented"));
        public Task<ServiceResult> RebuildVmAsync(string userId, Guid vmId, VmRebuildRequest request, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> ResizeVmAsync(string userId, Guid vmId, Guid newPlanId, bool autoReboot = true, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> MigrateVmAsync(string userId, Guid vmId, VmMigrateRequest request, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> CreateSnapshotAsync(string userId, Guid vmId, string name, string? description, bool includeRam, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> RollbackSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> DeleteSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> CreateBackupAsync(string userId, Guid vmId, string storage, string mode = "snapshot", string? notes = null, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> RestoreBackupAsync(string userId, Guid vmId, string backupVolId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> DeleteVmAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult> PowerActionAsync(string userId, Guid vmId, VmPowerAction action, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult<ProxmoxVmStats>> GetVmStatsAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult<ProxmoxVmStats>.Ok(new ProxmoxVmStats { Status = "running" }));
        public Task<ServiceResult<string>> RevealInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult<string>.Fail("Not stored"));
        public Task<ServiceResult> RemoveInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult<VirtualMachineShare>> ShareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetEmail, VmSharePermission permission, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult<VirtualMachineShare>.Fail("Not implemented"));
        public Task<ServiceResult> UnshareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetUserId, bool isAdmin = false, CancellationToken ct = default) => Task.FromResult(ServiceResult.Ok());
        public Task<ServiceResult<int>> ImportExistingVmsFromProxmoxAsync(string adminUserId, Guid? clusterId = null, Guid? nodeId = null, CancellationToken ct = default) => Task.FromResult(ServiceResult<int>.Ok(0));
    }

    private sealed class StubProxmoxService : IProxmoxService
    {
        public Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new ProxmoxNodeStatus { IsOnline = true });
        public Task<int> GetNextAvailableVmIdAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(200);
        public Task<int> GetNextAvailableTemplateVmIdAsync(ProxmoxNode node, int rangeStart = 9000, int rangeEnd = 9999, CancellationToken ct = default) => Task.FromResult(9000);
        public Task<string?> FindVmNodeAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult<string?>(node.NodeName);
        public Task<string> CloneTemplateAsync(ProxmoxNode node, int templateVmId, int newVmId, string name, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> CloneTemplateOnNodeAsync(ProxmoxNode node, string sourceNodeName, int templateVmId, int newVmId, string name, string? storage = null, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> MigrateVmAsync(ProxmoxNode node, string sourceNodeName, int vmId, string targetNodeName, bool online, string? targetStorage = null, bool withLocalDisks = true, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task ConvertToTemplateAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> DeleteVmOnNodeAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task ConfigureVmAsync(ProxmoxNode node, int vmId, int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, string? description = null, OsFamily osFamily = OsFamily.Linux, CancellationToken ct = default) => Task.CompletedTask;
        public Task ResizeDiskAsync(ProxmoxNode node, int vmId, string diskName, int sizeGb, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> PowerActionAsync(ProxmoxNode node, int vmId, VmPowerAction action, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> DeleteVmAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task WaitForTaskAsync(ProxmoxNode node, string upid, CancellationToken ct = default) => Task.CompletedTask;
        public Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult(new ProxmoxVmStats { Status = "running" });
        public Task<ProxmoxConsoleTicket> CreateVncTicketAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult(new ProxmoxConsoleTicket());
        public Task<System.Net.WebSockets.ClientWebSocket> ConnectVncWebSocketAsync(ProxmoxNode node, int vmId, ProxmoxConsoleTicket ticket, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxClusterVmInfo>());
        public Task<ProxmoxVmHardwareConfig> GetVmHardwareConfigAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult(new ProxmoxVmHardwareConfig());
        public Task UpdateVmConfigAsync(ProxmoxNode node, int vmId, Dictionary<string, string> parameters, CancellationToken ct = default) => Task.CompletedTask;
        public Task ResizeDiskByDeltaAsync(ProxmoxNode node, int vmId, string diskName, int addGb, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> AddDiskAsync(ProxmoxNode node, int vmId, ProxmoxAddDiskRequest request, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<List<ProxmoxVmSnapshotInfo>> ListSnapshotsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxVmSnapshotInfo>());
        public Task<string> CreateSnapshotAsync(ProxmoxNode node, int vmId, string name, string? description, bool includeRam, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> RollbackSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> DeleteSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<List<ProxmoxBackupStorageInfo>> ListBackupStoragesAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxBackupStorageInfo>());
        public Task<List<ProxmoxVmBackupInfo>> ListVmBackupsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxVmBackupInfo>());
        public Task<string> CreateBackupAsync(ProxmoxNode node, int vmId, string storage, string mode = "snapshot", string? notes = null, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<string> RestoreBackupAsync(ProxmoxNode node, int vmId, string backupVolId, string? targetStorage = null, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<ProxmoxDiskSmartInfo> GetDiskSmartAsync(ProxmoxNode node, string diskPath, CancellationToken ct = default) => Task.FromResult(new ProxmoxDiskSmartInfo());
        public Task<ProxmoxNodeBuildResources> GetNodeBuildResourcesAsync(ProxmoxNode node, CancellationToken ct = default) => Task.FromResult(new ProxmoxNodeBuildResources());
        public Task<string> DownloadIsoFromUrlAsync(ProxmoxNode node, string storage, string url, string filename, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task<ProxmoxTaskStatusInfo> GetTaskStatusAsync(ProxmoxNode node, string upid, CancellationToken ct = default) => Task.FromResult(new ProxmoxTaskStatusInfo());
        public Task<string> CreateTemplateBuilderVmAsync(ProxmoxNode node, ProxmoxCreateBuilderVmRequest request, CancellationToken ct = default) => Task.FromResult("UPID");
        public Task FinalizeBuilderVmToTemplateAsync(ProxmoxNode node, int vmId, string? cloudInitStorage, bool attachCloudInitDrive, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubDockerAppService(Dictionary<string, string> decryptedEnv) : IDockerAppService
    {
        public Task<List<ProxmoxNode>> GetAccessibleDockerHostsAsync(string userId, bool isSystemAdmin, CancellationToken ct = default) => Task.FromResult(new List<ProxmoxNode>());
        public Task<Dictionary<string, string>> BuildDeployDefaultsAsync(DockerAppTemplate template, ProxmoxNode? targetNode, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, string>());
        public Task<int> SuggestFreePortAsync(ProxmoxNode node, HashSet<int>? reserved = null, CancellationToken ct = default) => Task.FromResult(10000);
        public Task<ParsedComposeResult> ParseComposeYamlAsync(string composeYaml) => Task.FromResult(new ParsedComposeResult());
        public Task<ParsedComposeResult> ImportComposeFromUrlAsync(string sourceUrl, CancellationToken ct = default) => Task.FromResult(new ParsedComposeResult());
        public string RenderComposePreview(string baseComposeYaml, ProxmoxNode? node, string stackSlug, bool proxyEnabled, string? domainName, string? primaryService, int? primaryContainerPort) => baseComposeYaml;
        public Task<DockerAppInstance> DeployAppAsync(DeployDockerAppRequest request, string userId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<DockerAgentCommandResult> ExecuteActionAsync(Guid instanceId, DockerAppJobAction action, string userId, CancellationToken ct = default) => Task.FromResult(new DockerAgentCommandResult { Success = true });
        public Task<DockerAgentCommandResult> UpdateConfigAndApplyAsync(Guid instanceId, UpdateDockerAppConfigRequest request, string userId, CancellationToken ct = default) => Task.FromResult(new DockerAgentCommandResult { Success = true });
        public Task<DockerAgentLogsResponse> GetLogsAsync(Guid instanceId, string? service = null, int tail = 200, CancellationToken ct = default) => Task.FromResult(new DockerAgentLogsResponse { Logs = "ok" });
        public Task<DockerAgentStackInfo?> SyncInstanceStatusAsync(Guid instanceId, CancellationToken ct = default) => Task.FromResult<DockerAgentStackInfo?>(new DockerAgentStackInfo { Status = "Running", RunningContainers = 1, TotalContainers = 1 });
        public Task<DockerAgentCommandResult> UninstallAppAsync(Guid instanceId, bool removeVolumes, string userId, CancellationToken ct = default) => Task.FromResult(new DockerAgentCommandResult { Success = true });
        public Dictionary<string, string> DecryptEnvVars(DockerAppInstance instance) => new(decryptedEnv);
    }
}
