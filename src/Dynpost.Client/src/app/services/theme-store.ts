import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, effect, inject, signal } from '@angular/core';
import { Bridge } from './bridge';
import { Theme } from '../models/messages';

/**
 * The color theme: light, dark, or `system`, which follows the operating system's appearance (the
 * webview's `prefers-color-scheme`) and changes with it. It is remembered by the host in the user's
 * settings file. Dark mode is the `dark` class on the root element, which re-maps the color palette
 * in `tailwind.css`.
 */
@Injectable({ providedIn: 'root' })
export class ThemeStore {
  private readonly bridge = inject(Bridge);
  private readonly document = inject(DOCUMENT);

  readonly theme = signal<Theme>('light');
  /** Whether the operating system currently prefers a dark appearance. */
  readonly systemDark = signal(false);
  readonly isDark = computed(() => {
    const theme = this.theme();
    return theme === 'dark' || (theme === 'system' && this.systemDark());
  });
  readonly monacoTheme = computed(() => (this.isDark() ? 'vs-dark' : 'vs'));
  private selection = 0;
  private saveQueue: Promise<void> = Promise.resolve();

  constructor() {
    const query = this.document.defaultView?.matchMedia?.('(prefers-color-scheme: dark)');
    if (query) {
      this.systemDark.set(query.matches);
      const onChange = (event: MediaQueryListEvent) => this.systemDark.set(event.matches);
      query.addEventListener('change', onChange);
      inject(DestroyRef).onDestroy(() => query.removeEventListener('change', onChange));
    }
    effect(() => {
      this.document.documentElement.classList.toggle('dark', this.isDark());
    });
  }

  async load(): Promise<void> {
    const selection = this.selection;
    try {
      const settings = await this.bridge.send('settings.get');
      if (selection === this.selection) this.theme.set(settings.theme);
    } catch (error) {
      console.warn('Could not load the settings', error);
    }
  }

  async setTheme(theme: Theme): Promise<void> {
    const previous = this.theme();
    const selection = ++this.selection;
    this.theme.set(theme);
    const save = this.saveQueue.then(() => this.bridge.send('settings.setTheme', { theme }));
    this.saveQueue = save.then(
      () => undefined,
      () => undefined,
    );
    try {
      await save;
    } catch (error) {
      if (selection === this.selection) this.theme.set(previous);
      console.warn('Could not save the theme', error);
    }
  }
}
