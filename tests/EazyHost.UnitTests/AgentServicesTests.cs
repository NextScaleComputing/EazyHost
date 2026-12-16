using EazyHost.Core.Security;
using EazyHost.DockerAgent.Services;
using EazyHost.HyperVAgent.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EazyHost.UnitTests;

public class AgentServicesTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("CHANGE-ME-SECRET", false)]
    [InlineData("change-me", false)]
    [InlineData("real-production-api-key-12345", true)]
    public void ApiKeyValidator_IsConfigured_DetectsUnconfiguredKeys(string? key, bool expected)
    {
        Assert.Equal(expected, ApiKeyValidator.IsConfigured(key));
    }

    [Fact]
    public void ApiKeyValidator_IsValid_MatchesExactKeyOnly()
    {
        const string configured = "super-secret-agent-key-2026";

        Assert.True(ApiKeyValidator.IsValid(configured, configured));
        Assert.False(ApiKeyValidator.IsValid("super-secret-agent-key-2025", configured));
        Assert.False(ApiKeyValidator.IsValid("short", configured));
        Assert.False(ApiKeyValidator.IsValid(null, configured));
        Assert.False(ApiKeyValidator.IsValid("CHANGE-ME", "CHANGE-ME"));
    }

    [Fact]
    public void HyperVExportSessionStore_RegisterResolveAndClose_CleansTempDirectory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"eazyhost-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var diskFile = Path.Combine(tempDir, "disk0.vhdx");
        File.WriteAllText(diskFile, "vhdx-placeholder");

        try
        {
            var store = new HyperVExportSessionStore();
            var token = HyperVExportSessionStore.GenerateToken();
            var entry = new HyperVExportSessionStore.ExportDiskEntry("sess-1", token, 0, diskFile, "disk0.vhdx", 16, 1024, "VHDX", true);

            store.RegisterSession("vm-guid-1", tempDir, [entry], TimeSpan.FromMinutes(10));

            Assert.True(store.TryResolveToken(token, out var resolved));
            Assert.Equal(diskFile, resolved!.FilePath);

            Assert.True(store.CloseSession("sess-1"));
            Assert.False(store.TryResolveToken(token, out _));
            Assert.False(Directory.Exists(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("INVALID_UPPER")]
    [InlineData("bad slug with spaces")]
    [InlineData("")]
    public async Task DockerComposeRunner_RejectsInvalidOrTraversalSlugs(string invalidSlug)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DockerAgent:StacksBasePath"] = Path.Combine(Path.GetTempPath(), "eazyhost-stacks-test")
            })
            .Build();
        var runner = new DockerComposeRunner(config, NullLogger<DockerComposeRunner>.Instance);

        await Assert.ThrowsAsync<ArgumentException>(() => runner.GetStackAsync(invalidSlug));
    }
}
