# EazyHost — Multi-Hypervisor & Docker Cloud Hosting Platform

An enterprise Virtual Machine and Container hosting control panel powered by **ASP.NET Core (.NET 10)**, **PostgreSQL 17 (EF Core)**, **Proxmox VE**, **Microsoft Hyper-V**, **Proxmox Backup Server (PBS)**, and **Docker Compose**.

---

## Architecture

The solution (`EazyHost.slnx`) uses root-level `Directory.Build.props` and Central Package Management (`Directory.Packages.props`):

| Project | Purpose |
| --- | --- |
| `src/EazyHost.Core` | UI-agnostic domain entities, enums, DTOs/models, service interfaces, and security utilities (`ApiKeyValidator`). |
| `src/EazyHost.Infrastructure` | EF Core (`EazyHostDbContext` + `Data/Configurations/`), Npgsql PostgreSQL provider, Identity setup, Proxmox VE / PBS / Hyper-V / Docker Host / Docker Agent / NAS / OAuth / SSH / IPAM / Wallet / VM & Migration services, and background workers (`ProvisioningWorker`, `VmScriptWorker`, `TemplateSyncWorker`, `VmMigrationWorker`). |
| `src/EazyHost.Web` | ASP.NET Core MVC + Tailwind CSS + Alpine.js admin & customer control panel, noVNC & Guacamole (`guacd`) WebSocket console proxies, audit logging, and automatic startup database migration. |
| `src/EazyHost.Api` | JWT-authenticated REST API, Streamable HTTP MCP server (`/mcp`), and Scalar OpenAPI documentation with config-driven CORS (`Cors:AllowedOrigins`). |
| `src/EazyHost.DockerAgent` | Lightweight host agent deployed on managed Linux Docker nodes (`X-Api-Key` protected). |
| `src/EazyHost.HyperVAgent` | Windows Service agent deployed on Hyper-V hosts for VM provisioning, telemetry, power controls, inspection, and VHD/VHDX export sessions (`X-Api-Key` protected). |
| `tests/EazyHost.UnitTests` | xUnit test suite covering IPAM allocation, wallet ledger, Docker Compose rendering/proxy injection, VM provisioning/RBAC, and agent security/runners. |

---

## Features

- **Multi-Hypervisor Infrastructure**: Manage Proxmox VE clusters (KVM + Cloud-Init), Microsoft Hyper-V hosts (via `HyperVAgent`), Proxmox Backup Server (PBS), and Docker hosts from one unified console.
- **VM Lifecycle & Access Control**: Cloud-Init deployment with custom username/password, OS rebuild, plan resize, snapshots, hardware panel, noVNC/Guacamole browser console, existing VM import, and multi-user VM sharing (`Viewer`, `Operator`, `CoAdmin`).
- **Cross-Node & Hyper-V-to-Proxmox Migrations**: Managed VM migration pipeline (`VmMigrationWorker`) and cross-node template synchronization (`TemplateSyncWorker`).
- **Docker App Catalog & Stacks**: Curated Compose templates, private Docker registries, automatic reverse-proxy label injection (Traefik, Caddy, Nginx Proxy Manager), and live stack actions via `DockerAgent`.
- **Linux VM Provisioning Scripts**: Reusable multi-distro ad-hoc SSH script library with execution history and live logs.
- **Storage (NAS), PBS & IPAM**: NAS appliance management, cluster storage links, Proxmox Backup Server integration, IPv4 subnet groups (`IpGroups`), bulk range import, and reservation tracking.
- **Projects, OAuth SSO & Audit Logs**: Team-scoped projects, configurable OAuth/OIDC identity providers with PKCE, credit wallet ledger, and structured system/audit logs.

---

## Quick Start (Docker Compose)

### 1. Prepare Environment & DataProtection Keys

Create your `.env` file from the provided template [`.env.example`](.env.example):

```bash
cp .env.example .env
chmod 600 .env
mkdir -p /opt/eazyhost/dp-keys
chmod 700 /opt/eazyhost/dp-keys
```

Edit `.env` with your environment values:

```env
# PostgreSQL connection (uses the bundled `postgres:17` service in docker-compose.yml by default)
DB_HOST=postgres
DB_PORT=5432
DB_NAME=eazyhost
DB_USER=eazyhost
DB_PASSWORD=your_strong_postgres_password

# At least 32 random characters (e.g. `openssl rand -base64 48`)
JWT_SECRET_KEY=your_long_random_jwt_signing_key_at_least_32_chars
```

