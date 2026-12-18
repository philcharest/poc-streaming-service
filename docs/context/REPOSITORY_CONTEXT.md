# Repository Context

## Purpose

This repository is a local OTT streaming sandbox for exploring adaptive HLS playback, Redis caching, SQLite persistence, stream limits, telemetry batching, Docker Compose networking, and k6 load testing. It is explicitly a demonstration, not a production authentication or streaming system.

## Repository Summary

- Primary stack: .NET 8 ASP.NET Core minimal API, Angular 20, HLS.js, Redis 7, SQLite/EF Core, Nginx, Docker Compose, and k6.
- Runtime services:
  - `api`: ASP.NET Core on port 8080.
  - `frontend`: Angular production build served by Nginx on host port 4200.
  - `redis`: Redis on loopback host port 6379.
  - `redisinsight`: RedisInsight on loopback host port 8001.
- Persistent volumes: Redis data, SQLite data, and RedisInsight data.
- Source layout:
  - `backend/Program.cs`: dependency registration, Redis scripts, API endpoints, and application startup.
  - `backend/ProgressWorker.cs`: hosted batch worker and EF/SQLite models/status.
  - `backend/backend.csproj`: .NET 8 web project and EF Core/Redis dependencies.
  - `frontend/src/app/app.ts`: standalone Angular component, playback, lease, heartbeat, and telemetry behavior.
  - `frontend/src/app/app.html`: dashboard controls and telemetry UI.
  - `frontend/src/app/app.css`: component styling.
  - `frontend/src/app/app.spec.ts`: Jasmine/Karma component tests.
  - `frontend/nginx.conf`: `/api/` and `/health` reverse proxying plus Angular fallback routing.
  - `docker-compose.yml`: local service orchestration and volumes.
  - `load-test.js`: k6 spike/load scenario.

## Backend Behavior

- Preset playback records are keyed by `bunny`, `bipbop`, and `tears`.
- Playback requests require `X-User-Id` and optionally `X-Stream-Id`.
- A Redis Lua script atomically prunes expired streams, enforces the two-live-stream limit per user, and renews 30-second leases.
- Playback metadata is cached in Redis through `IDistributedCache`, with random 60-76 second absolute expiration.
- Heartbeats update Redis immediately and enqueue an in-memory channel event for SQLite flushing.
- `ProgressWorker` batches up to 50 events or 5 seconds, groups by user/video, keeps the latest heartbeat, and retries SQLite flush failures every 5 seconds.
- `/health` checks both Redis and SQLite.
- API CORS is intentionally permissive for the trusted local demo.

## Frontend Behavior

- A standalone Angular component manages:
  - User selection and stream identity.
  - Preset and custom HLS manifest playback.
  - HLS.js quality/quality-switch telemetry.
  - 10-second heartbeat renewal.
  - 2-second progress refresh.
  - Stream release on user change and component destruction.
- Custom URLs are restricted to HTTP(S) and use `bunny` as their playback identity.
- Native HLS fallback is supported when HLS.js is unavailable.
- Nginx proxies browser API calls to the backend container.

## Conventions and Build Entry Points

- Angular strict mode and strict Angular template checking are enabled.
- TypeScript formatting follows the existing `.editorconfig`: 2-space indentation and single quotes in TypeScript.
- Frontend scripts:
  - `npm ci`
  - `npm run build`
  - `npm test`
  - `npm start`
- Backend:
  - `dotnet restore`
  - `dotnet build`
  - `dotnet run --project backend/backend.csproj`
- Full stack:
  - `docker compose up --build`
  - `docker compose down -v`
- Dashboard: `http://localhost:4200`
- API: `http://localhost:8080`
- Health: `http://localhost:8080/health`
- RedisInsight: `http://localhost:8001`

## Testing and Validation

- Angular Jasmine/Karma tests cover application creation, title rendering, 429 stream-limit behavior, and required user/tab headers.
- No backend or k6 test files are currently present outside the load-test script.
- Recommended smallest baseline validation:
  - `dotnet build backend/backend.csproj`
  - `npm run build --prefix frontend`
  - Angular targeted test suite with `npm test --prefix frontend -- --watch=false --browsers=ChromeHeadless`
  - Docker Compose startup and `/health` check for infrastructure integration.

## Implementation Cautions

- IDs accept ASCII letters/digits and `-_.`, with a 128-character maximum.
- Stream leases expire after 30 seconds; paused streams need playback restarted after lease expiration.
- The heartbeat queue and batch statistics are process-local and are lost with API process restarts.
- SQLite and Redis progress can differ temporarily by design (eventual consistency).
- Redis-backed stream limits and CORS settings are demo mechanisms, not production security controls.
- Public HLS manifests and segments must be browser-reachable and permit cross-origin requests.
