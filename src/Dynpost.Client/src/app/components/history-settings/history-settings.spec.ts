import { TestBed } from '@angular/core/testing';
import { Bridge } from '../../services/bridge';
import { HistorySettings } from './history-settings';

describe('HistorySettings', () => {
  async function setup() {
    const history = { enabled: true, maxEntries: 20, maxBodyBytes: 1024 * 1024 };
    const send = vi.fn().mockResolvedValue({ theme: 'light', history, activityOrder: [] });
    TestBed.configureTestingModule({
      imports: [HistorySettings],
      providers: [{ provide: Bridge, useValue: { isDesktop: true, send } }],
    });
    const fixture = TestBed.createComponent(HistorySettings);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const input = (name: string) => root.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
    const type = (name: string, value: string) => {
      input(name).value = value;
      input(name).dispatchEvent(new Event('input', { bubbles: true }));
    };
    const submit = async () => {
      root.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { fixture, root, send, input, type, submit };
  }

  it('shows the settings and saves the changes in bytes', async () => {
    const { fixture, root, send, input, type, submit } = await setup();
    expect(input('maxEntries').value).toBe('20');
    expect(input('maxBodyKb').value).toBe('1024');

    type('maxEntries', '50');
    type('maxBodyKb', '256');
    await submit();

    expect(send).toHaveBeenLastCalledWith('settings.setHistory', {
      enabled: true,
      maxEntries: 50,
      maxBodyBytes: 256 * 1024,
    });
    expect(root.querySelector('[role="status"]')?.textContent).toContain('Saved');

    type('maxEntries', '60');
    fixture.detectChanges();
    expect(root.querySelector('[role="status"]')).toBeNull();
  });

  it('refuses limits out of range without saving', async () => {
    const { root, send, type, submit } = await setup();

    type('maxEntries', '0');
    await submit();

    expect(root.querySelector('[role="alert"]')?.textContent).toContain('between 1 and 500');
    expect(send).not.toHaveBeenCalledWith('settings.setHistory', expect.anything());
    expect(root.querySelector('[role="status"]')).toBeNull();
  });
});
