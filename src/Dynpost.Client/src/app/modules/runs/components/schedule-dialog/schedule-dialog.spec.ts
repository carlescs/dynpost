import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { TestBed } from '@angular/core/testing';
import { Mock } from 'vitest';
import { RunScheduleDto } from '../../../../models/messages';
import { Bridge } from '../../../../services/bridge';
import { testDateTime, useTestDateFormat } from '../../../../testing/date-format';
import { ScheduleDialog } from './schedule-dialog';

describe('ScheduleDialog', () => {
  let send: Mock;
  let close: Mock;

  async function create(schedule: RunScheduleDto | null) {
    send = vi.fn(async (type: string, payload: { schedule: RunScheduleDto | null }) =>
      type === 'runSchedule.get' ? schedule : payload.schedule,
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
    const submit = async () => {
      element.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { fixture, element, button, input, submit };
  }

  it('saves an interval in minutes', async () => {
    const { fixture, input, submit } = await create(null);

    input('every').value = '2';
    input('every').dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await submit();

    expect(send).toHaveBeenCalledWith('runSchedule.set', {
      path: 'plans/a.run.yaml',
      schedule: { enabled: true, kind: 'interval', everyMinutes: 120 },
    });
    expect(close).toHaveBeenCalledWith(true);
  });

  it('shows a weekly schedule with its next run, and saves the days picked', async () => {
    const next = '2026-12-04T09:30:00Z';
    const { fixture, element, button, input, submit } = await create({
      enabled: true,
      kind: 'weekly',
      at: '09:30',
      days: ['mon', 'fri'],
      nextRun: next,
    });
    expect(input('at').value).toBe('09:30');
    expect(element.textContent).toContain(`Next run: ${testDateTime(next)}`);
    expect(button('Mon').getAttribute('aria-pressed')).toBe('true');

    button('Wed').click();
    button('Mon').click();
    fixture.detectChanges();
    await submit();

    expect(send).toHaveBeenCalledWith('runSchedule.set', {
      path: 'plans/a.run.yaml',
      schedule: { enabled: true, kind: 'weekly', at: '09:30', days: ['wed', 'fri'] },
    });
  });

  it('refuses a week without days', async () => {
    const { fixture, element, button, submit } = await create({
      enabled: true,
      kind: 'weekly',
      at: '09:30',
      days: ['mon'],
    });

    button('Mon').click();
    fixture.detectChanges();
    await submit();

    expect(element.textContent).toContain('Pick at least one day.');
    expect(send).not.toHaveBeenCalledWith('runSchedule.set', expect.anything());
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
