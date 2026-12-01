import { Injectable, signal } from '@angular/core';

/** How a notification looks: neutral news, a success or a failure. */
export type NoticeTone = 'info' | 'success' | 'error';

/** A notification shown in the corner of the window until it is dismissed or times out. */
export interface Notice {
  id: number;
  /** Notices with the same key replace each other (a run's start, then its outcome). */
  key?: string;
  tone: NoticeTone;
  title: string;
  message: string;
  /** A link in the notice, such as "View results"; following it dismisses the notice. */
  action?: { label: string; run: () => void };
}

/** How long a notice stays, unless it is an error, which stays until dismissed. */
export const NOTICE_MS = 15_000;
/** The most notices shown at once; older ones make room. */
export const MAX_NOTICES = 4;

/**
 * The notifications shown in the corner of the window (`components/notifications`), such as
 * those of scheduled load runs.
 */
@Injectable({ providedIn: 'root' })
export class NotificationStore {
  readonly notices = signal<Notice[]>([]);
  private nextId = 1;

  /** Shows a notice, replacing the one with the same key; returns its id. */
  push(notice: Omit<Notice, 'id'>): number {
    const id = this.nextId++;
    const kept = this.notices().filter((n) => !notice.key || n.key !== notice.key);
    this.notices.set([...kept, { ...notice, id }].slice(-MAX_NOTICES));
    if (notice.tone !== 'error') setTimeout(() => this.dismiss(id), NOTICE_MS);
    return id;
  }

  dismiss(id: number): void {
    this.notices.update((notices) => notices.filter((n) => n.id !== id));
  }

  /** Follows a notice's link and dismisses it. */
  follow(notice: Notice): void {
    this.dismiss(notice.id);
    notice.action?.run();
  }
}
