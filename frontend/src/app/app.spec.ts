import { TestBed } from '@angular/core/testing';
import { App } from './app';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it('should render title', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h1')?.textContent).toContain('Playback & infrastructure');
  });

  it('sends the user and tab identity and reports the stream limit', async () => {
    const fetchSpy = spyOn(window, 'fetch').and.resolveTo(new Response(null, { status: 429 }));
    const fixture = TestBed.createComponent(App);
    await fixture.componentInstance.play('bunny');

    expect(fetchSpy).toHaveBeenCalledWith('/api/playback/bunny', jasmine.objectContaining({
      headers: jasmine.objectContaining({ 'X-User-Id': 'user-1', 'X-Stream-Id': jasmine.any(String) }),
    }));
    expect(fixture.componentInstance.error).toContain('two active streams');
    fixture.destroy();
  });
});
