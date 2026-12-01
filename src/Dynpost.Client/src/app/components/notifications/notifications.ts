import { Component, inject } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  faCircleCheck,
  faCircleExclamation,
  faCircleInfo,
  faXmark,
} from '@fortawesome/free-solid-svg-icons';
import { NoticeTone, NotificationStore } from '../../services/notification-store';

/** The notifications of `NotificationStore`, stacked in the bottom right corner of the window. */
@Component({
  selector: 'app-notifications',
  imports: [FaIconComponent],
  templateUrl: './notifications.html',
})
export class Notifications {
  protected readonly store = inject(NotificationStore);
  protected readonly faXmark = faXmark;

  protected readonly icons = {
    info: faCircleInfo,
    success: faCircleCheck,
    error: faCircleExclamation,
  } satisfies Record<NoticeTone, unknown>;

  protected readonly colors: Record<NoticeTone, string> = {
    info: 'text-sky-600',
    success: 'text-emerald-600',
    error: 'text-rose-600',
  };
}
