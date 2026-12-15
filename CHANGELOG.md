# Changelog

## v1.1.0

### International Server & Multi-Region Support
- Added support for international server (`AuthType.Abroad`) credentials alongside China server (`AuthType.China`) credentials in `SpectatorSession` and `CredentialStore`.
- Parsed international JWT (`Abroad.Sid`) expiration (`exp`) upfront to surface `credentials_expired` before dialing and display token expiry status in the Admin Console.
- Partitioned account selection, positive/negative caches, single-flight coalescing, and resource-version blocks by region (`china` / `abroad`) so China and international servers operate independently.
- Extended `GET /query?id=<watchCode>&region=cn|int`, `POST /query` (`{"watchCode":"...","region":"cn|int"}`), and `GET /api/system` (`regions` summary) with optional region routing (defaults to `china` for full backward compatibility).
- Added region selector (`国服` / `国际服`) to the public hand-viewer board and region/JWT-expiry badges to the Admin Console account pool.

## v1.0.0

### Architecture
- Split into public (`apps/web` + `Spectator.Api`) and admin (`apps/admin` + `Spectator.Admin.Api`) services with shared `Spectator.Shared` library on **ASP.NET Core 10** and **Next.js 16 + pnpm + TypeScript**.
- Single multi-target `docker/Dockerfile` (`api`, `web`, `admin-api`, `admin-web`) with `compose.yaml` (source build) and `docker-compose.yml` (GHCR prebuilt images).
- Added Windows x64 standalone release bundles (`self-contained` and `runtime` variants) with statically exported frontends and one-click `start.cmd` / `start.ps1` launcher (no Docker or Node.js required).

### Public Side
- Preserved full compatibility with `GET /query?id=<watchCode>` and `POST /query` (`HandViewerMod` UA & upgrade headers).
- Built streamlined hand-viewer page (`/`) and built-in interactive API documentation page (`/docs` + `/scalar/v1` + `/openapi/v1.json`).
- Removed `/player` lookup endpoint and legacy file-handoff import flow.

### Query Engine
- Streamlined one-shot TCP sessions (removed idle heartbeat loop and unused push channel pump).
- Added optional per-account keep-alive TCP mode (`SPECTATOR_KEEP_ALIVE_ENABLED` + live toggle in Admin Console) with automatic idle disconnect and reconnect.
- Replaced anonymous snapshot + `JsonNode` re-serialization with strongly-typed DTOs and cached protocol parser delegates.
- Consolidated caching, single-flight coalescing, and multi-account failover inside `QueryService`.

### Admin Console
- Completely rebuilt with Radix UI, Recharts, TanStack Table, and Lucide icons across dedicated App Router views (`/`, `/analytics`, `/accounts`, `/policies`, `/security`, `/system`).
- Consolidated all configuration and request audit persistence into SQLite WAL (`spectator.db` + `analytics.db`) with CSV export and drill-down filters.
- Aligned admin security posture with Forge: loopback binding (`127.0.0.1:18744`) by default with no login form.
