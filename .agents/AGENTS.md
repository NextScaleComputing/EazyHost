# EazyHost Engineering Rules & Conventions

## 1. Solution Structure & Package Management (.NET 10)
- **Centralized Build & Packages**: Shared build properties (`TargetFramework`, `Nullable`, `ImplicitUsings`) live in root `Directory.Build.props`, and all NuGet versions are managed centrally in root `Directory.Packages.props` (`ManagePackageVersionsCentrally`). Do **not** add inline `Version="..."` attributes inside `.csproj` files.
- **EF Core / Pomelo Compatibility**: EF Core and Identity packages are pinned to `9.0.0` to match `Pomelo.EntityFrameworkCore.MySql` `9.0.0`, while ASP.NET Core / Hosting packages use `10.0.x`.
- **Dockerfiles**: Any root build/package file (`Directory.Build.props`, `Directory.Packages.props`) must be copied before `dotnet restore` in `src/EazyHost.Web/Dockerfile`, `src/EazyHost.Api/Dockerfile`, and `src/EazyHost.DockerAgent/Dockerfile`.

## 2. Architecture & Code Quality
- **Concise Methods**: Keep methods focused on a single responsibility and extract complex logic into private helpers or dedicated services.
- **Thin Controllers & Domain Boundaries**:
  - Keep Web (`EazyHost.Web`) and API (`EazyHost.Api`) controllers focused on HTTP orchestration and split by domain (e.g., `ClustersController`, `NodesController`, `IpamController`, `PlansController`, `TemplatesController`, `AdminUsersController`).
  - Place core business logic and external hypervisor/agent integrations in `EazyHost.Core` (interfaces/entities/models) and `EazyHost.Infrastructure` (services/workers).
- **Shared Host Setup**:
  - Register Identity via `AddEazyHostWebIdentity()` / `AddEazyHostApiIdentity()` in `EazyHost.Infrastructure/DependencyInjection.cs` rather than duplicating Identity options.
  - Validate agent API keys (`DockerAgent`, `HyperVAgent`) using `EazyHost.Core.Security.ApiKeyValidator` (constant-time comparison).
  - Configure API CORS via `Cors:AllowedOrigins` (never hardcode unconditional `AllowAnyOrigin()` in production).
- **EF Core Configurations**:
  - Define entity mappings as `IEntityTypeConfiguration<T>` classes under `src/EazyHost.Infrastructure/Data/Configurations/` so `EazyHostDbContext.OnModelCreating` stays minimal (`ApplyConfigurationsFromAssembly`).

## 3. Web UI & Front-End Standards (`EazyHost.Web`)
- **Stack**: ASP.NET Core MVC Razor Views + Tailwind CSS + Alpine.js. Do not introduce Bootstrap classes or redundant UI libraries.
- **Read Layout First**: Before creating or updating views, inspect `Views/Shared/_Layout.cshtml`, `_TopNav.cshtml`, `_LeftMenu.cshtml`, and `_SettingsLeftMenu.cshtml` to preserve navigation state, breadcrumbs, and page structure.
- **Theme & Visual Consistency (White & Blue)**:
  - Use `#FFFFFF` surfaces, `#F8FAFC` canvas, `#2563EB` / `#1D4ED8` primary blue accents, `#EFF6FF` / `#DBEAFE` active highlights, and `#E2E8F0` hairline borders.
  - Keep spacing compact and responsive (`sm:`, `md:`, `lg:`), flat container hierarchy, single primary point of action, and **no colored left/side accent stripes** (`border-l-*` accent bars).
  - Prefer slide-over drawers and modals for Create/Edit flows and keep large views modular with partial views (`_PartialName.cshtml`).
- **UI/UX Skills**: When polishing or designing views, follow `frontend-design`, `ui-ux-pro-max`, and `unslop` (Polish mode) while preserving EazyHost's existing White & Blue theme and layout shell.

## 4. Database Migrations & Testing
- **Manual EF Core Migrations Only**: Do **not** auto-generate EF Core migration files or execute raw SQL DDL directly against MariaDB. Schema migrations are created and reviewed manually by the user.
- **Automated Tests**: Add or update unit tests in `tests/EazyHost.UnitTests` when modifying core business services (IPAM, Wallet, Compose rendering, VM lifecycle/RBAC, agent security/runners) and run `dotnet test EazyHost.slnx` to verify.
