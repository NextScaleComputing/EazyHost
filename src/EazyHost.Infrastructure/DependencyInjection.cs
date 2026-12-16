using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Logging;
using EazyHost.Infrastructure.Services;
using EazyHost.Infrastructure.Workers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddEazyHostInfrastructure(this IServiceCollection services, IConfiguration configuration, bool includeBackgroundWorker = true, string logSource = "Web")
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

        var serverVersion = new MariaDbServerVersion(new Version(11, 4, 0));

        services.AddDbContext<EazyHostDbContext>(options =>
            options.UseMySql(connectionString, serverVersion, mySqlOptions =>
            {
                mySqlOptions.EnableRetryOnFailure(3);
                mySqlOptions.MigrationsAssembly(typeof(EazyHostDbContext).Assembly.FullName);
            }));

        services.Configure<ProxmoxOptions>(configuration.GetSection(ProxmoxOptions.SectionName));
        var useMock = configuration.GetValue<bool>($"{ProxmoxOptions.SectionName}:UseMockProxmox", true);

        if (useMock)
            services.AddSingleton<IProxmoxService, MockProxmoxService>();
        else
            services.AddScoped<IProxmoxService, ProxmoxApiService>();

        var dataProtection = services.AddDataProtection()
            .SetApplicationName("EazyHost");
        var dataProtectionKeysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
        {
            Directory.CreateDirectory(dataProtectionKeysPath);
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));
        }
        services.AddHttpClient();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddScoped<IHyperVService, HyperVApiService>();
        services.AddScoped<IProxmoxBackupService, ProxmoxBackupApiService>();
        services.AddScoped<IDockerHostService, DockerHostApiService>();
        services.AddScoped<IDockerAgentService, DockerAgentApiService>();
        services.AddScoped<IDockerAppService, DockerAppService>();
        services.AddScoped<IStorageNasService, StorageNasService>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<IIpamService, IpamService>();
        services.AddScoped<IVmService, VmService>();
        services.AddSingleton<ISshScriptRunner, SshScriptRunner>();
        services.AddScoped<IVmScriptService, VmScriptService>();
        services.AddScoped<ITemplateSyncService, TemplateSyncService>();
        services.AddScoped<ITemplateBuilderService, TemplateBuilderService>();
        services.AddSingleton<ProxmoxSshMigrationRunner>();
        services.AddScoped<IVmMigrationService, VmMigrationService>();
        services.AddMemoryCache();
        services.AddHttpClient("OAuth", client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<IOAuthService, OAuthService>();

        services.Configure<EazyHost.Core.Models.MonitoringOptions>(
            configuration.GetSection(EazyHost.Core.Models.MonitoringOptions.SectionName));
        services.AddHttpClient(AlertNotificationService.WebhookHttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<MonitoringStreakTracker>();
        services.AddScoped<IAlertNotificationService, AlertNotificationService>();
        services.AddScoped<IAlertEvaluationService, AlertEvaluationService>();
        services.AddScoped<IHealthMonitorService, HealthMonitorService>();
        services.AddScoped<IAlertManagementService, AlertManagementService>();
        services.AddScoped<IMcpApiKeyService, McpApiKeyService>();

        var logChannel = new SystemLogChannel();
        services.AddSingleton(logChannel);
        services.AddSingleton<ISystemLogWriter>(logChannel);
        services.AddHostedService<SystemLogBackgroundService>();
        services.AddSingleton<ILoggerProvider>(_ => new DbSystemLoggerProvider(logChannel, logSource));

        if (includeBackgroundWorker)
        {
            services.AddHostedService<ProvisioningWorker>();
            services.AddHostedService<VmScriptWorker>();
            services.AddHostedService<TemplateSyncWorker>();
            services.AddHostedService<VmMigrationWorker>();
            services.AddHostedService<HealthMonitorWorker>();
        }

        return services;
    }

    public static IdentityBuilder AddEazyHostWebIdentity(this IServiceCollection services) =>
        services.AddIdentity<ApplicationUser, IdentityRole>(ConfigureIdentityOptions)
            .AddEntityFrameworkStores<EazyHostDbContext>()
            .AddDefaultTokenProviders();

    public static IdentityBuilder AddEazyHostApiIdentity(this IServiceCollection services) =>
        services.AddIdentityCore<ApplicationUser>(ConfigureIdentityOptions)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<EazyHostDbContext>()
            .AddDefaultTokenProviders();

    private static void ConfigureIdentityOptions(IdentityOptions options)
    {
        options.Password.RequireDigit = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = true;
        options.User.RequireUniqueEmail = true;
    }
}
