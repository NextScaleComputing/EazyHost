# EazyHost — Multi-Hypervisor & Docker Cloud Hosting Platform

An enterprise virtualization and container hosting control plane built with **ASP.NET Core (.NET 10)**, **Entity Framework Core (MariaDB/MySQL)**, **Proxmox VE (KVM + Cloud-Init)**, **Hyper-V**, and **Docker**.

---

## Architecture

The solution (`EazyHost.slnx`) is modularized so the Web Portal, REST API, and host agents share a single domain and infrastructure core:

| Project | Purpose |
| --- | --- |
| `src/EazyHost.Core` | UI-agnostic domain entities, enums, DTOs, and service interfaces. |
| `src/EazyHost.Infrastructure` | EF Core (`Pomelo.EntityFrameworkCore.MySql`), database migrations & `DbSeeder`, Proxmox VE / Hyper-V / Docker Host / Docker Agent / NAS / PBS clients, IPAM, OAuth/SSO, and background workers (`ProvisioningWorker`, `TemplateSyncWorker`, `VmMigrationWorker`, `VmScriptWorker`). |
| `src/EazyHost.Web` | ASP.NET Core MVC + Tailwind CSS admin & customer portal, noVNC & Guacamole (`guacd`) WebSocket console proxies, audit logging, and automatic startup database migration. |
| `src/EazyHost.Api` | JWT-authenticated REST API + Scalar OpenAPI documentation for mobile and SPA clients. |
| `src/EazyHost.DockerAgent` | Lightweight Docker host management agent deployed on managed Linux Docker nodes. |
| `src/EazyHost.HyperVAgent` | Lightweight Windows Hyper-V host management agent deployed on managed Hyper-V servers. |

---

## Features

- **Proxmox VE & Hyper-V Management**: Multi-node cluster support, live node telemetry, automated Cloud-Init KVM cloning, disk resizing, power controls, snapshots, OS rebuild, and one-click import of existing cluster VMs.
- **Cross-Node & Cross-Hypervisor Migrations**: Managed VM migration pipeline (`VmMigrationWorker`) and cross-node template synchronization (`TemplateSyncWorker`).
- **Docker Apps & App Catalog**: Built-in starter DockerApp catalog, stack deployment to managed Docker nodes via `EazyHost.DockerAgent`, port allocation, and reverse-proxy integration.
- **Linux VM Provisioning Scripts**: Built-in and custom SSH provisioning scripts (e.g., Docker & DockerAgent bootstrap) with execution history and live logs.
- **Browser Console Access**: Authenticated noVNC WebSocket console and optional Apache Guacamole (`guacd`) proxy for RDP/VNC access.
- **OAuth / SSO Authentication**: Configurable external OAuth/OIDC identity providers with PKCE and optional automatic user provisioning.
- **Projects, Multi-User Sharing & RBAC**: Project grouping and per-VM sharing roles (`Viewer`, `Operator`, `CoAdmin`).
- **IPAM, Storage, Backups & Audit Logs**: Managed static IPv4 subnet pools (`IpGroups`), storage/NAS & Proxmox Backup Server (PBS) integration, credit wallet ledger, and audit logging.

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
# Use your MariaDB server LAN IP or Docker network service name — NOT 127.0.0.1
# when running inside Docker bridge networking.
DB_HOST=192.168.1.10
DB_PORT=3306
DB_NAME=EazyHost
DB_USER=root
DB_PASSWORD=your_strong_mariadb_password

# At least 32 random characters (e.g. `openssl rand -base64 48`)
JWT_SECRET_KEY=your_long_random_jwt_signing_key_at_least_32_chars
```

> **Important:**
> - The file must be named **`.env`** (in the same directory as `docker-compose.yml`) so Docker Compose loads it automatically.
> - Do **not** set `DB_HOST=127.0.0.1` in bridge networking — inside a container, `127.0.0.1` resolves to the container itself rather than the host's MariaDB instance.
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

## Local Development

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- MariaDB 10.6+ / MySQL 8+

### Run Locally

1. Configure `src/EazyHost.Web/appsettings.Development.json` and `src/EazyHost.Api/appsettings.Development.json` (both gitignored) with your MariaDB `ConnectionStrings:DefaultConnection` and `Jwt:SecretKey`.
2. Build and run:
   ```bash
   dotnet build
   dotnet run --project src/EazyHost.Web --launch-profile https
   dotnet run --project src/EazyHost.Api --launch-profile https
   ```
3. In Development mode, Scalar API docs are available on `EazyHost.Api` at `/scalar/v1`.

---

## Troubleshooting

| Symptom | Likely Cause | Fix |
| --- | --- | --- |
| `eazyhost-web` crash-loops (`Restarting (139)`) with `Unable to connect to any of the specified MySQL hosts` on `127.0.0.1` | Missing `.env` file (or typo in filename), or `DB_HOST` omitted/set to `127.0.0.1` | Verify `.env` exists next to `docker-compose.yml` with `DB_HOST=<mariadb-host-ip>` and run `docker compose up -d`. |
| First startup takes ~30s before listening on `:5013` | Fresh DB seeds a placeholder Proxmox node and `DbSeeder` attempts an initial VM import until timeout | Normal on first boot; once up, configure your real Proxmox nodes in Admin → Nodes. |
| `qmstart` fails with `volume 'local:snippets/<file>.yaml' does not exist` | Template uses a node-local `cicustom` snippet that isn't present on the target cluster node | Copy `/var/lib/vz/snippets/<file>.yaml` to the target node (or remove `cicustom` from the VM/template). |
