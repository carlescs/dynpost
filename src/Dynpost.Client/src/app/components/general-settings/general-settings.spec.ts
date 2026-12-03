import { TestBed } from '@angular/core/testing';
import { Bridge } from '../../services/bridge';
import { ThemeStore } from '../../services/theme-store';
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

  it('switches dark mode', () => {
    const { switchNamed } = setup();
    const setDark = vi.spyOn(TestBed.inject(ThemeStore), 'setDark').mockResolvedValue();

    expect(switchNamed('Dark mode')!.getAttribute('aria-checked')).toBe('false');
    switchNamed('Dark mode')!.click();

    expect(setDark).toHaveBeenCalledWith(true);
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
});
