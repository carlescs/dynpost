import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { Component, DestroyRef, OnInit, computed, effect, inject, signal } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import { faPlus, faXmark } from '@fortawesome/free-solid-svg-icons';
import { RunScheduleDto } from '../../../../models/messages';
import { Bridge, BridgeError } from '../../../../services/bridge';
import { DateFormatStore } from '../../../../services/date-format-store';

/** The plan whose schedule the dialog edits. */
export interface ScheduleDialogData {
  path: string;
  name: string;
}

/** The days of the week, as the host names them, Monday first. */
export const WEEK_DAYS = [
  { id: 'mon', label: 'Mon' },
  { id: 'tue', label: 'Tue' },
  { id: 'wed', label: 'Wed' },
  { id: 'thu', label: 'Thu' },
  { id: 'fri', label: 'Fri' },
  { id: 'sat', label: 'Sat' },
  { id: 'sun', label: 'Sun' },
] as const;

/** The kinds of schedule, as the dialog's tabs show them. */
export const SCHEDULE_KINDS = [
  { kind: 'interval', label: 'Every' },
  { kind: 'times', label: 'At times' },
  { kind: 'hours', label: 'Hourly' },
  { kind: 'cron', label: 'Cron' },
] as const;

type Kind = RunScheduleDto['kind'];

/** How long the dialog waits after an edit before it asks the host for the next runs. */
export const PREVIEW_DELAY_MS = 300;

const ALL_DAYS = WEEK_DAYS.map((d) => d.id as string);
const WEEKDAYS = ALL_DAYS.slice(0, 5);

/**
 * Edits when a run plan runs on its own, in the background: every so many minutes or hours
 * (optionally only between two times on some days), at some times of day, at a minute past some
 * hours, or as a cron expression. The next runs are previewed as it is edited. Opened with
 * `Dialogs.open`; closes with `true` when the schedule was saved or removed.
 */
@Component({
  selector: 'app-schedule-dialog',
  imports: [FaIconComponent],
  templateUrl: './schedule-dialog.html',
})
export class ScheduleDialog implements OnInit {
  private readonly bridge = inject(Bridge);
  protected readonly dates = inject(DateFormatStore);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  protected readonly data = inject<ScheduleDialogData>(DIALOG_DATA);
  protected readonly days = WEEK_DAYS;
  protected readonly kinds = SCHEDULE_KINDS;
  protected readonly hourOptions = Array.from({ length: 24 }, (_, hour) => hour);
  protected readonly faXmark = faXmark;
  protected readonly faPlus = faPlus;

  protected readonly loaded = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Whether the plan has a saved schedule, which can be removed. */
  protected readonly hasSaved = signal(false);

  protected readonly enabled = signal(true);
  protected readonly kind = signal<Kind>('interval');
  protected readonly every = signal(1);
  protected readonly unit = signal<'minutes' | 'hours'>('hours');
  /** Whether an interval runs only between `from` and `to` on `selectedDays`. */
  protected readonly windowed = signal(false);
  protected readonly from = signal('09:00');
  protected readonly to = signal('18:00');
  protected readonly times = signal<string[]>(['09:00']);
  protected readonly minute = signal(0);
  protected readonly hours = signal<number[]>([9]);
  protected readonly cron = signal('*/15 9-17 * * 1-5');
  protected readonly selectedDays = signal<string[]>(WEEKDAYS);

  /** The next runs of the schedule as edited, and why it isn't valid (from the host). */
  protected readonly preview = signal<{ nextRuns: string[]; error: string | null } | null>(null);

  /** Whether the kind being edited runs on chosen days. */
  protected readonly usesDays = computed(
    () =>
      this.kind() === 'times' ||
      this.kind() === 'hours' ||
      (this.kind() === 'interval' && this.windowed()),
  );

  /** The schedule as edited, or why it isn't valid. */
  protected readonly schedule = computed<RunScheduleDto | string>(() => {
    const enabled = this.enabled();
    const days = this.selectedDays();
    if (this.usesDays() && !days.length) return 'Pick at least one day.';
    switch (this.kind()) {
      case 'interval':
        return this.intervalSchedule(enabled, days);
      case 'times': {
        const times = this.times().filter((time) => time);
        if (!times.length) return 'Add at least one time of day.';
        return { enabled, kind: 'times', times, days };
      }
      case 'hours': {
        const minute = Math.trunc(this.minute());
        if (!(minute >= 0 && minute <= 59)) return 'The minute must be between 0 and 59.';
        if (!this.hours().length) return 'Pick at least one hour.';
        return { enabled, kind: 'hours', minute, hours: this.hours(), days };
      }
      case 'cron':
        return { enabled, kind: 'cron', cron: this.cron().trim() };
    }
  });

