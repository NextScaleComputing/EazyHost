# EazyHost.HyperVAgent

Lightweight Windows Service & HTTPS/HTTP REST agent for managing standalone **Hyper-V** hosts and **Windows Failover Clusters** from EazyHost (Linux Docker).

## Features
- Host & Failover Cluster telemetry (`CPU`, `RAM`, local disks, and `CSVFS` Cluster Shared Volumes)
- Full VM lifecycle: clone golden `.vhdx`, resize VHDX, generate Cloud-Init / Cloudbase-Init `cidata.iso` (pure C#, zero external dependencies), optional HA Cluster Role registration, Power controls, Live stats, Delete
- Secured via `X-Api-Key` header

## Installation on Windows Server (Hyper-V Host)
1. Publish self-contained for Windows x64:
   ```powershell
   dotnet publish src/EazyHost.HyperVAgent/EazyHost.HyperVAgent.csproj -c Release -r win-x64 --self-contained -o C:\EazyHostHyperVAgent
   ```
2. Edit `C:\EazyHostHyperVAgent\appsettings.json` and set a strong `HyperVAgent:ApiKey` and `Urls` (default `http://0.0.0.0:8443`, or configure HTTPS certificate).
3. Install and start as a Windows Service (Run as Administrator):
   ```powershell
   sc.exe create EazyHostHyperVAgent binPath= "C:\EazyHostHyperVAgent\EazyHost.HyperVAgent.exe" start= auto
   sc.exe start EazyHostHyperVAgent
   ```
4. Allow TCP port `8443` from the EazyHost server (`172.18.0.5`) in Windows Firewall.
5. In EazyHost Admin → **Clusters** → create a new **Hyper-V** cluster tenant, then add the Hyper-V host under **Nodes** with its IP, port `8443`, and API Key.
