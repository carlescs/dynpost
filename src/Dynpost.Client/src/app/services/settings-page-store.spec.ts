import { TestBed } from '@angular/core/testing';
import { Bridge } from './bridge';
import { GitStore } from './git-store';
import { SettingsPageStore } from './settings-page-store';
import { WorkspaceStore } from './workspace-store';

describe('SettingsPageStore', () => {
  function setup() {
    TestBed.configureTestingModule({
      providers: [{ provide: Bridge, useValue: { isDesktop: true, send: vi.fn(), on: vi.fn() } }],
    });
    const store = TestBed.inject(SettingsPageStore);
    TestBed.tick();
    return store;
  }

  it('opens at the section asked for and closes', () => {
    const store = setup();

    store.show('secrets');
    expect(store.open()).toBe(true);
    expect(store.section()).toBe('secrets');

    store.show();
    expect(store.section()).toBe('secrets');
    store.close();
    expect(store.open()).toBe(false);
  });

  it('makes way for a tab that is opened or selected', () => {
    const store = setup();
    store.show();

    TestBed.inject(WorkspaceStore).shown.update((n) => n + 1);
    TestBed.tick();

    expect(store.open()).toBe(false);
  });

  it('makes way for a diff that is opened, but not for one that is read again', () => {
    const store = setup();
    const git = TestBed.inject(GitStore);
    const diff = (path: string) => ({ path, status: 'modified' }) as never;
    git.diff.set(diff('requests/a.yaml'));
    TestBed.tick();
    store.show();

    git.diff.set(diff('requests/a.yaml'));
    TestBed.tick();
    expect(store.open()).toBe(true);

    git.diff.set(diff('requests/b.yaml'));
    TestBed.tick();
    expect(store.open()).toBe(false);
  });
});
