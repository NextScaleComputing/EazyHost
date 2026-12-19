---
name: publish-eazyhost
description: Builds, pushes, and deploys the EazyHost Docker stack (`eazyhost-web`, `eazyhost-api`) to the production server (`172.18.0.5`) via Docker Hub and Docker Compose. Use when the user asks to publish, build and push, upgrade, or deploy EazyHost to production (`172.18.0.5`).
---

# Publish EazyHost to Production (`172.18.0.5`)

Builds and pushes updated EazyHost container images to Docker Hub (`bitengine/eazyhost-*`) and rolls them out via Docker Compose on `172.18.0.5`.

## Target Environment
- **Host**: `172.18.0.5`
- **SSH User**: `administrator`
- **Compose Directory**: `/opt/eazyhost`
- **Compose File**: `/opt/eazyhost/docker-compose.yml`
- **Note on `sudo`**: `/opt/eazyhost/.env` is root-readable only (`0600`), so `docker compose` commands on `/opt/eazyhost/docker-compose.yml` require `sudo`.
- **Services & Images**:
  - `eazyhost-web` — `bitengine/eazyhost-web:latest` (`src/EazyHost.Web/Dockerfile`, exposed on `http://172.18.0.5:5013`)
  - `eazyhost-api` — `bitengine/eazyhost-api:latest` (`src/EazyHost.Api/Dockerfile`, exposed on `http://172.18.0.5:5095`)
  - `eazyhost-dockeragent` — `bitengine/eazyhost-dockeragent:latest` (`src/EazyHost.DockerAgent/Dockerfile`, deployed on managed Linux Docker Hosts on port `8543`)
  - `eazyhost-guacd` — `guacamole/guacd:1.5.5`

> **Security**: Never hardcode or commit SSH or `sudo` passwords in this skill or anywhere in the repository. Authenticate with an SSH key or prompt the user for the password at runtime (in-memory only).

## Procedure

1. **Determine which service(s) changed**:
   - Web-only changes (`src/EazyHost.Web/`): build & push `bitengine/eazyhost-web:latest`, pull `eazyhost-web`.
   - API-only changes (`src/EazyHost.Api/`): build & push `bitengine/eazyhost-api:latest`, pull `eazyhost-api`.
   - Shared changes (`src/EazyHost.Core/` or `src/EazyHost.Infrastructure/`): build, push, and pull **both** `eazyhost-web` and `eazyhost-api` (and rebuild `bitengine/eazyhost-dockeragent:latest` if `src/EazyHost.Core/` or `src/EazyHost.DockerAgent/` changed).

2. **Build and push image(s) from the repository root**:
   ```powershell
   # Web
   docker build -f src/EazyHost.Web/Dockerfile -t bitengine/eazyhost-web:latest .
   docker push bitengine/eazyhost-web:latest

   # API (when API, Core, or Infrastructure changed)
   docker build -f src/EazyHost.Api/Dockerfile -t bitengine/eazyhost-api:latest .
   docker push bitengine/eazyhost-api:latest

   # DockerAgent (when DockerAgent or Core changed)
   docker build -f src/EazyHost.DockerAgent/Dockerfile -t bitengine/eazyhost-dockeragent:latest .
   docker push bitengine/eazyhost-dockeragent:latest
   ```

3. **Pull latest image(s) and restart on `172.18.0.5`**:
   ```powershell
   ssh -o BatchMode=yes administrator@172.18.0.5 "sudo -n docker compose -f /opt/eazyhost/docker-compose.yml pull eazyhost-web && sudo -n docker compose -f /opt/eazyhost/docker-compose.yml up -d"
   ```
   (Omit `eazyhost-web` after `pull` to pull all services when deploying both Web and API.)

4. **Verify container status and startup logs**:
   ```powershell
   ssh -o BatchMode=yes administrator@172.18.0.5 "sudo -n docker compose -f /opt/eazyhost/docker-compose.yml ps && sudo -n docker compose -f /opt/eazyhost/docker-compose.yml logs --tail=20 eazyhost-web"
   ```
   - Confirm `eazyhost-web`, `eazyhost-api`, and `eazyhost-guacd` are `Up` / `healthy` and no startup or migration errors appear in the logs.

5. **Report the result**:
   - Summarize which image(s) were built & pushed (including digest), which container(s) were recreated on `172.18.0.5`, and the final `docker compose ps` status.

## Troubleshooting Non-Interactive Auth

If `ssh -o BatchMode=yes` fails with `Permission denied` or `sudo: a password is required`:
- **Never** store or commit any password in this skill or anywhere in the repository.
- Ask the user for the SSH/`sudo` password at runtime and pass it using a temporary `SSH_ASKPASS` helper script (`SSH_ASKPASS_REQUIRE=force`, `DISPLAY=none`) that is deleted immediately in a PowerShell `finally` block.
- For passwordless deploys, configure an SSH key in `administrator@172.18.0.5:~/.ssh/authorized_keys` and add `/etc/sudoers.d/eazyhost-deploy`:
  ```text
  administrator ALL=(root) NOPASSWD: /usr/bin/docker compose -f /opt/eazyhost/docker-compose.yml *
  ```
