import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { TestBed } from '@angular/core/testing';
import { Mock } from 'vitest';
import { RunScheduleDto, RunSchedulePreviewDto } from '../../../../models/messages';
import { Bridge } from '../../../../services/bridge';
import { testDateTime, useTestDateFormat } from '../../../../testing/date-format';
import { PREVIEW_DELAY_MS, ScheduleDialog } from './schedule-dialog';

describe('ScheduleDialog', () => {
  let send: Mock;
  let close: Mock;
  let preview: RunSchedulePreviewDto;

  afterEach(() => vi.useRealTimers());

  async function create(schedule: RunScheduleDto | null) {
    preview = { nextRuns: [], error: null };
    send = vi.fn(async (type: string, payload: { schedule: RunScheduleDto | null }) =>
      type === 'runSchedule.get'
        ? schedule
        : type === 'runSchedule.preview'
          ? preview
          : payload.schedule,
    );
    close = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: Bridge, useValue: { send } },
        { provide: DialogRef, useValue: { close } },
        { provide: DIALOG_DATA, useValue: { path: 'plans/a.run.yaml', name: 'A' } },
      ],
    });
    useTestDateFormat();
    const fixture = TestBed.createComponent(ScheduleDialog);
    await fixture.whenStable();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const button = (label: string) =>
      [...element.querySelectorAll('button')].find((b) => b.textContent?.trim() === label)!;
    const input = (name: string) => element.querySelector(`[name="${name}"]`) as HTMLInputElement;
    const type = (name: string, value: string) => {
      input(name).value = value;
      input(name).dispatchEvent(new Event('input'));
      fixture.detectChanges();
    };
    const submit = async () => {
      element.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const saved = () => send.mock.calls.find(([t]) => t === 'runSchedule.set')?.[1];
    return { fixture, element, button, input, type, submit, saved };
  }

  it('saves an interval, counted from now or within hours on some days', async () => {
    const { fixture, button, type, input, submit, saved } = await create(null);

    type('every', '2');
    await submit();
    expect(saved()).toEqual({
      path: 'plans/a.run.yaml',
      schedule: { enabled: true, kind: 'interval', everyMinutes: 120 },
    });

    input('windowed').click();
    fixture.detectChanges();
    type('from', '08:00');
    button('Sat').click();
    fixture.detectChanges();
    send.mockClear();
    await submit();
    expect(saved()!.schedule).toEqual({
      enabled: true,
      kind: 'interval',
      everyMinutes: 120,
      from: '08:00',
      to: '18:00',
      days: ['mon', 'tue', 'wed', 'thu', 'fri', 'sat'],
    });
  });

  it('shows and saves several times a day', async () => {
    const { fixture, button, input, submit, saved } = await create({
      enabled: true,
      kind: 'times',
      times: ['08:30', '17:45'],
      days: ['mon', 'fri'],
    });
    expect(input('time0').value).toBe('08:30');
    expect(button('Mon').getAttribute('aria-pressed')).toBe('true');

    button('Add time').click();
    fixture.detectChanges();
    button('Every day').click();
    fixture.detectChanges();
    await submit();

    expect(saved()!.schedule).toEqual({
      enabled: true,
      kind: 'times',
      times: ['08:30', '17:45', '12:00'],
      days: ['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'],
    });
  });

  it('saves a minute past chosen hours', async () => {
    const { fixture, element, button, type, submit, saved } = await create(null);

    button('Hourly').click();
    fixture.detectChanges();
    type('minute', '5');
    (element.querySelector('[aria-label="Hour 13"]') as HTMLElement).click();
    fixture.detectChanges();
    await submit();

    expect(saved()!.schedule).toEqual({
      enabled: true,
      kind: 'hours',
      minute: 5,
      hours: [9, 13],
      days: ['mon', 'tue', 'wed', 'thu', 'fri'],
    });
  });

  it('previews the next runs of a cron expression, or why it is invalid', async () => {
    const { fixture, element, button, type } = await create(null);
    vi.useFakeTimers();
    button('Cron').click();
    fixture.detectChanges();

    preview = { nextRuns: ['2026-12-04T09:30:00Z'], error: null };
    type('cron', '30 9 * * fri');
    await vi.advanceTimersByTimeAsync(PREVIEW_DELAY_MS);
    fixture.detectChanges();
    expect(send).toHaveBeenCalledWith('runSchedule.preview', {
      schedule: { enabled: true, kind: 'cron', cron: '30 9 * * fri' },
    });
    expect(element.querySelector('[data-preview]')?.textContent).toContain(
      testDateTime('2026-12-04T09:30:00Z'),
    );

    preview = { nextRuns: [], error: 'A cron expression has five fields.' };
    type('cron', '30 9');
    await vi.advanceTimersByTimeAsync(PREVIEW_DELAY_MS);
    fixture.detectChanges();
    expect(element.querySelector('[data-preview]')?.textContent).toContain('five fields');
  });

  it('refuses days left empty', async () => {
    const { fixture, element, button, submit, saved } = await create({
      enabled: true,
      kind: 'times',
      times: ['09:30'],
      days: ['mon'],
    });

    button('Mon').click();
    fixture.detectChanges();
    await submit();

    expect(element.textContent).toContain('Pick at least one day.');
    expect(saved()).toBeUndefined();
  });

  it('removes the schedule', async () => {
    const { button } = await create({ enabled: false, kind: 'interval', everyMinutes: 30 });

    button('Remove schedule').click();
    await vi.waitFor(() => expect(close).toHaveBeenCalledWith(true));

    expect(send).toHaveBeenCalledWith('runSchedule.set', {
      path: 'plans/a.run.yaml',
      schedule: null,
    });
  });
});