  constructor() {
    let timer: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      const schedule = this.schedule();
      if (!this.loaded()) return;
      clearTimeout(timer);
      if (typeof schedule === 'string') {
        this.preview.set({ nextRuns: [], error: schedule });
        return;
      }
      timer = setTimeout(() => void this.refreshPreview(schedule), PREVIEW_DELAY_MS);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
  }

  async ngOnInit(): Promise<void> {
    try {
      const schedule = await this.bridge.send('runSchedule.get', { path: this.data.path });
      this.hasSaved.set(!!schedule);
      if (schedule) this.fill(schedule);
      this.loaded.set(true);
    } catch (error) {
      this.error.set(message(error));
    }
  }

  /** An interval as edited, or why it isn't valid. */
  private intervalSchedule(enabled: boolean, days: string[]): RunScheduleDto | string {
    const every = Math.trunc(this.every());
    const everyMinutes = this.unit() === 'hours' ? every * 60 : every;
    if (!(everyMinutes >= 1)) return 'Run at most once a minute.';
    return this.windowed()
      ? { enabled, kind: 'interval', everyMinutes, from: this.from(), to: this.to(), days }
      : { enabled, kind: 'interval', everyMinutes };
  }

  protected toggleDay(day: string): void {
    this.selectedDays.update((days) =>
      days.includes(day)
        ? days.filter((d) => d !== day)
        : ALL_DAYS.filter((d) => d === day || days.includes(d)),
    );
  }

  /** Picks every day, or only Monday to Friday. */
  protected pickDays(which: 'all' | 'weekdays'): void {
    this.selectedDays.set(which === 'all' ? ALL_DAYS : WEEKDAYS);
  }

  protected toggleHour(hour: number): void {
    this.hours.update((hours) =>
      hours.includes(hour)
        ? hours.filter((h) => h !== hour)
        : [...hours, hour].sort((a, b) => a - b),
    );
  }

  protected setTime(index: number, value: string): void {
    this.times.update((times) => times.map((time, i) => (i === index ? value : time)));
  }

  protected addTime(): void {
    this.times.update((times) => [...times, '12:00']);
  }

  protected removeTime(index: number): void {
    this.times.update((times) => times.filter((_, i) => i !== index));
  }

  protected async save(): Promise<void> {
    const schedule = this.schedule();
    if (typeof schedule === 'string') {
      this.error.set(schedule);
      return;
    }
    await this.send(schedule);
  }

  protected remove(): Promise<void> {
    return this.send(null);
  }

  private async refreshPreview(schedule: RunScheduleDto): Promise<void> {
    try {
      const preview = await this.bridge.send('runSchedule.preview', { schedule });
      // A later edit may have asked again since.
      if (this.schedule() === schedule) this.preview.set(preview);
    } catch (error) {
      this.preview.set({ nextRuns: [], error: message(error) });
    }
  }

  private async send(schedule: RunScheduleDto | null): Promise<void> {
    this.saving.set(true);
    this.error.set(null);
    try {
      await this.bridge.send('runSchedule.set', { path: this.data.path, schedule });
      this.ref.close(true);
    } catch (error) {
      this.error.set(message(error));
    } finally {
      this.saving.set(false);
    }
  }

  private fill(schedule: RunScheduleDto): void {
    this.enabled.set(schedule.enabled);
    this.kind.set(schedule.kind);
    if (schedule.days?.length) this.selectedDays.set(schedule.days);
    switch (schedule.kind) {
      case 'interval': {
        const minutes = schedule.everyMinutes ?? 60;
        const hours = minutes % 60 === 0;
        this.unit.set(hours ? 'hours' : 'minutes');
        this.every.set(hours ? minutes / 60 : minutes);
        this.windowed.set(!!schedule.from);
        if (schedule.from) this.from.set(schedule.from);
        if (schedule.to) this.to.set(schedule.to);
        break;
      }
      case 'times':
        this.times.set(schedule.times?.length ? schedule.times : ['09:00']);
        break;
      case 'hours':
        this.minute.set(schedule.minute ?? 0);
        this.hours.set(schedule.hours ?? []);
        break;
      case 'cron':
        this.cron.set(schedule.cron ?? '');
        break;
    }
  }
}

function message(error: unknown): string {
  return error instanceof BridgeError || error instanceof Error ? error.message : String(error);
}
