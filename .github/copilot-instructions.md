# Copilot Repository Instructions

## Start here

- Read `docs/context/REPOSITORY_CONTEXT.md` before implementation work.
- Keep instructions concise and repository-wide here; put detailed architecture and operating knowledge in `docs/context/`.
- Update `docs/context/REPOSITORY_CONTEXT.md` when verified repository behavior, structure, or workflows change.
- Do not store secrets or speculative assumptions in repository instructions.

## Repository shape

- `backend/`: .NET 8 ASP.NET Core minimal API and hosted SQLite batch worker.
- `frontend/`: Angular 20 dashboard using HLS.js.
- `docker-compose.yml`: Redis, API, frontend, and RedisInsight services.
- `load-test.js`: k6 spike test.

## Implementation conventions

- Preserve the trusted local-demo boundaries; do not present Redis stream limiting or permissive CORS as production authentication or security.
- Keep the API and frontend behavior consistent with the existing header contract:
  - `X-User-Id`
  - `X-Stream-Id`
  - `X-Cache`
- Preserve Redis lease semantics and SQLite eventual-consistency behavior unless a task explicitly changes them.
- Follow existing strict Angular and TypeScript settings.
- Use 2-space indentation and single quotes in TypeScript.
- Add focused tests for behavior changes.

## Validation

Run the smallest applicable checks:

```sh
dotnet build backend/backend.csproj
npm run build --prefix frontend
npm test --prefix frontend -- --watch=false --browsers=ChromeHeadless
docker compose up --build
curl http://localhost:8080/health
```
