import { TestBed } from '@angular/core/testing';
import { NotificationStore } from '../../services/notification-store';
import { Notifications } from './notifications';

describe('Notifications', () => {
  it('shows each notice with its link, and dismisses it', () => {
    const fixture = TestBed.createComponent(Notifications);
    const store = TestBed.inject(NotificationStore);
    const run = vi.fn();
    store.push({
      tone: 'error',
      title: 'Smoke failed its thresholds',
      message: '10 requests, 20% errors, p95 300 ms.',
      action: { label: 'View results', run },
    });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Smoke failed its thresholds',
    );
    (
      [...element.querySelectorAll('button')].find((b) =>
        b.textContent?.includes('View results'),
      ) as HTMLElement
    ).click();
    fixture.detectChanges();

    expect(run).toHaveBeenCalled();
    expect(element.textContent?.trim()).toBe('');
  });
});
