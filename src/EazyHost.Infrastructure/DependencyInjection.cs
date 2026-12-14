using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using EazyHost.Infrastructure.Workers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EazyHost.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddEazyHostInfrastructure(this IServiceCollection services, IConfiguration configuration, bool includeBackgroundWorker = true)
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

        services.AddScoped<IHyperVService, HyperVApiService>();
        services.AddScoped<IProxmoxBackupService, ProxmoxBackupApiService>();
        services.AddScoped<IStorageNasService, StorageNasService>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<IIpamService, IpamService>();
        services.AddScoped<IVmService, VmService>();

        if (includeBackgroundWorker)
            services.AddHostedService<ProvisioningWorker>();

        return services;
    }
}