> **Important:**
> - The file must be named **`.env`** (in the same directory as `docker-compose.yml`) so Docker Compose loads it automatically.
> - `docker-compose.yml` includes a `postgres:17` service with a persistent volume (`eazyhost-pgdata`) and binds `127.0.0.1:5432:5432` for local backups (`pg_dump`). If using an external PostgreSQL server instead, set `DB_HOST` to its LAN IP or hostname (not `127.0.0.1`).
> - Both `eazyhost-web` and `eazyhost-api` mount `/opt/eazyhost/dp-keys` so they share ASP.NET Core DataProtection keys (used to encrypt/decrypt stored node & OAuth secrets).

### 2. Start the Stack

```bash
docker compose up -d
```

- **Web Portal:** `http://<host>:5013`
- **REST API:** `http://<host>:5095`

#### Optional: Enable Browser RDP/VNC Console (`guacd`)

If you use the Guacamole browser console, add the `guacd` service to your deployment `docker-compose.yml` and point `eazyhost-web` at it:

```yaml
services:
  guacd:
    image: guacamole/guacd:1.5.5
    container_name: eazyhost-guacd
    restart: unless-stopped

  eazyhost-web:
    depends_on:
      - guacd
    environment:
      Guacd__Host: "guacd"
      Guacd__Port: "4822"
```

### 3. Automatic Database Migrations & Default Admin Account

Every time `eazyhost-web` starts, [`DbSeeder.SeedAsync`](src/EazyHost.Infrastructure/Data/DbSeeder.cs) automatically runs `db.Database.MigrateAsync()` to apply any pending EF Core migrations and idempotently seed starter data (roles, VM plans, default cluster, OS templates, DockerApp catalog, and built-in provisioning scripts). `eazyhost-api` does not run migrations on startup to avoid race conditions.

Default seeded administrator credentials (change immediately after first login):

- **Email / Username:** `admin@eazyhost.local`
- **Password:** `Admin@12345!`

---

## MCP Server (Model Context Protocol)

`EazyHost.Api` exposes a built-in **Streamable HTTP MCP server** at `/mcp` (for example `http://<host>:5095/mcp`), enabling AI assistants and IDE agents (Claude, Cursor, VS Code, Antigravity, etc.) to inspect and operate EazyHost infrastructure.

### Authentication

The `/mcp` endpoint supports three authentication modes:

1. **Database-backed MCP API Keys (Recommended)**: Create scoped, expiring, revocable per-user keys (`ezm_...`) in the Web Portal at **Settings → MCP API Keys** (or via your profile menu at `/McpKeys`, or `POST /api/mcp-keys`). Keys are stored as SHA-256 hashes in `McpApiKeys` and support `ReadOnly`, `ReadWrite`, and `FullAdmin` (Admin-only) scopes. Pass via `X-Api-Key: ezm_...` or `Authorization: Bearer ezm_...`.
2. **Per-user JWT Bearer** (`Authorization: Bearer <jwt>`): Obtain a token from `POST /api/auth/login`. Every MCP tool enforces the caller's exact EazyHost RBAC role (`Admin` vs `Customer`, VM shares, and Project roles).
3. **Optional Static MCP API Key** (`X-Api-Key: <key>` or `Authorization: Bearer <key>`): Optionally set `MCP_API_KEY` in `.env` (or `Mcp:ApiKey` in `appsettings.json`) for headless admin access mapped to `Mcp:ApiKeyUserEmail` (defaults to `admin@eazyhost.local`). Validated using constant-time SHA-256 comparison (`ApiKeyValidator`).

To disable the MCP endpoint completely, set `MCP_ENABLED=false` (or `Mcp:Enabled=false`).

### Example MCP Client Configuration

```json
{
  "mcpServers": {
    "eazyhost": {
      "url": "http://<host>:5095/mcp",
      "headers": {
        "X-Api-Key": "<your-MCP_API_KEY>"
      }
    }
  }
}
```

### Exposed Tool Domains

