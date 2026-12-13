# EazyHost — Proxmox KVM Cloud Hosting Platform

An enterprise Virtual Machine hosting platform powered by **Proxmox VE (KVM + Cloud-Init)**, **ASP.NET Core (.NET 10)**, and **MariaDB**.

## Architecture

The solution is split cleanly so multiple frontends (Web MVC, Mobile apps, SPAs) share the same domain and infrastructure libraries:

- **`src/EazyHost.Core`** — UI-agnostic domain entities, enums, DTOs, and service interfaces.
- **`src/EazyHost.Infrastructure`** — EF Core (Pomelo MariaDB), Proxmox VE REST API client (API Token & Ticket auth) + Mock mode, Wallet, IPAM, VM lifecycle & sharing services, and the `ProvisioningWorker` background service.
- **`src/EazyHost.Web`** — ASP.NET Core MVC + Tailwind CSS enterprise data-grid UI, Admin Panel, Customer Portal, and authenticated noVNC WebSocket console proxy.
- **`src/EazyHost.Api`** — JWT-authenticated REST API + Scalar OpenAPI docs for mobile and SPA clients.

## Features

- **Proxmox VE Integration**: Multi-node cluster support, live node telemetry probe, automated Cloud-Init KVM cloning, disk resizing, power controls, OS rebuild, and browser noVNC WebSocket console.
- **Enterprise Grid UI**: Compact, filterable data grids for VMs, Proxmox nodes, IP pools, plans, templates, and users.
- **Multi-User VM Sharing**: Every VM has one primary owner and can be shared with multiple users (`Viewer`, `Operator`, `CoAdmin`).
- **Existing VM Import**: One-click sync to import existing Proxmox cluster QEMU VMs under the Administrator account.
- **IPAM & Wallet**: Managed static IPv4 pools with bulk range import and a credit wallet/order ledger.

## Quick Start (Docker Compose)

1. Create a `.env` file next to `docker-compose.yml`:
   ```env
   DB_PASSWORD=your_mariadb_password
   JWT_SECRET_KEY=your_long_random_jwt_signing_key_at_least_32_chars
   ```
2. Run:
   ```bash
   docker compose up -d
   ```
   - Web Portal: `http://<host>:5013`
   - REST API: `http://<host>:5095`

## Local Development

Configure `src/EazyHost.Web/appsettings.Development.json` and `src/EazyHost.Api/appsettings.Development.json` (gitignored) with your MariaDB connection string, then run:

```bash
dotnet run --project src/EazyHost.Web --launch-profile https
dotnet run --project src/EazyHost.Api --launch-profile https
```
