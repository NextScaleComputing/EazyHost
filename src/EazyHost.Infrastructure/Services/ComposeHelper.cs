using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Infrastructure.Services;

public static partial class ComposeHelper
{
    private const string SecretCharset = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    [GeneratedRegex(@"\$\{([A-Za-z_][A-Za-z0-9_]*)(?:(?::?-|\?\s*)([^}]*))?\}", RegexOptions.Compiled)]
    private static partial Regex EnvVarRegex();

    [GeneratedRegex(@"^\s{2}([a-zA-Z0-9_-]+):\s*$", RegexOptions.Compiled)]
    private static partial Regex TopLevelServiceRegex();

    [GeneratedRegex(@"['""]?(?:\$\{[^}]+\}|\d+):(\d+)(?:/(?:tcp|udp))?['""]?", RegexOptions.Compiled)]
    private static partial Regex PortMappingRegex();

    [GeneratedRegex("[^a-z0-9-]+", RegexOptions.Compiled)]
    private static partial Regex NonSlugRegex();

    public static string NormalizeSlug(string input)
    {
        var cleaned = NonSlugRegex().Replace((input ?? "app").Trim().ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "app";
        return cleaned.Length > 50 ? cleaned[..50].TrimEnd('-') : cleaned;
    }

    public static string GenerateSecret(int length = 24)
    {
        var bytes = RandomNumberGenerator.GetBytes(length);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
            chars[i] = SecretCharset[bytes[i] % SecretCharset.Length];
        return new string(chars);
    }

    public static ParsedComposeResult ParseCompose(string composeYaml)
    {
        var result = new ParsedComposeResult { ComposeYaml = composeYaml ?? string.Empty };
        if (string.IsNullOrWhiteSpace(composeYaml)) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "STACK_DATA_DIR" };
        foreach (Match match in EnvVarRegex().Matches(composeYaml))
        {
            var key = match.Groups[1].Value;
            if (!seen.Add(key)) continue;

            var defVal = match.Groups[2].Success ? match.Groups[2].Value : null;
            var (varType, autoGen) = InferVariableType(key, defVal);
            result.Variables.Add(new ParsedComposeVariable
            {
                Key = key,
                Label = HumanizeKey(key),
                Type = varType,
                DefaultValue = defVal,
                IsRequired = string.IsNullOrEmpty(defVal) || varType is DockerAppVariableType.Port or DockerAppVariableType.Secret,
                AutoGenerate = autoGen
            });
        }

        DetectPrimaryServiceAndPort(composeYaml, result);
        result.SuggestedName = result.PrimaryServiceName != null ? HumanizeKey(result.PrimaryServiceName) : null;
        return result;
    }

