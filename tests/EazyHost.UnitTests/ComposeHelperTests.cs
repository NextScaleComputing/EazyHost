using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Services;
using Xunit;

namespace EazyHost.UnitTests;

public class ComposeHelperTests
{
    [Theory]
    [InlineData("My App! 01", "my-app-01")]
    [InlineData("   ---   ", "app")]
    [InlineData("WordPress_Prod", "wordpress-prod")]
    public void NormalizeSlug_SanitizesInput(string input, string expected)
    {
        Assert.Equal(expected, ComposeHelper.NormalizeSlug(input));
    }

    [Fact]
    public void GenerateSecret_ReturnsRequestedLengthAlphanumeric()
    {
        var secret = ComposeHelper.GenerateSecret(32);

        Assert.Equal(32, secret.Length);
        Assert.All(secret, c => Assert.True(char.IsLetterOrDigit(c)));
    }

    [Fact]
    public void ParseCompose_ExtractsVariablesTypesServiceAndPort()
    {
        const string yaml = """
            services:
              web_app:
                image: nginx:latest
                ports:
                  - "${APP_PORT:-8080}:80"
                environment:
                  DB_PASSWORD: ${DB_PASSWORD}
                  ENABLE_CACHE: ${ENABLE_CACHE:-true}
                  APP_DOMAIN: ${APP_DOMAIN:-app.example.com}
                  DATA: ${STACK_DATA_DIR}
            """;

        var parsed = ComposeHelper.ParseCompose(yaml);

        Assert.Equal("web_app", parsed.PrimaryServiceName);
        Assert.Equal(80, parsed.PrimaryContainerPort);
        Assert.Equal("Web App", parsed.SuggestedName);
        Assert.DoesNotContain(parsed.Variables, v => v.Key == "STACK_DATA_DIR");
        Assert.Equal(DockerAppVariableType.Port, parsed.Variables.Single(v => v.Key == "APP_PORT").Type);
        Assert.Equal(DockerAppVariableType.Secret, parsed.Variables.Single(v => v.Key == "DB_PASSWORD").Type);
        Assert.Equal(DockerAppVariableType.Boolean, parsed.Variables.Single(v => v.Key == "ENABLE_CACHE").Type);
        Assert.Equal(DockerAppVariableType.Domain, parsed.Variables.Single(v => v.Key == "APP_DOMAIN").Type);
    }

    [Theory]
    [InlineData("https://github.com/org/repo/blob/main/docker-compose.yml", "https://raw.githubusercontent.com/org/repo/main/docker-compose.yml")]
    [InlineData("https://github.com/org/repo", "https://raw.githubusercontent.com/org/repo/main/docker-compose.yml")]
    [InlineData("https://gitlab.com/org/repo/-/blob/main/compose.yml", "https://gitlab.com/org/repo/-/raw/main/compose.yml")]
    public void ConvertToRawComposeUrl_TransformsGitUrls(string input, string expected)
    {
        Assert.Equal(expected, ComposeHelper.ConvertToRawComposeUrl(input));
    }

    [Fact]
    public void InjectReverseProxy_AddsTraefikLabelsAndExternalNetwork()
    {
        const string baseYaml = """
            services:
              app:
                image: nginx:alpine
                ports:
                  - "8080:80"
            """;
        var node = new ProxmoxNode
        {
            DockerReverseProxy = DockerReverseProxyType.Traefik,
            DockerProxyNetwork = "traefik_net"
        };

        var result = ComposeHelper.InjectReverseProxy(baseYaml, node, "demo-app", true, "demo.example.com", null, null);

        Assert.Contains("traefik.enable=true", result);
        Assert.Contains("traefik.http.routers.demo-app.rule=Host(`demo.example.com`)", result);
        Assert.Contains("traefik.http.services.demo-app.loadbalancer.server.port=80", result);
        Assert.Contains("traefik_net:", result);
        Assert.Contains("external: true", result);
    }
}
