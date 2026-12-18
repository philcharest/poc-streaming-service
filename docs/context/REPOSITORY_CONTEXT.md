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
  - `backend/Program.cs`: dependency registration, middleware, controller mapping, and database startup.
  - `backend/Controllers/`: playback, telemetry, and health HTTP endpoints.
  - `backend/Services/`: playback, telemetry, and health orchestration behind service interfaces.
  - `backend/Infrastructure/`: shared Redis keys and documented Lua scripts.
  - `backend/Data/`: EF Core SQLite context and persistence entity.
  - `backend/Workers/ProgressWorker.cs`: hosted batch worker that persists heartbeat events.
  - `backend/backend.http`: manual requests covering every backend endpoint.
  - `backend/backend.csproj`: .NET 8 web project and EF Core/Redis dependencies.
  - `frontend/src/app/app.ts`: standalone Angular component, playback, lease, heartbeat, and telemetry behavior.
  - `frontend/src/app/app.html`: dashboard controls and telemetry UI.
  - `frontend/src/app/app.css`: component styling.
  - `frontend/src/app/app.spec.ts`: Jasmine/Karma component tests.
  - `frontend/nginx.conf`: `/api/` and `/health` reverse proxying plus Angular fallback routing.
  - `docker-compose.yml`: local service orchestration and volumes.
  - `load-test.js`: k6 spike/load scenario.

## Visual Data Flow

For easier inspection, use the [browser-ready viewer](./architecture-data-flow.html) or open the [full SVG diagram](./architecture-data-flow.svg) directly. The Mermaid source below remains editable in Markdown.

```mermaid
flowchart LR
    Browser["Browser<br/>Angular + HTML video + HLS.js"]
    Nginx["Frontend container<br/>Nginx"]
    API["API container<br/>ASP.NET Core"]
    CDN["External HLS CDN<br/>Manifest + media segments"]
    Redis["Redis<br/>Playback cache<br/>Stream leases<br/>Latest progress"]
    Channel["In-memory channel<br/>Heartbeat queue"]
    Status["BatchStatus<br/>Pending + last flush"]
    Worker["ProgressWorker<br/>Batch up to 50 events<br/>or 5 seconds"]
    SQLite[("SQLite<br/>Durable progress")]

    Browser -->|"1. GET /api/playback/{id}<br/>X-User-Id + X-Stream-Id"| Nginx
    Nginx -->|"2. Proxy API request"| API
    API <-->|"3. Check/create lease<br/>Read/write playback cache"| Redis
    API -->|"4. Manifest URL"| Nginx
    Nginx -->|"5. Playback response"| Browser
    Browser <-->|"6. HLS manifest + segments<br/>Video bypasses the API"| CDN

    Browser -->|"7. POST heartbeat every 10s<br/>while playing"| Nginx
    Nginx -->|"8. Proxy heartbeat"| API
    API <-->|"9. Renew lease<br/>Store latest progress"| Redis
    API -->|"10. Enqueue heartbeat<br/>Return 202 Accepted"| Channel
    API -->|"Track pending event"| Status
    Channel -->|"11. Read and group events"| Worker
    Worker -->|"12. Save latest user/video position"| SQLite
    Worker -->|"Update pending count<br/>and flush time"| Status

    Browser -->|"13. GET progress every 2s"| Nginx
    Nginx --> API
    API -.->|"Read fast state"| Redis
    API -.->|"Read durable progress"| SQLite
    API -.->|"Read queue and flush status"| Status
    API -->|"Redis + database + flush status"| Browser

    classDef client fill:#183153,stroke:#6ee7d2,color:#fff
    classDef edge fill:#21334b,stroke:#7aa2c8,color:#fff
    classDef service fill:#27324a,stroke:#a78bfa,color:#fff
    classDef fast fill:#512b1e,stroke:#fb923c,color:#fff
    classDef durable fill:#263b2d,stroke:#4ade80,color:#fff
    classDef transient fill:#3b2f1e,stroke:#facc15,color:#fff

    class Browser client
    class CDN edge
    class Nginx,API service
    class Redis fast
    class Channel,Status,Worker transient
    class SQLite durable
```

### How to Read the Map

1. **Playback control path:** the browser asks the local API for a preset's manifest URL. Redis atomically handles the active-stream limit and caches playback metadata.
2. **Media path:** HLS.js downloads the actual HLS manifest and video segments directly from the external CDN. Media bytes do not travel through Redis or the API.
3. **Heartbeat path:** every 10 seconds of active playback, Angular sends the current video position to the API.
4. **Fast state:** Redis receives and serves the newest progress immediately, and the stream lease is renewed.
5. **Eventual persistence:** the API queues the heartbeat, returns `202 Accepted`, and `ProgressWorker` batches the event into SQLite.
6. **Read path:** the progress endpoint reads Redis and SQLite together, allowing the dashboard to expose both views and any pending queue work.

> Redis is the fast state store. SQLite is the durable state store. The in-memory channel and pending counters are process-local, so queued events are lost if the API process stops before a flush. This makes Redis and SQLite intentionally different for a short period after each heartbeat.

## Backend Behavior

- Controllers own HTTP concerns such as routes, headers, validation, and status codes.
- Services own Redis, caching, queue, and database coordination; controllers do not access stores directly.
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
