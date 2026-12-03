import { TestBed } from '@angular/core/testing';
import { Bridge } from './bridge';
import { ThemeStore } from './theme-store';

describe('ThemeStore', () => {
  let listeners: ((event: MediaQueryListEvent) => void)[];
  let prefersDark: boolean;

  function setup() {
    const send = vi.fn().mockResolvedValue({});
    listeners = [];
    vi.stubGlobal(
      'matchMedia',
      vi.fn((query: string) => ({
        media: query,
        matches: prefersDark,
        addEventListener: (_: string, listener: (event: MediaQueryListEvent) => void) =>
          listeners.push(listener),
        removeEventListener: vi.fn(),
      })),
    );
    TestBed.configureTestingModule({
      providers: [{ provide: Bridge, useValue: { isDesktop: true, send } }],
    });
    const store = TestBed.inject(ThemeStore);
    const isDarkClass = () => {
      TestBed.tick();
      return document.documentElement.classList.contains('dark');
    };
    return { store, send, isDarkClass };
  }

  beforeEach(() => (prefersDark = false));
  afterEach(() => {
    vi.unstubAllGlobals();
    document.documentElement.classList.remove('dark');
  });

  it('applies the light and dark themes whatever the system prefers', () => {
    prefersDark = true;
    const { store, isDarkClass } = setup();

    store.theme.set('light');
    expect(isDarkClass()).toBe(false);
    store.theme.set('dark');
    expect(isDarkClass()).toBe(true);
    expect(store.monacoTheme()).toBe('vs-dark');
  });

  it('follows the system appearance with the system theme, and its changes', () => {
    prefersDark = true;
    const { store, isDarkClass } = setup();

    store.theme.set('system');
    expect(isDarkClass()).toBe(true);

    listeners.forEach((listener) => listener({ matches: false } as MediaQueryListEvent));
    expect(isDarkClass()).toBe(false);
    expect(store.monacoTheme()).toBe('vs');
  });

  it('saves the picked theme and goes back when saving fails', async () => {
    const { store, send } = setup();

    await store.setTheme('system');
    expect(send).toHaveBeenCalledWith('settings.setTheme', { theme: 'system' });
    expect(store.theme()).toBe('system');

    send.mockRejectedValueOnce(new Error('disk full'));
    vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    await store.setTheme('dark');
    expect(store.theme()).toBe('system');
  });
});
