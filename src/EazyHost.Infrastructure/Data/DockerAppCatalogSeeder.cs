using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Data;

public static class DockerAppCatalogSeeder
{
    public static async Task SeedAsync(EazyHostDbContext db)
    {
        try
        {
            if (await db.DockerAppTemplates.AnyAsync()) return;
        }
        catch
        {
            // Table may not exist yet before the user runs EF Core migration
            return;
        }

        var templates = BuildStarterTemplates();
        db.DockerAppTemplates.AddRange(templates);
        await db.SaveChangesAsync();
    }

    private static List<DockerAppTemplate> BuildStarterTemplates() =>
    [
        new DockerAppTemplate
        {
            Name = "PostgreSQL 16",
            Slug = "postgresql-16",
            Category = "Database",
            Description = "Production-ready PostgreSQL 16 relational database with persistent volume storage.",
            IconKey = "database",
            Version = "16-alpine",
            SupportsReverseProxy = false,
            DefaultServiceName = "postgres",
            DefaultContainerPort = 5432,
            SortOrder = 1,
            ComposeYaml = """
                services:
                  postgres:
                    image: postgres:16-alpine
                    restart: unless-stopped
                    ports:
                      - "${POSTGRES_PORT}:5432"
                    environment:
                      POSTGRES_DB: "${POSTGRES_DB}"
                      POSTGRES_USER: "${POSTGRES_USER}"
                      POSTGRES_PASSWORD: "${POSTGRES_PASSWORD}"
                    volumes:
                      - ./data:/var/lib/postgresql/data
                    healthcheck:
                      test: ["CMD-SHELL", "pg_isready -U $${POSTGRES_USER} -d $${POSTGRES_DB}"]
                      interval: 10s
                      timeout: 5s
                      retries: 5
                """,
            Variables =
            [
                new DockerAppVariable { Key = "POSTGRES_PORT", Label = "Host Port", Type = DockerAppVariableType.Port, DefaultValue = "5432", AutoGenerate = true, SortOrder = 1 },
                new DockerAppVariable { Key = "POSTGRES_DB", Label = "Database Name", Type = DockerAppVariableType.String, DefaultValue = "appdb", SortOrder = 2 },
                new DockerAppVariable { Key = "POSTGRES_USER", Label = "Username", Type = DockerAppVariableType.String, DefaultValue = "postgres", SortOrder = 3 },
                new DockerAppVariable { Key = "POSTGRES_PASSWORD", Label = "Password", Type = DockerAppVariableType.Secret, AutoGenerate = true, SortOrder = 4 }
            ]
        },
        new DockerAppTemplate
        {
            Name = "Redis 7",
            Slug = "redis-7",
            Category = "Database",
            Description = "High-speed in-memory cache and message broker with AOF persistence.",
            IconKey = "cache",
            Version = "7-alpine",
            SupportsReverseProxy = false,
            DefaultServiceName = "redis",
            DefaultContainerPort = 6379,
            SortOrder = 2,
            ComposeYaml = """
                services:
                  redis:
                    image: redis:7-alpine
                    restart: unless-stopped
                    command: ["redis-server", "--appendonly", "yes", "--requirepass", "${REDIS_PASSWORD}"]
                    ports:
                      - "${REDIS_PORT}:6379"
                    volumes:
                      - ./data:/data
                """,
            Variables =
            [
                new DockerAppVariable { Key = "REDIS_PORT", Label = "Host Port", Type = DockerAppVariableType.Port, DefaultValue = "6379", AutoGenerate = true, SortOrder = 1 },
                new DockerAppVariable { Key = "REDIS_PASSWORD", Label = "Auth Password", Type = DockerAppVariableType.Secret, AutoGenerate = true, SortOrder = 2 }
            ]
        },
        new DockerAppTemplate
        {
            Name = "n8n Automation",
            Slug = "n8n",
            Category = "Automation",
            Description = "Self-hosted workflow automation platform connecting APIs, databases, and AI agents.",
            IconKey = "workflow",
            Version = "latest",
            SupportsReverseProxy = true,
            DefaultServiceName = "n8n",
            DefaultContainerPort = 5678,
            SortOrder = 3,
            ComposeYaml = """
                services:
                  n8n:
                    image: n8nio/n8n:latest
                    restart: unless-stopped
                    ports:
                      - "${N8N_PORT}:5678"
                    environment:
                      GENERIC_TIMEZONE: "${GENERIC_TIMEZONE}"
                      N8N_ENCRYPTION_KEY: "${N8N_ENCRYPTION_KEY}"
                      N8N_HOST: "${N8N_HOST}"
                    volumes:
                      - ./data:/home/node/.n8n
                """,
            Variables =
            [
                new DockerAppVariable { Key = "N8N_PORT", Label = "Web UI Port", Type = DockerAppVariableType.Port, DefaultValue = "5678", AutoGenerate = true, SortOrder = 1 },
                new DockerAppVariable { Key = "N8N_HOST", Label = "Public Hostname", Type = DockerAppVariableType.Domain, DefaultValue = "localhost", IsRequired = false, SortOrder = 2 },
                new DockerAppVariable { Key = "GENERIC_TIMEZONE", Label = "Timezone", Type = DockerAppVariableType.String, DefaultValue = "Asia/Bangkok", SortOrder = 3 },
                new DockerAppVariable { Key = "N8N_ENCRYPTION_KEY", Label = "Encryption Key", Type = DockerAppVariableType.Secret, AutoGenerate = true, SortOrder = 4 }
            ]
        },
        new DockerAppTemplate
        {
            Name = "Uptime Kuma",
            Slug = "uptime-kuma",
            Category = "Monitoring",
            Description = "Self-hosted uptime monitoring dashboard for HTTP, TCP, DNS, and Docker services.",
            IconKey = "monitoring",
            Version = "1",
            SupportsReverseProxy = true,
            DefaultServiceName = "uptime-kuma",
            DefaultContainerPort = 3001,
            SortOrder = 4,
            ComposeYaml = """
                services:
                  uptime-kuma:
                    image: louislam/uptime-kuma:1
                    restart: unless-stopped
                    ports:
                      - "${KUMA_PORT}:3001"
                    volumes:
                      - ./data:/app/data
                """,
            Variables =
            [
                new DockerAppVariable { Key = "KUMA_PORT", Label = "Web UI Port", Type = DockerAppVariableType.Port, DefaultValue = "3001", AutoGenerate = true, SortOrder = 1 }
            ]
        },
        new DockerAppTemplate
        {
            Name = "WordPress + MariaDB",
            Slug = "wordpress-mariadb",
            Category = "CMS",
            Description = "Complete WordPress stack paired with a dedicated MariaDB 11 database.",
            IconKey = "web",
            Version = "latest",
            SupportsReverseProxy = true,
            DefaultServiceName = "wordpress",
            DefaultContainerPort = 80,
            SortOrder = 5,
            ComposeYaml = """
                services:
                  wordpress:
                    image: wordpress:latest
                    restart: unless-stopped
                    depends_on:
                      - db
                    ports:
                      - "${WP_PORT}:80"
                    environment:
                      WORDPRESS_DB_HOST: db:3306
                      WORDPRESS_DB_USER: "${DB_USER}"
                      WORDPRESS_DB_PASSWORD: "${DB_PASSWORD}"
                      WORDPRESS_DB_NAME: "${DB_NAME}"
                    volumes:
                      - ./data/html:/var/www/html
                  db:
                    image: mariadb:11
                    restart: unless-stopped
                    environment:
                      MARIADB_ROOT_PASSWORD: "${DB_ROOT_PASSWORD}"
                      MARIADB_DATABASE: "${DB_NAME}"
                      MARIADB_USER: "${DB_USER}"
                      MARIADB_PASSWORD: "${DB_PASSWORD}"
                    volumes:
                      - ./data/db:/var/lib/mysql
                """,
            Variables =
            [
                new DockerAppVariable { Key = "WP_PORT", Label = "HTTP Port", Type = DockerAppVariableType.Port, DefaultValue = "8080", AutoGenerate = true, SortOrder = 1 },
                new DockerAppVariable { Key = "DB_NAME", Label = "Database Name", Type = DockerAppVariableType.String, DefaultValue = "wordpress", SortOrder = 2 },
                new DockerAppVariable { Key = "DB_USER", Label = "Database User", Type = DockerAppVariableType.String, DefaultValue = "wpuser", SortOrder = 3 },
                new DockerAppVariable { Key = "DB_PASSWORD", Label = "Database Password", Type = DockerAppVariableType.Secret, AutoGenerate = true, SortOrder = 4 },
                new DockerAppVariable { Key = "DB_ROOT_PASSWORD", Label = "DB Root Password", Type = DockerAppVariableType.Secret, AutoGenerate = true, SortOrder = 5 }
            ]
        },
        new DockerAppTemplate
        {
            Name = "Nginx Web Server",
            Slug = "nginx-web",
            Category = "Web",
            Description = "Lightweight Nginx static site and reverse proxy server.",
            IconKey = "web",
            Version = "alpine",
            SupportsReverseProxy = true,
            DefaultServiceName = "nginx",
            DefaultContainerPort = 80,
            SortOrder = 6,
            ComposeYaml = """
                services:
                  nginx:
                    image: nginx:alpine
                    restart: unless-stopped
                    ports:
                      - "${HTTP_PORT}:80"
                    volumes:
                      - ./data/html:/usr/share/nginx/html
                """,
            Variables =
            [
                new DockerAppVariable { Key = "HTTP_PORT", Label = "HTTP Port", Type = DockerAppVariableType.Port, DefaultValue = "8080", AutoGenerate = true, SortOrder = 1 }
            ]
        }
    ];
}

