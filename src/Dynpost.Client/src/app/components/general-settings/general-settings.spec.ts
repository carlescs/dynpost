import { TestBed } from '@angular/core/testing';
import { Bridge } from '../../services/bridge';
import { ThemeStore } from '../../services/theme-store';
import { UpdateStore } from '../../services/update-store';
import { WindowFrame } from '../../services/window-frame';
import { GeneralSettings } from './general-settings';

describe('GeneralSettings', () => {
  function setup() {
    const send = vi.fn().mockResolvedValue([]);
    TestBed.configureTestingModule({
      imports: [GeneralSettings],
      providers: [{ provide: Bridge, useValue: { isDesktop: true, send } }],
    });
    const fixture = TestBed.createComponent(GeneralSettings);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const switchNamed = (name: string) =>
      [...root.querySelectorAll<HTMLButtonElement>('[role="switch"]')].find((b) =>
        b.textContent?.includes(name),
      );
    return { fixture, root, send, switchNamed };
  }

  const checkButton = (root: HTMLElement) =>
    [...root.querySelectorAll<HTMLButtonElement>('button')].find((b) =>
      b.textContent?.includes('for updates'),
    );

  it('picks the light, dark or system theme', () => {
    const { fixture, root } = setup();
    const store = TestBed.inject(ThemeStore);
    const setTheme = vi.spyOn(store, 'setTheme').mockResolvedValue();
    const radio = (label: string) =>
      [...root.querySelectorAll<HTMLButtonElement>('[role="radio"]')].find((b) =>
        b.textContent?.includes(label),
      )!;

    expect(radio('Light').getAttribute('aria-checked')).toBe('true');
    expect(radio('System').getAttribute('aria-checked')).toBe('false');
    radio('System').click();
    expect(setTheme).toHaveBeenCalledWith('system');

    store.theme.set('system');
    fixture.detectChanges();
    expect(radio('System').getAttribute('aria-checked')).toBe('true');
    expect(root.querySelector('[data-theme-note]')).not.toBeNull();

    radio('Dark').click();
    expect(setTheme).toHaveBeenCalledWith('dark');
  });

  it('offers the system title bar in the desktop app', () => {
    const { fixture, switchNamed } = setup();
    const frame = TestBed.inject(WindowFrame);
    const setNative = vi.spyOn(frame, 'setNativeTitleBar').mockResolvedValue();
    frame.state.set({ frame: 'custom', platform: 'linux', maximized: false, tray: false });
    fixture.detectChanges();

    const toggle = switchNamed('System title bar')!;
    expect(toggle.getAttribute('aria-checked')).toBe('false');
    toggle.click();

    expect(setNative).toHaveBeenCalledWith(true);
  });

  it('offers the tray settings where the system has a tray', () => {
    const { fixture, switchNamed } = setup();
    const frame = TestBed.inject(WindowFrame);
    const setTray = vi.spyOn(frame, 'setTray').mockResolvedValue();
    frame.state.set({ frame: 'custom', platform: 'linux', maximized: false, tray: false });
    fixture.detectChanges();
    expect(switchNamed('Minimize to tray')).toBeUndefined();

    frame.state.set({ frame: 'custom', platform: 'linux', maximized: false, tray: true });
    fixture.detectChanges();
    switchNamed('Minimize to tray')!.click();
    switchNamed('Close to tray')!.click();

    expect(setTray).toHaveBeenCalledWith({ minimizeToTray: true });
    expect(setTray).toHaveBeenCalledWith({ closeToTray: true });
  });

  it('checks for updates on demand and shows the result', async () => {
    const { fixture, root, send } = setup();
    let answer!: (status: unknown) => void;
    send.mockImplementation((type: string) =>
      type === 'update.check' ? new Promise((resolve) => (answer = resolve)) : Promise.resolve([]),
    );

    checkButton(root)!.click();
    fixture.detectChanges();
    expect(send).toHaveBeenCalledWith('update.check');
    expect(checkButton(root)!.disabled).toBe(true);
    expect(checkButton(root)!.textContent).toContain('Checking for updates…');

    answer({ state: 'upToDate', currentVersion: '1.0.0' });
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    expect(checkButton(root)!.disabled).toBe(false);
    expect(root.querySelector('[data-update-check-note]')!.textContent).toContain(
      'Dynpost 1.0.0 is up to date',
    );
  });

  it('offers the restart when a check on demand downloads an update', async () => {
    const { fixture, root, send } = setup();
    const restart = vi.spyOn(TestBed.inject(UpdateStore), 'restart').mockResolvedValue();
    send.mockImplementation(async (type: string) =>
      type === 'update.check' ? { state: 'ready', currentVersion: '1.0.0', version: '1.1.0' } : [],
    );

    checkButton(root)!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(checkButton(root)).toBeUndefined();
    expect(root.textContent).toContain('Dynpost 1.1.0 is ready');
    [...root.querySelectorAll<HTMLButtonElement>('button')]
      .find((b) => b.textContent?.includes('Restart to update'))!
      .click();
    expect(restart).toHaveBeenCalled();
  });

  it('shows why a check on demand failed', async () => {
    const { fixture, root, send } = setup();
    send.mockImplementation(async (type: string) => {
      if (type === 'update.check') throw new Error('Could not check for updates: offline');
      return [];
    });

    checkButton(root)!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    const note = root.querySelector('[data-update-check-note]')!;
    expect(note.textContent).toContain('offline');
    expect(note.classList).toContain('text-rose-700');
  });

  it('disables the check for copies that cannot update themselves', () => {
    const { fixture, root } = setup();
    TestBed.inject(UpdateStore).supported.set(false);
    fixture.detectChanges();

    expect(checkButton(root)!.disabled).toBe(true);
    expect(root.querySelector('[data-update-check-note]')!.textContent).toContain(
      'Only installed copies can update themselves',
    );
  });
});
