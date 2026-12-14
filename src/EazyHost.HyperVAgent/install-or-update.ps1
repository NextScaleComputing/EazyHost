param(
    [string]$InstallDir = "",
    [string]$ServiceName = "EazyHostHyperVAgent",
    [string]$ApiKey = "",
    [int]$FirewallPort = 8443
)

$ErrorActionPreference = "Stop"

$currentPrincipal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $currentPrincipal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script in an elevated (Administrator) PowerShell window."
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceExe = Join-Path $scriptDir "EazyHost.HyperVAgent.exe"
$sourceCfg = Join-Path $scriptDir "appsettings.json"

if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "EazyHost.HyperVAgent.exe was not found next to this script ($sourceExe)."
}

# Auto-detect existing service & install folder so existing appsettings.json is always preserved
$existingWmi = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if (-not $existingWmi) {
    $existingWmi = Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
        Where-Object { $_.PathName -and $_.PathName -match 'EazyHost\.HyperVAgent\.exe' } |
        Select-Object -First 1
    if ($existingWmi) {
        $ServiceName = $existingWmi.Name
        Write-Host "Detected existing service '$ServiceName'." -ForegroundColor Cyan
    }
}

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    if ($existingWmi -and $existingWmi.PathName) {
        $rawPath = $existingWmi.PathName.Trim()
        if ($rawPath.StartsWith('"')) {
            $exePath = $rawPath.Split('"')[1]
        } else {
            $exePath = $rawPath.Split(' ')[0]
        }
        $detectedDir = Split-Path -Parent $exePath
        if (-not [string]::IsNullOrWhiteSpace($detectedDir)) {
            $InstallDir = $detectedDir
            Write-Host "Detected existing install directory: $InstallDir" -ForegroundColor Cyan
        }
    }
}
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $InstallDir = "C:\EazyHostHyperVAgent"
}

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

$existingService = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existingService -and $existingService.Status -ne "Stopped") {
    Write-Host "Stopping existing service '$ServiceName'..." -ForegroundColor Cyan
    Stop-Service -Name $ServiceName -Force
    $existingService.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(30))
}

Start-Sleep -Seconds 1

$destExe = Join-Path $InstallDir "EazyHost.HyperVAgent.exe"
Copy-Item -LiteralPath $sourceExe -Destination $destExe -Force
Write-Host "Installed binary to $destExe" -ForegroundColor Green

$destCfg = Join-Path $InstallDir "appsettings.json"
if (-not (Test-Path -LiteralPath $destCfg)) {
    if (Test-Path -LiteralPath $sourceCfg) {
        Copy-Item -LiteralPath $sourceCfg -Destination $destCfg
        Write-Host "Created default $destCfg" -ForegroundColor Yellow
    }
} else {
    Write-Host "Preserved existing $destCfg (API key & settings untouched)." -ForegroundColor Gray
}

# If -ApiKey was supplied, sync it; otherwise auto-generate a strong random key when missing or CHANGE-ME
if (Test-Path -LiteralPath $destCfg) {
    $cfgObj = Get-Content -LiteralPath $destCfg -Raw | ConvertFrom-Json
    if (-not $cfgObj.HyperVAgent) {
        $cfgObj | Add-Member -NotePropertyName HyperVAgent -NotePropertyValue ([PSCustomObject]@{ ApiKey = ""; EnableFailoverClustering = $true })
    }
    if (-not [string]::IsNullOrWhiteSpace($ApiKey)) {
        $cfgObj.HyperVAgent.ApiKey = $ApiKey
        $cfgObj | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $destCfg -Encoding UTF8
        Write-Host "Synced HyperVAgent:ApiKey in $destCfg from EazyHost." -ForegroundColor Green
    } elseif ([string]::IsNullOrWhiteSpace($cfgObj.HyperVAgent.ApiKey) -or $cfgObj.HyperVAgent.ApiKey.StartsWith("CHANGE-ME")) {
        $bytes = New-Object byte[] 32
        [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
        $generatedKey = [Convert]::ToBase64String($bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=')
        $cfgObj.HyperVAgent.ApiKey = $generatedKey
        $cfgObj | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $destCfg -Encoding UTF8
        Write-Host "Auto-generated strong HyperVAgent:ApiKey in ${destCfg}:" -ForegroundColor Green
        Write-Host "  $generatedKey" -ForegroundColor Yellow
        Write-Host "Paste this key into EazyHost -> Nodes & Hosts when adding this Hyper-V host." -ForegroundColor Gray
    }
}

if (-not $existingService) {
    Write-Host "Registering Windows Service '$ServiceName'..." -ForegroundColor Cyan
    sc.exe create $ServiceName binPath= "`"$destExe`"" start= auto | Out-Null
    sc.exe description $ServiceName "EazyHost Hyper-V & Failover Cluster Management Agent" | Out-Null
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
}

if (-not (Get-NetFirewallRule -DisplayName "EazyHost Hyper-V Agent ($FirewallPort)" -ErrorAction SilentlyContinue)) {
    try {
        New-NetFirewallRule -DisplayName "EazyHost Hyper-V Agent ($FirewallPort)" -Direction Inbound -Protocol TCP -LocalPort $FirewallPort -Action Allow | Out-Null
        Write-Host "Added Windows Firewall allow rule for TCP port $FirewallPort." -ForegroundColor Gray
    } catch {}
}

Write-Host "Starting service '$ServiceName'..." -ForegroundColor Cyan
Start-Service -Name $ServiceName
$svc = Get-Service -Name $ServiceName
$svc.WaitForStatus("Running", [TimeSpan]::FromSeconds(20))

Write-Host "EazyHost Hyper-V Agent is running ($($svc.Status)) from $InstallDir." -ForegroundColor Green
