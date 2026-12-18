# OTT streaming sandbox

A local .NET 8, Redis, SQLite, Angular/hls.js and k6 playground. This is a demonstration, not an authentication or production streaming service.

## Start

Install Docker with Compose, then run:

```sh
docker compose up --build
```

Open the dashboard at http://localhost:4200, the API at http://localhost:8080, and RedisInsight at http://localhost:8001. In RedisInsight, add a Redis connection using host `redis` and port `6379`. Check http://localhost:8080/health for Redis and SQLite connectivity. SQLite, Redis, and RedisInsight data are stored in Docker volumes; `docker compose down -v` removes them.

Select a user and a preset, or enter a public HLS manifest URL and click **Play URL**. Public manifests and their segments must be reachable by the browser and allow cross-origin requests. The custom URL uses the `bunny` playback identity for authorization and progress. Native HLS browsers may not report an individual quality level. Paused streams expire after 30 seconds; restart playback with a preset if the lease has expired.

## API and telemetry

* `GET /api/playback/{bunny|bipbop|tears}` requires `X-User-Id`. It returns `X-Cache: MISS` or `HIT` and `X-Stream-Id`. Send that stream ID in `X-Stream-Id` on subsequent requests for the same tab; a missing ID creates a new lease. At most two live leases per user are allowed. `DELETE /api/playback/session` releases a lease using both headers.
* `POST /api/telemetry/heartbeat` accepts JSON such as `{"userId":"user-1","videoId":"bunny","positionSeconds":12.5}`. Include `X-User-Id` and `X-Stream-Id` to renew the lease. Redis is updated immediately; an in-memory channel queues the event for SQLite.
* `GET /api/telemetry/progress/user-1` shows the Redis and SQLite states, pending event count and last successful flush time. A batch flushes after 50 events or 5 seconds from the first event; failures are retried.

The queue and flush statistics are process-local and queued events are lost if the API stops. Stream limiting is a Redis-backed demo, not a substitute for authenticated session management. The API deliberately allows cross-origin requests and listens on all interfaces so Dockerized k6 can reach it. Run the stack only on a trusted host/network; do not expose it to the internet.

## Spike test

With the stack running, on Docker Desktop run:

```sh
docker run --rm -i grafana/k6 run - < load-test.js
```

On Linux Docker Engine, add a host gateway mapping:

```sh
docker run --rm -i --add-host host.docker.internal:host-gateway grafana/k6 run - < load-test.js
```

The test ramps from 10 to 200 virtual users in 15 seconds, reports the `cache_hits` rate, and asserts p95 request latency below 100 ms. Results depend on local resources; the threshold is a target, not a guarantee. Override the API address with `-e BASE_URL=http://...` before the image name if needed.
