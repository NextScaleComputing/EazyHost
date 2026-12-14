using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Data;

public static class VmProvisioningScriptSeeder
{
    public const string InstallDockerSlug = "install-docker";
    public const string InstallDockerAgentSlug = "install-docker-agent";

    private const string DaemonJsonSnippet = """
sudo mkdir -p /etc/docker
cat <<'EOF' | sudo tee /etc/docker/daemon.json > /dev/null
{
  "bip": "{{DOCKER_BIP}}",
  "default-address-pools": [
    {
      "base": "{{DOCKER_POOL_BASE}}",
      "size": {{DOCKER_POOL_SIZE}}
    }
  ],
  "log-driver": "json-file",
  "log-opts": {
    "max-size": "{{DOCKER_LOG_MAX_SIZE}}",
    "max-file": "{{DOCKER_LOG_MAX_FILE}}"
  }
}
EOF
sudo systemctl enable --now docker
sudo systemctl restart docker
sudo docker run --rm hello-world
""";

    private const string DockerAgentSnippet = """
echo ">>> Deploying EazyHost.DockerAgent..."
sudo mkdir -p "{{DOCKER_STACKS_PATH}}"
sudo docker pull "{{DOCKER_AGENT_IMAGE}}"
sudo docker rm -f eazyhost-docker-agent 2>/dev/null || true
sudo docker run -d \
  --name eazyhost-docker-agent \
  --restart unless-stopped \
  -p "{{DOCKER_AGENT_PORT}}:8543" \
  -v /var/run/docker.sock:/var/run/docker.sock \
  -v "{{DOCKER_STACKS_PATH}}:{{DOCKER_STACKS_PATH}}" \
  -e "DockerAgent__ApiKey={{DOCKER_AGENT_API_KEY}}" \
  -e "DockerAgent__StacksBasePath={{DOCKER_STACKS_PATH}}" \
  "{{DOCKER_AGENT_IMAGE}}"
sleep 3
curl -fsS "http://127.0.0.1:{{DOCKER_AGENT_PORT}}/health"
echo ""
echo ">>> EazyHost.DockerAgent is healthy on port {{DOCKER_AGENT_PORT}}"
""";

    private const string AptLockWaitSnippet = """
wait_for_apt() {
  local i=0
  while sudo fuser /var/lib/dpkg/lock-frontend /var/lib/apt/lists/lock /var/cache/apt/archives/lock >/dev/null 2>&1; do
    i=$((i+1))
    if [ "$i" -ge 60 ]; then break; fi
    echo "Waiting for apt lock..."
    sleep 3
  done
}
""";

    private static string BuildUbuntuDockerScript(bool includeAgent) => $$$"""
#!/usr/bin/env bash
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
{{{AptLockWaitSnippet}}}

wait_for_apt
sudo apt-get update && sudo apt-get upgrade -y
wait_for_apt
sudo apt-get install -y ca-certificates curl gnupg lsb-release
sudo mkdir -p /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg | sudo gpg --batch --yes --dearmor -o /etc/apt/keyrings/docker.gpg
sudo chmod a+r /etc/apt/keyrings/docker.gpg
echo \
  "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.gpg] \
  https://download.docker.com/linux/ubuntu $(lsb_release -cs) stable" | \
  sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
wait_for_apt
sudo apt-get update
sudo apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker "{{SSH_USER}}" || true

{{{DaemonJsonSnippet}}}
{{{(includeAgent ? "\n" + DockerAgentSnippet : "")}}}
""".Trim();

    private static string BuildDebianDockerScript(bool includeAgent) => $$$"""
#!/usr/bin/env bash
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
{{{AptLockWaitSnippet}}}

wait_for_apt
sudo apt-get update && sudo apt-get upgrade -y
wait_for_apt
sudo apt-get install -y ca-certificates curl gnupg lsb-release
sudo mkdir -p /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/debian/gpg | sudo gpg --batch --yes --dearmor -o /etc/apt/keyrings/docker.gpg
sudo chmod a+r /etc/apt/keyrings/docker.gpg
echo \
  "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.gpg] \
  https://download.docker.com/linux/debian $(lsb_release -cs) stable" | \
  sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
wait_for_apt
sudo apt-get update
sudo apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker "{{SSH_USER}}" || true

{{{DaemonJsonSnippet}}}
{{{(includeAgent ? "\n" + DockerAgentSnippet : "")}}}
""".Trim();

    private static string BuildRhelDockerScript(bool includeAgent) => $$$"""
#!/usr/bin/env bash
set -euo pipefail

sudo dnf upgrade -y
sudo dnf install -y dnf-plugins-core curl
sudo dnf config-manager --add-repo https://download.docker.com/linux/centos/docker-ce.repo
sudo dnf install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo usermod -aG docker "{{SSH_USER}}" || true

{{{DaemonJsonSnippet}}}
{{{(includeAgent ? "\n" + DockerAgentSnippet : "")}}}
""".Trim();

    private static string BuildGenericLinuxDockerScript(bool includeAgent) => $$$"""
#!/usr/bin/env bash
set -euo pipefail

curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker "{{SSH_USER}}" || true

{{{DaemonJsonSnippet}}}
{{{(includeAgent ? "\n" + DockerAgentSnippet : "")}}}
""".Trim();

