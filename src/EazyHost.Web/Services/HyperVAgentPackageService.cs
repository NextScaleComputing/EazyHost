using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace EazyHost.Web.Services;

public sealed class HyperVAgentPackageInfo
{
    public string Version { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public DateTime BuiltAtUtc { get; set; }
}

public sealed class HyperVAgentPackageService
{
    private const string ProtectorPurpose = "EazyHost.HyperVAgent.DownloadToken.v1";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly IWebHostEnvironment _env;
    private readonly ITimeLimitedDataProtector _tokenProtector;

    public HyperVAgentPackageService(IWebHostEnvironment env, IDataProtectionProvider dataProtection)
    {
        _env = env;
        _tokenProtector = dataProtection.CreateProtector(ProtectorPurpose).ToTimeLimitedDataProtector();
    }

    public HyperVAgentPackageInfo? GetCurrentPackage()
    {
        var candidateDirs = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "agents"),
            Path.Combine(_env.ContentRootPath, "agents")
        };

        foreach (var dir in candidateDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(dir, "hyperv-agent-manifest.json");
            if (!File.Exists(manifestPath)) continue;

            try
            {
                var raw = File.ReadAllText(manifestPath).TrimStart('\uFEFF').Trim();
                var manifest = JsonSerializer.Deserialize<ManifestDto>(raw, JsonOpts);
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.FileName)) continue;

                var safeFileName = Path.GetFileName(manifest.FileName);
                var zipPath = Path.Combine(dir, safeFileName);
                if (!File.Exists(zipPath)) continue;

                var fi = new FileInfo(zipPath);
                return new HyperVAgentPackageInfo
                {
                    Version = manifest.Version ?? "unknown",
                    FileName = safeFileName,
                    FullPath = zipPath,
                    SizeBytes = fi.Length,
                    Sha256 = (manifest.Sha256 ?? string.Empty).Trim().ToUpperInvariant(),
                    BuiltAtUtc = manifest.BuiltAtUtc == default ? fi.LastWriteTimeUtc : manifest.BuiltAtUtc
                };
            }
            catch
            {
                // Ignore malformed manifest and try next candidate
            }
        }

        return null;
    }

    public (string Token, DateTime ExpiresAtUtc) CreateSignedToken(string fileName, Guid? nodeId = null, TimeSpan? lifetime = null)
    {
        var ttl = lifetime ?? TimeSpan.FromHours(24);
        var expiresAt = DateTime.UtcNow.Add(ttl);
        var payload = nodeId.HasValue
            ? $"hyperv-agent:{fileName}:{nodeId.Value:N}"
            : $"hyperv-agent:{fileName}";
        var token = _tokenProtector.Protect(payload, ttl);
        return (token, expiresAt);
    }

    public bool ValidateSignedToken(string? token, string expectedFileName, out Guid? nodeId)
    {
        nodeId = null;
        if (string.IsNullOrWhiteSpace(token)) return false;
        try
        {
            var payload = _tokenProtector.Unprotect(token);
            var exact = $"hyperv-agent:{expectedFileName}";
            if (string.Equals(payload, exact, StringComparison.Ordinal))
                return true;

            var prefix = exact + ":";
            if (payload.StartsWith(prefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(payload[prefix.Length..], "N", out var parsedNodeId))
            {
                nodeId = parsedNodeId;
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public string BuildUpdatePowerShellScript(string downloadUrl, HyperVAgentPackageInfo pkg, string? apiKey = null)
    {
        var safeUrl = downloadUrl.Replace("'", "''");
        var safeFile = pkg.FileName.Replace("'", "''");
        var safeVer = pkg.Version.Replace("'", "''");
        var safeSha = pkg.Sha256.Replace("'", "''");
        var invokeLine = !string.IsNullOrWhiteSpace(apiKey)
            ? $"& $installer -ApiKey '{apiKey.Replace("'", "''")}'"
            : "& $installer";

        return $$"""
            # EazyHost Hyper-V Agent Installer / Updater (v{{safeVer}})
            $ErrorActionPreference = 'Stop'
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

            $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
            if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                throw 'Please run this command in an elevated (Run as Administrator) PowerShell window.'
            }

            $workDir = Join-Path $env:TEMP ("eazyhost-hv-update-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
            $zipPath = Join-Path $workDir '{{safeFile}}'
            $extractDir = Join-Path $workDir 'extracted'

            try {
                New-Item -ItemType Directory -Path $workDir -Force | Out-Null
                Write-Host "Downloading EazyHost.HyperVAgent v{{safeVer}}..." -ForegroundColor Cyan
                Invoke-WebRequest -Uri '{{safeUrl}}' -OutFile $zipPath -UseBasicParsing

                $expectedHash = '{{safeSha}}'
                if (-not [string]::IsNullOrWhiteSpace($expectedHash)) {
                    $actualHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToUpperInvariant()
                    if ($actualHash -ne $expectedHash.ToUpperInvariant()) {
                        throw "SHA-256 verification failed! Expected $expectedHash, got $actualHash."
                    }
                    Write-Host "SHA-256 verified ($actualHash)." -ForegroundColor Green
                }

                Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force
                $installer = Join-Path $extractDir 'install-or-update.ps1'
                if (-not (Test-Path -LiteralPath $installer)) {
                    throw 'install-or-update.ps1 was not found inside the downloaded bundle.'
                }

                {{invokeLine}}
            }
            finally {
                if (Test-Path -LiteralPath $workDir) {
                    Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
            """;
    }

    private sealed class ManifestDto
    {
        public string? Version { get; set; }
        public string? FileName { get; set; }
        public string? Sha256 { get; set; }
        public DateTime BuiltAtUtc { get; set; }
    }
}
