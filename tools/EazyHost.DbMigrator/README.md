# EazyHost MariaDB → PostgreSQL Cutover Runbook

This tool safely transfers all EazyHost data from MariaDB into an EF-Core-migrated PostgreSQL 17 database using binary `COPY`, resets PostgreSQL sequences, and verifies every table's row counts plus financial sums (`AspNetUsers.Balance`, `WalletTransactions.Amount`, `Orders.Amount`).

## Prerequisites

1. **Generate the fresh PostgreSQL EF Core migration (one-time, manual):**
   Legacy MariaDB migrations are archived in `src/EazyHost.Infrastructure/Data/Migrations.MariaDb.Archive/`.
   Generate a fresh PostgreSQL baseline in `src/EazyHost.Infrastructure/Data/Migrations/`:
   ```bash
   dotnet ef migrations add InitialCreate \
     --project src/EazyHost.Infrastructure \
     --startup-project src/EazyHost.Web \
     --output-dir Data/Migrations
   ```

2. **Start the `postgres` container:**
   ```bash
   docker compose up -d postgres
   ```

3. **Apply the PostgreSQL schema:**
   ```bash
   dotnet ef database update \
     --project src/EazyHost.Infrastructure \
     --startup-project src/EazyHost.Web \
     --connection "Host=127.0.0.1;Port=5432;Database=eazyhost;Username=eazyhost;Password=<DB_PASSWORD>;"
   ```

## Step 1: Zero-Downtime Dry Run

Test the full transfer against live MariaDB while production is still running:

```bash
dotnet run --project tools/EazyHost.DbMigrator -- \
  --source "Server=<MARIADB_HOST>;Port=3306;Database=EazyHost;User=root;Password=<MARIADB_PASSWORD>;AllowPublicKeyRetrieval=True;" \
  --target "Host=127.0.0.1;Port=5432;Database=eazyhost;Username=eazyhost;Password=<PG_PASSWORD>;" \
  --truncate
```

Confirm exit code `0` and `[OK]` for every table and financial sum.

## Step 2: Production Cutover (Short Maintenance Window)

1. **Stop `eazyhost-web` and `eazyhost-api`** (so no new writes hit MariaDB; leave `/opt/eazyhost/dp-keys` untouched).
2. **Take a final MariaDB backup** (and keep MariaDB running/intact for instant rollback):
   ```bash
   mysqldump -h <MARIADB_HOST> -u root -p --single-transaction EazyHost > eazyhost-mariadb-final.sql
   ```
3. **Run the final transfer with `--truncate`:**
   ```bash
   dotnet run --project tools/EazyHost.DbMigrator -- \
     --source "Server=<MARIADB_HOST>;Port=3306;Database=EazyHost;User=root;Password=<MARIADB_PASSWORD>;AllowPublicKeyRetrieval=True;" \
     --target "Host=127.0.0.1;Port=5432;Database=eazyhost;Username=eazyhost;Password=<PG_PASSWORD>;" \
     --truncate
   ```
4. **Update `.env`** on the production host (`DB_HOST=postgres`, `DB_PORT=5432`, `DB_NAME=eazyhost`, `DB_USER=eazyhost`, `DB_PASSWORD=...`) and start the new PostgreSQL-backed containers:
   ```bash
   docker compose up -d
   ```
5. **Smoke-test**: Sign in, check VMs, verify Proxmox/NAS/OAuth encrypted credentials decrypt properly, check wallet balances, IPAM, and Logs search.

## Rollback

Because MariaDB is never modified, rolling back simply requires restarting the previous `eazyhost-web` and `eazyhost-api` Docker images with the original MariaDB `.env` settings.
