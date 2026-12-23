# Dabbler.Tracker

Generated from the **dabbler-app** template — a multi-project starter with a Blazor Server web app, a Web API starter, a shared library, and bUnit tests.

## Solution layout

- `Dabbler.Tracker.slnx` — solution file
- `src/Dabbler.Tracker.Web/` — Blazor Server host with Dabbler security
- `src/Dabbler.Tracker.Api/` — starter Web API host for app-specific endpoints
- `src/Dabbler.Tracker.Shared/` — shared contracts and models
- `tests/Dabbler.Tracker.Tests/` — xUnit and bUnit tests
- `tests/Dabbler.Tracker.EndToEnd/` — Playwright tests over the running app

## Before you run

Choose the startup path that fits your workflow:

- **Docker Compose** (recommended) — fully containerised SQL Server, Mailpit, Web and Api. One-time setup, then two `docker compose` commands.
- **`dotnet run`** — connect to a local SQL Server (LocalDB or named instance) and run Mailpit separately.

---

### Docker Compose path

The template ships a `docker/` folder with a split compose stack — infrastructure (SQL Server + Mailpit) runs persistently; the app stack rebuilds on demand.

#### Prerequisites

- Docker Desktop (or Docker Engine + Compose plugin)
- Internet access on first build — the `Dabbler.*` platform packages restore from **nuget.org** (anonymous; no auth token). They are pinned to an exact preview version in the `.csproj` files, and the Docker build restores them inside the image. No local `packages/` feed or `pack-output/` copy step is required.

#### Start

```bash
# 1. Copy the env template and set your SA password
cp docker/.env.example docker/.env
#   Edit docker/.env and replace the placeholder SA password with a strong value.

# 2. Start the persistent infrastructure (SQL Server + Mailpit)
docker compose -f docker/docker-compose.infra.yml up -d

# 3. Build and start the app services (restores Dabbler.* from nuget.org)
docker compose -f docker/docker-compose.app.yml up --build -d
```

Once up:

| Service | URL |
|---------|-----|
| Web app | <http://localhost:5010> |
| Web health | <http://localhost:5010/_health> |
| Api | <http://localhost:5020> |
| Api health | <http://localhost:5020/_health> |
| Mailpit UI | <http://localhost:8025> |

The compose files set `ASPNETCORE_ENVIRONMENT=Docker`, which activates `appsettings.Docker.json` inside the containers. That file overrides the connection string to point at the `db` container — no manual `appsettings.json` edits needed.

The app runs `Database.MigrateAsync()` at startup and seeds `admin@local.test`. To sign in, navigate to <http://localhost:5010/login>, request a sign-in link for `admin@local.test`, then open the Mailpit UI to retrieve the link.

#### Rebuild after code changes

```bash
docker compose -f docker/docker-compose.app.yml up --build -d
```

#### Tear down

```bash
# Stop the app stack (keep infra up for the next run)
docker compose -f docker/docker-compose.app.yml down

# Stop everything including SQL Server and Mailpit
docker compose -f docker/docker-compose.infra.yml down
```

---

### `dotnet run` path

#### 1. Database

Update the connection string in `src/Dabbler.Tracker.Web/appsettings.json` to point to your SQL Server instance:

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=.;Database=Dabbler.Tracker_Dev;Trusted_Connection=True;TrustServerCertificate=True"
}
```

The app runs `Database.MigrateAsync()` at startup to create the security schema and seeds `admin@local.test` with the SystemAdmin role. No manual `dotnet ef database update` is needed.

#### 2. Email (magic-link sign-in)

Start Mailpit (or MailHog) before running the app:

```bash
docker run -d -p 1025:1025 -p 8025:8025 axllent/mailpit
```

Browse to <http://localhost:8025> to see delivered magic-link emails.

#### 3. Seeded admin user

On first run, the app seeds **admin@local.test** in the security database. To sign in:

1. Navigate to `/login`
2. Enter `admin@local.test`
3. Click **Send sign-in link**
4. Open Mailpit at <http://localhost:8025>, find the email, and click the link

## Business database migrations

Tracker's own tables (projects and members) belong to `TrackerDbContext` in the Api. They live in the same database as the security tables, but no app creates them at startup: apply the Api's migrations yourself, once the database is reachable. Run these from the repository root:

```bash
# Once per clone: install the pinned dotnet-ef
dotnet tool restore