- **Virtual Machines**: `list_vms`, `get_vm`, `get_vm_stats`, `deploy_vm`, `vm_power_action`, `resize_vm`, `rebuild_vm`, `migrate_vm`, `delete_vm`, `list_vm_snapshots`, `create_vm_snapshot`, `rollback_vm_snapshot`, `delete_vm_snapshot`, `list_vm_backups`, `create_vm_backup`
- **Docker Apps & Catalog**: `list_docker_hosts`, `list_docker_catalog`, `list_docker_apps`, `get_docker_app`, `deploy_docker_app`, `docker_app_action`, `get_docker_app_logs`, `uninstall_docker_app`
- **VM Provisioning Scripts**: `list_vm_scripts`, `list_vm_script_executions`, `run_vm_script`
- **Catalog & Projects**: `list_vm_plans`, `list_os_templates`, `list_projects`
- **Monitoring & Alerts**: `get_monitoring_overview`, `get_node_health`, `list_alert_incidents`, `acknowledge_alert_incident`, `resolve_alert_incident`, `list_alert_rules`
- **Admin Infrastructure**: `get_admin_overview`, `list_clusters`, `list_nodes`, `get_node_details`, `list_ip_groups`, `import_proxmox_vms`

---

## Proxmox VE Multi-Node Setup Notes

### Cloud-Init `cicustom` Snippets Across Cluster Nodes

If your Proxmox VM templates configure a `cicustom` Cloud-Init snippet on node-local storage (for example `cicustom: vendor=local:snippets/enable-ssh-pw.yaml`), remember that Proxmox `local` storage (`/var/lib/vz/snippets/`) is **per-node** and not automatically replicated across cluster nodes.

To prevent VM startup failures when cloning/migrating across nodes:

1. Ensure `snippets` content is enabled on `local` storage:
   ```bash
   pvesm set local --content backup,iso,vztmpl,snippets
   ```
2. Copy your snippet files to every node in the Proxmox cluster (or store them on shared storage such as NFS/CephFS):
   ```bash
   ssh root@<target-node> "mkdir -p /var/lib/vz/snippets"
   scp /var/lib/vz/snippets/*.yaml root@<target-node>:/var/lib/vz/snippets/
   ```

`ProxmoxApiService` also performs a pre-start check on `cicustom` snippets and surfaces an actionable error if a referenced snippet is missing on the target node.

---

## Building Docker Images

From the repository root:

```bash
# Web Portal
docker build -f src/EazyHost.Web/Dockerfile -t bitengine/eazyhost-web:latest .

# REST API
docker build -f src/EazyHost.Api/Dockerfile -t bitengine/eazyhost-api:latest .

# Docker Agent (optional)
docker build -f src/EazyHost.DockerAgent/Dockerfile -t bitengine/eazyhost-dockeragent:latest .
```

---

## Local Development & Testing

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- PostgreSQL 16+ (bundled `postgres:17` in `docker-compose.yml`)

### Run Locally

1. Configure `src/EazyHost.Web/appsettings.Development.json` and `src/EazyHost.Api/appsettings.Development.json` (both gitignored) with your PostgreSQL `ConnectionStrings:DefaultConnection` and `Jwt:SecretKey`. For production API deployments, configure allowed browser origins under `Cors:AllowedOrigins`.
2. Build, test, and run:
   ```bash
   dotnet build EazyHost.slnx
   dotnet test EazyHost.slnx
   dotnet run --project src/EazyHost.Web --launch-profile https
   dotnet run --project src/EazyHost.Api --launch-profile https
   ```
3. In Development mode, Scalar API docs are available on `EazyHost.Api` at `/scalar/v1`.

---

## Troubleshooting

| Symptom | Likely Cause | Fix |
| --- | --- | --- |
| `eazyhost-web` crash-loops (`Restarting (139)`) with `Failed to connect to ...:5432` | Missing `.env` file (or typo in filename), or `DB_HOST` set to an unreachable address | Verify `.env` exists next to `docker-compose.yml` with `DB_HOST=postgres` (or your PostgreSQL host IP) and run `docker compose up -d`. |
| First startup takes ~30s before listening on `:5013` | Fresh DB seeds a placeholder Proxmox node and `DbSeeder` attempts an initial VM import until timeout | Normal on first boot; once up, configure your real Proxmox nodes in Admin → Nodes. |
| `qmstart` fails with `volume 'local:snippets/<file>.yaml' does not exist` | Template uses a node-local `cicustom` snippet that isn't present on the target cluster node | Copy `/var/lib/vz/snippets/<file>.yaml` to the target node (or remove `cicustom` from the VM/template). |
