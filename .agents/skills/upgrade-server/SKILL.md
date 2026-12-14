---
name: upgrade-server
description: Upgrades the AdvanceMaker Docker stack on the deployment server (docker-02 / 172.19.2.12) by pulling the latest container images and restarting services via Docker Compose. Use when the user asks to upgrade, deploy, or pull latest images on the AdvanceMaker server.
---

# Upgrade AdvanceMaker Server

Upgrades the AdvanceMaker Docker Compose stack (`web`, `api`, `eazys3`, `mariadb`, `mssql`) on `docker-02`.

## Target Environment
- **Host**: `172.19.2.12` (`docker-02`)
- **SSH User**: `administrator`
- **Compose Directory**: `/root/advancemaker`
- **Compose File**: `/root/advancemaker/docker-compose.yaml`

> **Security**: Never hardcode or commit SSH or `sudo` passwords in this skill or anywhere in the repository. Developers must authenticate using their own SSH key and network/VPN access to `172.19.2.12`.

## Procedure

1. **Confirm before deploying** (unless the user explicitly said to run immediately):
   - Confirm the target is `administrator@172.19.2.12` (`/root/advancemaker`) and that new images have already been pushed to the registry.

2. **Pull latest images** (run outside the sandbox since SSH requires network access):
   ```powershell
   ssh -o BatchMode=yes administrator@172.19.2.12 "sudo -n docker compose -f /root/advancemaker/docker-compose.yaml pull"
   ```

3. **Restart containers in detached mode**:
   ```powershell
   ssh -o BatchMode=yes administrator@172.19.2.12 "sudo -n docker compose -f /root/advancemaker/docker-compose.yaml up -d"
   ```

4. **Verify container status**:
   ```powershell
   ssh -o BatchMode=yes administrator@172.19.2.12 "sudo -n docker compose -f /root/advancemaker/docker-compose.yaml ps"
   ```
   - Confirm all expected services (`web`, `api`, `eazys3`, `mariadb`, `mssql`) are running/healthy.
   - If any container fails to start or restarts in a loop, inspect logs with:
     ```powershell
     ssh -o BatchMode=yes administrator@172.19.2.12 "sudo -n docker compose -f /root/advancemaker/docker-compose.yaml logs --tail=50 <service>"
     ```

5. **Report the result**:
   - Summarize which images were pulled, which containers were recreated/started, and the final `docker compose ps` status.

## Troubleshooting Non-Interactive Auth

If `ssh -o BatchMode=yes` fails with `Permission denied` or `sudo: a password is required`:
- **Never** store or commit any password in this skill or anywhere in the repository.
- **Ask the user for their SSH/`sudo` password at runtime** whenever password auth is needed, and use it only in-memory for that single session (e.g., via a temporary `SSH_ASKPASS` helper that is deleted immediately in a `finally` block).
- Optionally, for passwordless automation, the developer can configure their SSH key on `administrator@172.19.2.12:~/.ssh/authorized_keys` and add `/etc/sudoers.d/advancemaker-upgrade`:
  ```text
  administrator ALL=(root) NOPASSWD: /usr/bin/docker compose -f /root/advancemaker/docker-compose.yaml *
  ```
- Alternatively, the developer can run the commands manually in their own SSH session:
  ```bash
  sudo -i
  cd /root/advancemaker
  docker compose pull
  docker compose up -d
  docker compose ps
  ```