    public static List<VmScriptVariableDefinition> GetDockerBaseVariables() =>
    [
        new() { Key = "DOCKER_BIP", Label = "Docker Bridge IP (bip)", Description = "Default docker0 bridge subnet", DefaultValue = "192.168.81.1/24" },
        new() { Key = "DOCKER_POOL_BASE", Label = "Address Pool Base CIDR", Description = "CIDR pool for user-defined Docker networks", DefaultValue = "192.168.82.0/20" },
        new() { Key = "DOCKER_POOL_SIZE", Label = "Address Pool Subnet Size", Description = "Subnet prefix length per network", DefaultValue = "24" },
        new() { Key = "DOCKER_LOG_MAX_SIZE", Label = "Log Max Size", Description = "Max json-file log size per container", DefaultValue = "100m" },
        new() { Key = "DOCKER_LOG_MAX_FILE", Label = "Log Max Files", Description = "Max rotated log files per container", DefaultValue = "3" }
    ];

    public static List<VmScriptVariableDefinition> GetDockerAgentVariables()
    {
        var list = GetDockerBaseVariables();
        list.AddRange(
        [
            new() { Key = "DOCKER_AGENT_PORT", Label = "DockerAgent Port", Description = "Host TCP port exposed by EazyHost.DockerAgent", DefaultValue = "8543" },
            new() { Key = "DOCKER_AGENT_IMAGE", Label = "DockerAgent Image", Description = "Container image for EazyHost.DockerAgent", DefaultValue = "bitengine/eazyhost-dockeragent:latest" },
            new() { Key = "DOCKER_STACKS_PATH", Label = "Stacks Directory", Description = "Host path for compose stacks & persistent data", DefaultValue = "/opt/eazyhost/stacks" },
            new() { Key = "DOCKER_AGENT_API_KEY", Label = "DockerAgent API Key", Description = "Leave blank to auto-generate a secure key", DefaultValue = "", IsSecret = true }
        ]);
        return list;
    }

    public static List<SaveVmScriptRequest> GetBuiltInDefinitions() =>
    [
        new SaveVmScriptRequest
        {
            Name = "Install Docker & Docker Compose",
            Slug = InstallDockerSlug,
            Category = "Container Runtime",
            Description = "Installs Docker Engine + Compose v2 plugin, configures daemon.json subnets & log rotation, and verifies with hello-world.",
            IconKey = "docker",
            TimeoutSeconds = 600,
            PostActionType = VmScriptPostActionType.None,
            IsActive = true,
            SortOrder = 1,
            Variables = GetDockerBaseVariables(),
            Variants = new Dictionary<string, string>
            {
                ["ubuntu"] = BuildUbuntuDockerScript(false),
                ["debian"] = BuildDebianDockerScript(false),
                ["almalinux"] = BuildRhelDockerScript(false),
                ["rocky"] = BuildRhelDockerScript(false),
                ["default"] = BuildGenericLinuxDockerScript(false)
            }
        },
        new SaveVmScriptRequest
        {
            Name = "Install Docker + EazyHost DockerAgent",
            Slug = InstallDockerAgentSlug,
            Category = "Container Runtime",
            Description = "Installs Docker & Compose, deploys EazyHost.DockerAgent, and auto-registers this VM as a Docker Host node in the cluster.",
            IconKey = "docker-agent",
            TimeoutSeconds = 600,
            PostActionType = VmScriptPostActionType.RegisterDockerHost,
            IsActive = true,
            SortOrder = 2,
            Variables = GetDockerAgentVariables(),
            Variants = new Dictionary<string, string>
            {
                ["ubuntu"] = BuildUbuntuDockerScript(true),
                ["debian"] = BuildDebianDockerScript(true),
                ["almalinux"] = BuildRhelDockerScript(true),
                ["rocky"] = BuildRhelDockerScript(true),
                ["default"] = BuildGenericLinuxDockerScript(true)
            }
        }
    ];

    public static async Task SeedAsync(EazyHostDbContext db, CancellationToken ct = default)
    {
        var existingSlugs = await db.VmProvisioningScripts
            .Select(s => s.Slug)
            .ToHashSetAsync(StringComparer.OrdinalIgnoreCase, ct);

        var added = false;
        foreach (var def in GetBuiltInDefinitions())
        {
            if (existingSlugs.Contains(def.Slug)) continue;

            var script = new VmProvisioningScript
            {
                Name = def.Name,
                Slug = def.Slug,
                Category = def.Category,
                Description = def.Description,
                IconKey = def.IconKey,
                TimeoutSeconds = def.TimeoutSeconds,
                PostActionType = def.PostActionType,
                VariablesJson = JsonSerializer.Serialize(def.Variables),
                IsActive = def.IsActive,
                IsSystemSeeded = true,
                SortOrder = def.SortOrder,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            foreach (var (distro, body) in def.Variants)
            {
                script.Variants.Add(new VmProvisioningScriptVariant
                {
                    DistroKey = distro,
                    ScriptBody = body,
                    UpdatedAt = DateTime.UtcNow
                });
            }

            db.VmProvisioningScripts.Add(script);
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