# Create or update the tables in the Api's DefaultConnection
dotnet ef database update --project src/Dabbler.Tracker.Api --context TrackerDbContext

# After changing an entity or its mapping: write the next migration
dotnet ef migrations add <Name> --project src/Dabbler.Tracker.Api --context TrackerDbContext
```

`--context` is needed because the Api also registers Dabbler.Security's context. To update another database, such as the compose stack's on `localhost,1433`, add `--connection "<connection string>"` to `database update`.

## NuGet packages & versions

The `Dabbler.*` platform packages restore from **nuget.org** (anonymous read — no auth token in this repo or its CI). Each `Dabbler.*` reference is **pinned to the exact version of the `Dabbler.Templates` package that scaffolded this app** in the `.csproj` files — never a floating range — so restore is reproducible.

**Upgrading:** bump every `Dabbler.*` `<PackageReference>` to the next published version in lockstep (all platform packages share one version), then `dotnet restore` and rebuild.

### Offline restore (opt-in)

The default `nuget.config` is feed-only. For an air-gapped build, create a local feed and pass an override config explicitly — do **not** commit it to git:

```bash
# On a machine that has the packages, populate a local feed
mkdir packages
cp <source>/Dabbler.*.nupkg packages/

# Restore against an override config that adds the local source
dotnet restore --configfile nuget.offline.config
```

where `nuget.offline.config` adds `<add key="local" value="./packages" />` alongside nuget.org. The populated `packages/` folder is already git-ignored (`*.nupkg`/`*.snupkg`).

## Before you deploy to production

Replace these settings in `src/Dabbler.Tracker.Web/appsettings.json` before any production deployment:

| Setting | What to do |
|---------|------------|
| `DabblerSecurity.InternalApiKey` | Replace with a strong random key |
| `DabblerSecurity.MfaEncryptionKey` | Replace with a securely-generated 32-byte base64 key |
| `ConnectionStrings.DefaultConnection` | Use your production SQL Server |
| `Email.SenderType` | Switch to `Smtp` and configure `Email.SmtpHost`, etc. |

## What's included

| Feature | Location |
|---------|----------|
| Magic-link sign-in | `src/Dabbler.Tracker.Web/Components/Pages/Login.razor` |
| Security dashboard | `/admin/security` (Dabbler.Security.Blazor) |
| Starter API host | `src/Dabbler.Tracker.Api/Program.cs` |
| Shared contracts library | `src/Dabbler.Tracker.Shared/` |
| Pinned form renderer | `src/Dabbler.Tracker.Web/wwwroot/renderer/index.html` |

## The pinned renderer

The form renderer is a copy of `renderer/index.html` from a tagged [html-json-form-app](https://github.com/darndestdabbler/html-json-form-app) release. Never edit the copy. To move to another release, clone html-json-form-app beside this repository, change the default of `-Tag` in `scripts/refresh-renderer.ps1`, and run:

```bash
pwsh scripts/refresh-renderer.ps1
```

## Running tests

```bash
dotnet test tests/Dabbler.Tracker.Tests/
```

Tests use `Dabbler.Platform.Stubs` for DI stub providers — no running app needed.

### Browser tests

`tests/Dabbler.Tracker.EndToEnd/` holds the Playwright tests. They drive the running app and read sign-in codes from Mailpit's HTTP API, so start both first:

```bash
# 1. Mailpit, from the compose infra stack
docker compose -f docker/docker-compose.infra.yml up -d mail

# 2. The Api and Web (Development, on ports 5020 and 5010), each in its own terminal
dotnet run --project src/Dabbler.Tracker.Api --launch-profile http
dotnet run --project src/Dabbler.Tracker.Web --launch-profile http

# 3. Once, after the first build: Playwright's browser
pwsh tests/Dabbler.Tracker.EndToEnd/bin/Debug/net10.0/playwright.ps1 install chromium

# 4. The tests
dotnet test tests/Dabbler.Tracker.EndToEnd/
```

`RendererBridgeTests` needs only step 3: it runs the bridge against the pinned renderer with files from disk, with no app or Mailpit running. To run it alone, add `--filter RendererBridgeTests`.

`TRACKER_BASE_URL` (default `http://localhost:5010`) and `MAILPIT_URL` (default `http://localhost:8025`) point the tests elsewhere.
