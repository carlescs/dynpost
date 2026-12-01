import { TestBed } from '@angular/core/testing';
import { MAX_NOTICES, NOTICE_MS, NotificationStore } from './notification-store';

describe('NotificationStore', () => {
  afterEach(() => vi.useRealTimers());

  it('replaces the notice with the same key and keeps the newest few', () => {
    const store = TestBed.inject(NotificationStore);

    store.push({ key: 'a', tone: 'info', title: 'A started', message: '' });
    store.push({ key: 'a', tone: 'success', title: 'A passed', message: '' });
    for (let i = 0; i < MAX_NOTICES; i++)
      store.push({ tone: 'info', title: `Other ${i}`, message: '' });

    expect(store.notices().map((n) => n.title)).toEqual(
      Array.from({ length: MAX_NOTICES }, (_, i) => `Other ${i}`),
    );
    store.notices.set([]);
    store.push({ key: 'a', tone: 'info', title: 'A started', message: '' });
    store.push({ key: 'a', tone: 'success', title: 'A passed', message: '' });
    expect(store.notices().map((n) => n.title)).toEqual(['A passed']);
  });

  it('dismisses notices after a while, except errors', () => {
    vi.useFakeTimers();
    const store = TestBed.inject(NotificationStore);

    store.push({ tone: 'success', title: 'Passed', message: '' });
    store.push({ tone: 'error', title: 'Failed', message: '' });
    vi.advanceTimersByTime(NOTICE_MS);

    expect(store.notices().map((n) => n.title)).toEqual(['Failed']);
  });

  it('follows a link and dismisses its notice', () => {
    const store = TestBed.inject(NotificationStore);
    const run = vi.fn();
    const id = store.push({
      tone: 'success',
      title: 'Passed',
      message: '',
      action: { label: 'View results', run },
    });

    store.follow(store.notices().find((n) => n.id === id)!);

    expect(run).toHaveBeenCalled();
    expect(store.notices()).toEqual([]);
  });
});
