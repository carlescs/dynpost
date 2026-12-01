import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import { faXmark } from '@fortawesome/free-solid-svg-icons';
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

/**
 * Edits when a run plan runs on its own, in the background: every so many minutes or hours, or at
 * a time of day on some days of the week. Opened with `Dialogs.open`; closes with `true` when the
 * schedule was saved or removed.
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
  protected readonly faXmark = faXmark;

  protected readonly loaded = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  /** The schedule saved for the plan, or `null` when it has none. */
  protected readonly saved = signal<RunScheduleDto | null>(null);

  protected readonly enabled = signal(true);
  protected readonly kind = signal<'interval' | 'weekly'>('interval');
  protected readonly every = signal(1);
  protected readonly unit = signal<'minutes' | 'hours'>('hours');
  protected readonly at = signal('09:00');
  protected readonly selectedDays = signal<string[]>(['mon', 'tue', 'wed', 'thu', 'fri']);

  /** The schedule as edited, or why it isn't valid. */
  protected readonly schedule = computed<RunScheduleDto | string>(() => {
    if (this.kind() === 'interval') {
      const every = Math.trunc(this.every());
      const minutes = this.unit() === 'hours' ? every * 60 : every;
      if (!(minutes >= 1)) return 'Run at most once a minute.';
      if (minutes > 31 * 24 * 60) return 'Run at least once every 31 days.';
      return { enabled: this.enabled(), kind: 'interval', everyMinutes: minutes };
    }
    if (!/^\d{2}:\d{2}$/.test(this.at())) return 'Pick a time of day.';
    if (!this.selectedDays().length) return 'Pick at least one day.';
    return { enabled: this.enabled(), kind: 'weekly', at: this.at(), days: this.selectedDays() };
  });

  async ngOnInit(): Promise<void> {
    try {
      const schedule = await this.bridge.send('runSchedule.get', { path: this.data.path });
      this.saved.set(schedule);
      if (schedule) this.fill(schedule);
      this.loaded.set(true);
    } catch (error) {
      this.error.set(message(error));
    }
  }

  protected toggleDay(day: string): void {
    this.selectedDays.update((days) =>
      days.includes(day)
        ? days.filter((d) => d !== day)
        : WEEK_DAYS.map((d) => d.id).filter((d) => d === day || days.includes(d)),
    );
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
    if (schedule.kind === 'interval') {
      const minutes = schedule.everyMinutes ?? 60;
      const hours = minutes % 60 === 0;
      this.unit.set(hours ? 'hours' : 'minutes');
      this.every.set(hours ? minutes / 60 : minutes);
    } else {
      this.at.set(schedule.at ?? '09:00');
      this.selectedDays.set(schedule.days ?? []);
    }
  }
}

function message(error: unknown): string {
  return error instanceof BridgeError || error instanceof Error ? error.message : String(error);
}
