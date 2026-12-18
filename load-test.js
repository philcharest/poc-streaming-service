import http from 'k6/http';
import { check, sleep } from 'k6';
import { Rate } from 'k6/metrics';
import { randomBytes } from 'k6/crypto';

const cacheHits = new Rate('cache_hits');
const baseUrl = __ENV.BASE_URL || 'http://host.docker.internal:8080';
const runId = Array.from(new Uint8Array(randomBytes(8)), (byte) => byte.toString(16).padStart(2, '0')).join('');

export const options = {
  stages: [
    { duration: '15s', target: 200 },
    { duration: '15s', target: 200 },
    { duration: '5s', target: 0 },
  ],
  vus: 10,
  thresholds: {
    http_req_duration: ['p(95)<100'],
    checks: ['rate>0.99'],
  },
};

export default function () {
  const userId = `load-${runId}-${__VU}`;
  const headers = { 'X-User-Id': userId, 'X-Stream-Id': `stream-${__VU}` };
  const playback = http.get(`${baseUrl}/api/playback/bunny`, { headers });
  check(playback, { 'playback succeeds': (r) => r.status === 200 });
  if (playback.status === 200) cacheHits.add(playback.headers['X-Cache'] === 'HIT');
  const heartbeat = http.post(`${baseUrl}/api/telemetry/heartbeat`,
    JSON.stringify({ userId, videoId: 'bunny', positionSeconds: Math.random() * 3600 }),
    { headers: { ...headers, 'Content-Type': 'application/json' } });
  check(heartbeat, { 'heartbeat accepted': (r) => r.status === 202 });
  sleep(1);
}
