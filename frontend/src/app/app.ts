import { Component, ElementRef, OnDestroy, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import Hls from 'hls.js';

interface Playback {
  videoId: string;
  title: string;
  manifestUrl: string;
}

@Component({
  selector: 'app-root',
  imports: [FormsModule],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App implements OnDestroy {
  @ViewChild('player') player?: ElementRef<HTMLVideoElement>;
  userId = 'user-1';
  manualUrl = 'https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8';
  title = 'Choose a stream';
  videoId = '';
  quality = '—';
  buffer = 0;
  cache = '—';
  latency = 0;
  queue = 'Idle';
  lastFlush = '—';
  error = '';
  private streamId = crypto.randomUUID();
  private leaseUser = this.userId;
  private hls?: Hls;
  private requestNumber = 0;
  private readonly metricsTimer = window.setInterval(() => this.updateMetrics(), 1000);
  private readonly heartbeatTimer = window.setInterval(() => void this.heartbeat(), 10000);
  private readonly progressTimer = window.setInterval(() => void this.refreshProgress(), 2000);

  async play(id: string, manual = false): Promise<void> {
    const request = ++this.requestNumber;
    const user = this.userId;
    const stream = this.streamId;
    this.error = '';
    const start = performance.now();
    try {
      const response = await fetch(`/api/playback/${id}`, { headers: this.headers() });
      if (request !== this.requestNumber) {
        if (response.ok && stream !== this.streamId) this.release(user, stream);
        return;
      }
      this.latency = Math.round(performance.now() - start);
      if (!response.ok) throw new Error(response.status === 429 ? 'This user already has two active streams.' : `Playback failed (${response.status}).`);
      const playback = await response.json() as Playback;
      if (request !== this.requestNumber) {
        if (stream !== this.streamId) this.release(user, stream);
        return;
      }
      this.cache = response.headers.get('X-Cache') ?? '—';
      this.videoId = playback.videoId;
      this.title = manual ? 'Custom stream' : playback.title;
      this.attach(manual ? this.manualUrl : playback.manifestUrl);
      await this.refreshProgress();
    } catch (error) {
      if (request === this.requestNumber) this.error = String(error);
    }
  }

  async changeUser(): Promise<void> {
    ++this.requestNumber;
    this.hls?.destroy();
    this.hls = undefined;
    const video = this.player?.nativeElement;
    video?.pause();
    video?.removeAttribute('src');
    video?.load();
    this.videoId = '';
    this.title = 'Choose a stream';
    this.quality = '—';
    this.cache = '—';
    this.buffer = 0;
    this.queue = 'Idle';
    this.lastFlush = '—';
    this.error = '';
    this.release(this.leaseUser, this.streamId);
    this.streamId = crypto.randomUUID();
    this.leaseUser = this.userId;
    await this.refreshProgress();
  }

  ngOnDestroy(): void {
    ++this.requestNumber;
    window.clearInterval(this.metricsTimer);
    window.clearInterval(this.heartbeatTimer);
    window.clearInterval(this.progressTimer);
    this.hls?.destroy();
    this.release(this.leaseUser, this.streamId);
  }

  private headers(): Record<string, string> {
    return { 'X-User-Id': this.userId, 'X-Stream-Id': this.streamId };
  }

  private release(user: string, stream: string): void {
    void fetch('/api/playback/session', {
      method: 'DELETE', headers: { 'X-User-Id': user, 'X-Stream-Id': stream }, keepalive: true,
    }).catch(() => {});
  }

  private attach(url: string): void {
    const video = this.player?.nativeElement;
    if (!video) return;
    let manifest: URL;
    try {
      manifest = new URL(url);
      if (manifest.protocol !== 'https:' && manifest.protocol !== 'http:') throw new Error();
    } catch {
      this.error = 'Enter a valid HTTP(S) manifest URL.';
      return;
    }
    this.hls?.destroy();
    this.quality = '—';
    if (Hls.isSupported()) {
      const hls = new Hls();
      this.hls = hls;
      hls.on(Hls.Events.LEVEL_SWITCHED, (_, data) => {
        const level = hls.levels[data.level];
        this.quality = level ? `${level.width}×${level.height} / ${Math.round(level.bitrate / 1000)} kbps` : '—';
      });
      hls.on(Hls.Events.ERROR, (_, data) => {
        if (data.fatal) this.error = `HLS error: ${data.details}`;
      });
      hls.loadSource(manifest.href);
      hls.attachMedia(video);
    } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
      video.src = manifest.href;
      this.quality = 'Native HLS';
    } else {
      this.error = 'HLS is not supported by this browser.';
      return;
    }
    void video.play().catch(() => { this.error = 'Press play to start the video.'; });
  }

  private updateMetrics(): void {
    const video = this.player?.nativeElement;
    if (!video) return;
    this.buffer = 0;
    for (let i = 0; i < video.buffered.length; i++) {
      if (video.buffered.start(i) <= video.currentTime && video.buffered.end(i) >= video.currentTime) {
        this.buffer = Math.max(0, video.buffered.end(i) - video.currentTime);
        break;
      }
    }
  }

  private async heartbeat(): Promise<void> {
    const video = this.player?.nativeElement;
    if (!video || video.paused || video.ended || !this.videoId) return;
    try {
      const response = await fetch('/api/telemetry/heartbeat', {
        method: 'POST',
        headers: { ...this.headers(), 'Content-Type': 'application/json' },
        body: JSON.stringify({ userId: this.userId, videoId: this.videoId, positionSeconds: video.currentTime }),
      });
      if (!response.ok) throw new Error(`Heartbeat failed (${response.status}).`);
      const result = await response.json() as { pending: number };
      this.queue = `${result.pending} pending`;
    } catch (error) {
      this.queue = 'Error';
      this.error = String(error);
    }
  }

  private async refreshProgress(): Promise<void> {
    try {
      const user = this.userId;
      const response = await fetch(`/api/telemetry/progress/${encodeURIComponent(user)}`);
      if (!response.ok) throw new Error();
      const progress = await response.json() as { queue: { pending: number; lastFlushUtc: string | null } };
      if (user !== this.userId) return;
      this.queue = `${progress.queue.pending} pending`;
      this.lastFlush = progress.queue.lastFlushUtc ? new Date(progress.queue.lastFlushUtc).toLocaleTimeString() : '—';
    } catch {
      this.queue = 'Unavailable';
    }
  }
}
