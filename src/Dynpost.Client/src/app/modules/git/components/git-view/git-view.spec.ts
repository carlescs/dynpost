import { TestBed } from '@angular/core/testing';
import { Mock } from 'vitest';
import { GitChange, GitStatus, WorkspaceDto } from '../../../../models/messages';
import { Bridge } from '../../../../services/bridge';
import { Dialogs } from '../../../../services/dialogs';
import { GitStore } from '../../../../services/git-store';
import { WorkspaceStore } from '../../../../services/workspace-store';
import { answer, BridgeHandlers } from '../../../../testing/bridge-handlers';
import { GitView } from './git-view';

const workspace = { name: 'api', root: '/home/me/api', nodes: [] } as unknown as WorkspaceDto;

const change = (path: string, patch: Partial<GitChange> = {}): GitChange => ({
  path,
  status: 'modified',
  staged: false,
  unstaged: true,
  ...patch,
});

const status = (patch: Partial<GitStatus> = {}): GitStatus => ({
  branch: 'main',
  upstream: 'origin/main',
  ahead: 0,
  behind: 0,
  merging: false,
  changes: [],
  ...patch,
});

describe('GitView', () => {
  let send: Mock;
  let handlers: BridgeHandlers;
  let element: HTMLElement;

  async function render(current: GitStatus): Promise<void> {
    handlers = {
      'git.status': () => current,
      'git.remote.list': () => [],
      'git.identity': () => ({ name: 'Ada', email: 'ada@example.com' }),
      'workspace.tree': () => workspace,
    };
    send = vi.fn(async (type: string, payload: unknown) => answer(handlers, type, payload));
    TestBed.configureTestingModule({
      providers: [
        { provide: Bridge, useValue: { isDesktop: true, send, on: vi.fn() } },
        { provide: Dialogs, useValue: { confirm: vi.fn().mockResolvedValue(true) } },
      ],
    });
    TestBed.inject(WorkspaceStore).workspace.set({ name: 'api', root: '/home/me/api' } as never);
    const git = TestBed.inject(GitStore);
    const fixture = TestBed.createComponent(GitView);
    element = fixture.nativeElement;
    await vi.waitFor(() => expect(git.status()).not.toBeNull());
    await fixture.whenStable();
  }

  const section = (title: string) =>
    element.querySelector<HTMLElement>(`section[aria-label="${title}"]`);
  const button = (label: string) =>
    element.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
  const buttonText = (text: string) =>
    [...element.querySelectorAll('button')].find((b) => b.textContent?.includes(text));

  it('lists staged changes apart from the others and commits what is staged', async () => {
    await render(
      status({
        changes: [
          change('a.yaml', { staged: true, unstaged: false }),
          change('b.yaml', { staged: true, unstaged: true }),
          change('c.yaml', { status: 'untracked' }),
        ],
      }),
    );

    expect(section('Staged changes')?.textContent).toContain('a.yaml');
    expect(section('Staged changes')?.textContent).toContain('b.yaml');
    expect(section('Changes')?.textContent).toContain('b.yaml');
    expect(section('Changes')?.textContent).toContain('c.yaml');
    expect(section('Changes')?.textContent).not.toContain('a.yaml');
    expect(buttonText('Commit staged (2)')).toBeTruthy();
  });

  it('offers to commit everything when nothing is staged', async () => {
    await render(status({ changes: [change('a.yaml')] }));

    expect(section('Staged changes')).toBeNull();
    expect(buttonText('Commit all')).toBeTruthy();
  });

  it('stages and unstages one file or all of them', async () => {
    await render(
      status({ changes: [change('a.yaml', { staged: true, unstaged: false }), change('b.yaml')] }),
    );
    handlers['git.stage'] = () => status();
    handlers['git.unstage'] = () => status();

    button('Stage b.yaml').click();
    await vi.waitFor(() => expect(send).toHaveBeenCalledWith('git.stage', { paths: ['b.yaml'] }));

    TestBed.inject(GitStore).status.set(
      status({ changes: [change('a.yaml', { staged: true, unstaged: false })] }),
    );
    TestBed.tick();
    button('Unstage all changes').click();
    await vi.waitFor(() => expect(send).toHaveBeenCalledWith('git.unstage', {}));
  });

  it('lists a merge as one list without staging', async () => {
    await render(
      status({
        merging: true,
        changes: [change('a.yaml', { staged: true, unstaged: false }), change('b.yaml')],
      }),
    );

    expect(section('Merge changes')?.textContent).toContain('a.yaml');
    expect(section('Staged changes')).toBeNull();
    expect(element.querySelector('button[aria-label^="Stage"]')).toBeNull();
    expect(buttonText('Commit merge')).toBeTruthy();
  });

  it('hides the files of a collapsed folder in the tree view', async () => {
    await render(status({ changes: [change('requests/a.yaml')] }));
    button('View as tree').click();
    TestBed.tick();
    expect(section('Changes')?.textContent).toContain('a.yaml');

    buttonText('requests')!.click();
    TestBed.tick();

    expect(section('Changes')?.textContent).not.toContain('a.yaml');
  });
});
