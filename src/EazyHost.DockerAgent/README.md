# EazyHost.DockerAgent

Lightweight Docker Compose execution agent for managing EazyHost **DockerApp Catalog** stacks on Linux Docker Hosts.

## Features
- Executes `docker compose pull / up / start / stop / restart / logs / down` via the host Docker socket
- Writes per-stack `docker-compose.yml`, `.env` (`0600`), and `./data` under `/opt/eazyhost/stacks/<slug>/`
- Ephemeral `DOCKER_CONFIG` login for private container registries (no credentials stored on the host)
- Reports host Docker/Compose versions, CPU/RAM/disk, and bound TCP ports for port-conflict detection
- Secured via `X-Api-Key` header

## Quick Start (Docker Container)

Build the image from the repository root:

```bash
docker build -f src/EazyHost.DockerAgent/Dockerfile -t bitengine/eazyhost-dockeragent:latest .
```

Run on each Linux Docker Host (note the **matching host and container path** for `/opt/eazyhost/stacks` so relative bind mounts like `./data` resolve identically on the Docker daemon):

```bash
docker run -d \
  --name eazyhost-docker-agent \
  --restart unless-stopped \
  -p 8543:8543 \
  -v /var/run/docker.sock:/var/run/docker.sock \
  -v /opt/eazyhost/stacks:/opt/eazyhost/stacks \
  -e DockerAgent__ApiKey="YOUR-STRONG-RANDOM-API-KEY" \
  -e DockerAgent__StacksBasePath="/opt/eazyhost/stacks" \
  bitengine/eazyhost-dockeragent:latest
```

Then register the host in EazyHost **Admin → Nodes & Hosts** as a **Docker Host** (port `8543` or set `Docker Agent URL` if the node also points to Portainer) with the same API key.