    public static string ConvertToRawComposeUrl(string sourceUrl)
    {
        var url = sourceUrl.Trim();
        if (url.Contains("github.com/", StringComparison.OrdinalIgnoreCase) && !url.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
        {
            if (url.Contains("/blob/", StringComparison.OrdinalIgnoreCase))
                return url.Replace("github.com/", "raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase)
                          .Replace("/blob/", "/", StringComparison.OrdinalIgnoreCase);

            var clean = url.TrimEnd('/').Replace(".git", string.Empty, StringComparison.OrdinalIgnoreCase);
            return clean.Replace("github.com/", "raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase) + "/main/docker-compose.yml";
        }

        if (url.Contains("gitlab.com/", StringComparison.OrdinalIgnoreCase) && url.Contains("/-/blob/", StringComparison.OrdinalIgnoreCase))
            return url.Replace("/-/blob/", "/-/raw/", StringComparison.OrdinalIgnoreCase);

        return url;
    }

    public static string InjectReverseProxy(
        string baseComposeYaml,
        ProxmoxNode? node,
        string stackSlug,
        bool proxyEnabled,
        string? domainName,
        string? primaryService,
        int? primaryContainerPort)
    {
        if (!proxyEnabled || node == null || node.DockerReverseProxy == DockerReverseProxyType.None || string.IsNullOrWhiteSpace(domainName))
            return baseComposeYaml;

        var service = string.IsNullOrWhiteSpace(primaryService)
            ? ParseCompose(baseComposeYaml).PrimaryServiceName
            : primaryService.Trim();
        if (string.IsNullOrWhiteSpace(service)) return baseComposeYaml;

        var port = primaryContainerPort ?? ParseCompose(baseComposeYaml).PrimaryContainerPort ?? 80;
        var network = string.IsNullOrWhiteSpace(node.DockerProxyNetwork) ? "proxy" : node.DockerProxyNetwork.Trim();
        var cleanDomain = domainName.Trim();
        var labels = BuildProxyLabels(node.DockerReverseProxy, stackSlug, cleanDomain, port);
        if (labels.Count == 0) return baseComposeYaml;

        return AppendServiceProxyDirectives(baseComposeYaml, service, labels, network);
    }

    private static List<string> BuildProxyLabels(DockerReverseProxyType proxyType, string slug, string domain, int port) => proxyType switch
    {
        DockerReverseProxyType.Traefik =>
        [
            "traefik.enable=true",
            $"traefik.http.routers.{slug}.rule=Host(`{domain}`)",
            $"traefik.http.routers.{slug}.entrypoints=websecure",
            $"traefik.http.routers.{slug}.tls=true",
            $"traefik.http.services.{slug}.loadbalancer.server.port={port}"
        ],
        DockerReverseProxyType.Caddy =>
        [
            $"caddy={domain}",
            $"caddy.reverse_proxy={{{{upstreams {port}}}}}"
        ],
        DockerReverseProxyType.NginxProxyManager =>
        [
            $"eazyhost.proxy.domain={domain}",
            $"eazyhost.proxy.port={port}"
        ],
        _ => new List<string>()
    };

    private static string AppendServiceProxyDirectives(string yaml, string targetService, List<string> labels, string proxyNetwork)
    {
        var lines = yaml.Replace("\r\n", "\n").Split('\n').ToList();
        var servicesIdx = lines.FindIndex(l => l.TrimStart() == "services:" && !l.StartsWith(' '));
        if (servicesIdx < 0) return yaml;

        var svcStart = -1;
        for (var i = servicesIdx + 1; i < lines.Count; i++)
        {
            if (lines[i].Length > 0 && !char.IsWhiteSpace(lines[i][0]) && !lines[i].StartsWith('#')) break;
            var m = TopLevelServiceRegex().Match(lines[i]);
            if (m.Success && string.Equals(m.Groups[1].Value, targetService, StringComparison.OrdinalIgnoreCase))
            {
                svcStart = i;
                break;
            }
        }
        if (svcStart < 0) return yaml;

        var svcEnd = lines.Count;
        var labelsLine = -1;
        var networksLine = -1;
        for (var i = svcStart + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && !line.StartsWith('#')) { svcEnd = i; break; }
            if (TopLevelServiceRegex().IsMatch(line)) { svcEnd = i; break; }
            if (line.StartsWith("    labels:", StringComparison.Ordinal)) labelsLine = i;
            if (line.StartsWith("    networks:", StringComparison.Ordinal)) networksLine = i;
        }

        if (labelsLine >= 0)
        {
            var insertAt = labelsLine + 1;
            foreach (var lbl in labels) lines.Insert(insertAt++, $"      - \"{lbl}\"");
            svcEnd += labels.Count;
            if (networksLine > labelsLine) networksLine += labels.Count;
        }
        else
        {
            lines.Insert(svcEnd++, "    labels:");
            foreach (var lbl in labels) lines.Insert(svcEnd++, $"      - \"{lbl}\"");
        }

        if (networksLine >= 0)
        {
            lines.Insert(networksLine + 1, $"      - {proxyNetwork}");
        }
        else
        {
            lines.Insert(svcEnd++, "    networks:");
            lines.Insert(svcEnd++, "      - default");
            lines.Insert(svcEnd++, $"      - {proxyNetwork}");
        }

        EnsureExternalNetwork(lines, proxyNetwork);
        return string.Join('\n', lines);
    }

    private static void EnsureExternalNetwork(List<string> lines, string proxyNetwork)
    {
        var topNetIdx = lines.FindIndex(l => l.TrimEnd() == "networks:" && !l.StartsWith(' '));
        if (topNetIdx < 0)
        {
            lines.Add(string.Empty);
            lines.Add("networks:");
            lines.Add($"  {proxyNetwork}:");
            lines.Add("    external: true");
            return;
        }

        var exists = false;
        for (var i = topNetIdx + 1; i < lines.Count; i++)
        {
            if (lines[i].Length > 0 && !char.IsWhiteSpace(lines[i][0]) && !lines[i].StartsWith('#')) break;
            if (lines[i].TrimStart().StartsWith($"{proxyNetwork}:", StringComparison.Ordinal)) { exists = true; break; }
        }

        if (!exists)
        {
            lines.Insert(topNetIdx + 1, "    external: true");
            lines.Insert(topNetIdx + 1, $"  {proxyNetwork}:");
        }
    }

    private static (DockerAppVariableType Type, bool AutoGen) InferVariableType(string key, string? defVal)
    {
        var upper = key.ToUpperInvariant();
        if (upper.Contains("PASSWORD") || upper.Contains("SECRET") || upper.Contains("TOKEN") || upper.EndsWith("_KEY"))
            return (DockerAppVariableType.Secret, true);
        if (upper.Contains("PORT"))
            return (DockerAppVariableType.Port, true);
        if (upper.Contains("DOMAIN") || upper.Contains("HOST") || upper.EndsWith("_URL"))
            return (DockerAppVariableType.Domain, false);
        if (upper.Contains("PATH") || upper.Contains("DIR"))
            return (DockerAppVariableType.Path, false);
        if (string.Equals(defVal, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(defVal, "false", StringComparison.OrdinalIgnoreCase))
            return (DockerAppVariableType.Boolean, false);
        return (DockerAppVariableType.String, false);
    }

    private static void DetectPrimaryServiceAndPort(string yaml, ParsedComposeResult result)
    {
        var inServices = false;
        foreach (var rawLine in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            if (!rawLine.StartsWith(' ') && rawLine.TrimEnd() == "services:") { inServices = true; continue; }
            if (inServices && rawLine.Length > 0 && !char.IsWhiteSpace(rawLine[0]) && !rawLine.StartsWith('#')) break;
            if (!inServices) continue;

            if (result.PrimaryServiceName == null)
            {
                var svc = TopLevelServiceRegex().Match(rawLine);
                if (svc.Success) result.PrimaryServiceName = svc.Groups[1].Value;
            }

            if (result.PrimaryContainerPort == null && rawLine.Contains(':'))
            {
                var pm = PortMappingRegex().Match(rawLine);
                if (pm.Success && int.TryParse(pm.Groups[1].Value, out var containerPort))
                    result.PrimaryContainerPort = containerPort;
            }
        }
    }

    private static string HumanizeKey(string key)
    {
        var parts = key.Split(['_', '-'], StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1) sb.Append(part[1..].ToLowerInvariant());
        }
        return sb.Length > 0 ? sb.ToString() : key;
    }
}

