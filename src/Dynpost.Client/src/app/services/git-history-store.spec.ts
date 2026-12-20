import { TestBed } from '@angular/core/testing';
import { Mock } from 'vitest';
import { GitCommitDetails, GitCommitInfo, GitStatus, WorkspaceDto } from '../models/messages';
import { Bridge, BridgeError } from './bridge';
import { GitHistoryStore, HISTORY_PAGE_SIZE } from './git-history-store';
import { GitStore } from './git-store';
import { WorkspaceStore } from './workspace-store';

const workspace = { name: 'api', root: '/home/me/api', nodes: [] } as unknown as WorkspaceDto;

const commit = (id: string): GitCommitInfo => ({
  id,
  parents: [],
  authorName: 'Ada',
  authorEmail: 'ada@test',
  date: '2026-12-20T00:00:00Z',
  subject: `Commit ${id}`,
});

describe('GitHistoryStore', () => {
  let send: Mock;
  let store: GitHistoryStore;

  beforeEach(async () => {
    send = vi.fn(async (type: string, payload?: unknown) => {
      switch (type) {
        case 'workspace.openLast':
          return workspace;
        case 'workspace.recent':
          return [];
        case 'git.status':
          return {
            branch: 'main',
            ahead: 0,
            behind: 0,
            merging: false,
            changes: [],
          } satisfies GitStatus;
        case 'git.log': {
          const { skip } = payload as { skip: number; limit: number };
          return skip === 0
            ? { commits: [commit('c2'), commit('c1')], hasMore: true }
            : { commits: [commit('c0')], hasMore: false };
        }
        case 'git.show':
          return {
            commit: commit('c2'),
            body: 'Details',
            files: [{ path: 'requests/a.yaml', status: 'modified', staged: false, unstaged: true }],
          } satisfies GitCommitDetails;
        case 'git.commitFile':
          return {
            commitId: 'c2',
            change: { path: 'requests/a.yaml', status: 'modified', staged: false, unstaged: true },
            binary: false,
            before: 'old',
            after: 'new',
            isRequest: false,
          };
        default:
          return null;
      }
    });

    TestBed.configureTestingModule({
      providers: [{ provide: Bridge, useValue: { isDesktop: true, send } }],
    });
    store = TestBed.inject(GitHistoryStore);
    await TestBed.inject(WorkspaceStore).restore();
    await TestBed.inject(GitStore).refresh();
    TestBed.tick();
  });

  it('loads commits and paginates with loadMore', async () => {
    await store.load();
    expect(send).toHaveBeenCalledWith('git.log', { skip: 0, limit: HISTORY_PAGE_SIZE });
    expect(store.commits()?.map((c) => c.id)).toEqual(['c2', 'c1']);
    expect(store.hasMore()).toBe(true);

    await store.loadMore();
    expect(send).toHaveBeenCalledWith('git.log', { skip: 2, limit: HISTORY_PAGE_SIZE });
    expect(store.commits()?.map((c) => c.id)).toEqual(['c2', 'c1', 'c0']);
    expect(store.hasMore()).toBe(false);

    // No-op when hasMore is false
    await store.loadMore();
    expect(store.commits()?.length).toBe(3);
  });

  it('opens a commit, loads its first file, and closes cleanly', async () => {
    await store.open('c2');

    expect(store.reviewing()).toBe(true);
    expect(store.commit()?.commit.id).toBe('c2');
    expect(store.file()?.change.path).toBe('requests/a.yaml');

    store.close();
    expect(store.reviewing()).toBe(false);
    expect(store.commit()).toBeNull();
    expect(store.file()).toBeNull();
  });

  it('records BridgeError when git.log or git.show fails', async () => {
    send.mockImplementation(async (type: string) => {
      if (type === 'git.log') throw new BridgeError('git_failed', 'Log failed');
      if (type === 'git.show') throw new BridgeError('not_found', 'Missing commit');
      return null;
    });

    await store.load();
    expect(store.error()).toEqual({ code: 'git_failed', message: 'Log failed' });

    await store.open('bad');
    expect(store.reviewError()).toEqual({ code: 'not_found', message: 'Missing commit' });
    expect(store.opening()).toBeNull();
  });
});
