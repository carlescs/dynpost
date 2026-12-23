import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Bridge, BridgeError } from './bridge';
import {
  BridgeErrorShape,
  ConflictResolution,
  GitBranch,
  GitBranches,
  GitConflict,
  GitFileDiff,
  GitIdentity,
  GitRemote,
  GitSignIn,
  GitStash,
  GitStashes,
  GitStatus,
  GitWorktree,
  MergeOutcome,
  PullOutcome,
  StashApplyOutcome,
} from '../models/messages';
import { EnvironmentStore } from './environment-store';
import { RunStore, isRunPlanDirty } from './run-store';
import { WorkspaceStore } from './workspace-store';
import { Dialogs } from './dialogs';
import { GitSignInPrompt } from './git-sign-in-prompt';

export type GitOperation =
  | 'refresh'
  | 'init'
  | 'commit'
  | 'discard'
  | 'stage'
  | 'pull'
  | 'push'
  | 'fetch'
  | 'identity'
  | 'conflict'
  | 'resolve'
  | 'abort'
  | 'remote'
  | 'branch'
  | 'stash'
  | 'worktree';

export interface GitNotice {
  kind: 'info' | 'warning';
  text: string;
}

/**
 * Git state of the open workspace. All git work happens in the .NET host; this store calls it
 * through the bridge and keeps the latest status, the running operation and its outcome.
 */
@Injectable({ providedIn: 'root' })
export class GitStore {
  private readonly bridge = inject(Bridge);
  private readonly dialogs = inject(Dialogs);
  private readonly workspace = inject(WorkspaceStore);
  private readonly environments = inject(EnvironmentStore);
  private readonly runs = inject(RunStore);
  private readonly signIn = inject(GitSignInPrompt);

  /** Whether git is reachable: the browser dev server has no git backend. */
  readonly available = this.bridge.isDesktop;
  /** The latest status, or `null` before it is loaded or when it could not be read. */
  readonly status = signal<GitStatus | null>(null);
  /** The operation in progress; only one runs at a time. */
  readonly busy = signal<GitOperation | null>(null);
  /** The error of the last operation, until the next one starts or it is dismissed. */
  readonly error = signal<BridgeErrorShape | null>(null);
  /** The operation that failed with {@link error}. */
  readonly failedOperation = signal<GitOperation | null>(null);
  /** The outcome of the last commit, pull or push. */
  readonly notice = signal<GitNotice | null>(null);
  /** The conflicted file being compared in the main area, if any. */
  readonly conflict = signal<GitConflict | null>(null);
  /** The changed file whose differences are shown in the main area, if any. */
  readonly diff = signal<GitFileDiff | null>(null);
  /** The file whose differences are being read, if any. */
  readonly diffLoading = signal<string | null>(null);
  /** Identifies the latest diff read; a stale or abandoned read's answer is ignored. */
  private diffToken = 0;
  /** The repository's remotes; `null` until they are read. */
  readonly remotes = signal<GitRemote[] | null>(null);
  /** Local and remote-tracking branches; `null` until read. */
  readonly branches = signal<GitBranch[] | null>(null);
  /** Stash entries, newest first; `null` until read. */
  readonly stashes = signal<GitStash[] | null>(null);
  /** The repository's worktrees, the main one first; `null` until read. */
  readonly worktrees = signal<GitWorktree[] | null>(null);
  /** The commit identity git uses here; `null` until it is read. */
  readonly identity = signal<GitIdentity | null>(null);

  /** Whether git has no complete name and email to record on commits, so the user must enter them. */
  readonly needsIdentity = computed(() => {
    const identity = this.identity();
    return identity !== null && (!identity.name || !identity.email);
  });

  readonly hasRemotes = computed(() => (this.remotes()?.length ?? 0) > 0);

  /**
   * Open tabs with edits that are not saved to disk yet. Git only sees files, so these are not
   * committed, and a pull doesn't load newer versions into them.
   */
  readonly unsavedCount = computed(
    () =>
      this.workspace.documents().filter((d) => d.dirty).length +
      this.environments.drafts().filter((d) => d.dirty).length +
      this.runs.drafts().filter(isRunPlanDirty).length,
  );

  /** Whether the last status read found that the workspace folder is not inside a git repository. */
  readonly notARepository = computed(
    () => this.status() === null && this.error()?.code === 'git.not_a_repository',
  );

  readonly changeCount = computed(() => this.status()?.changes.length ?? 0);
  /** Changes with something staged: what a commit records (outside a merge). */
  readonly stagedChanges = computed(() => this.status()?.changes.filter((c) => c.staged) ?? []);
  /** Changes with something not staged yet, conflicts included. */
  readonly unstagedChanges = computed(
    () => this.status()?.changes.filter((c) => c.unstaged || !c.staged) ?? [],
  );
  readonly conflicts = computed(
    () => this.status()?.changes.filter((c) => c.status === 'conflicted') ?? [],
  );

  private readonly root = computed(() => this.workspace.workspace()?.root ?? null);

  /** Whether a background status read is in flight. */
  private backgroundRead = false;
  /** Whether a background read was asked for while another read or operation ran. */
  private backgroundQueued = false;

  constructor() {
    if (this.available) {
      // The host reports changes as they happen; coming back to the window also picks up any it
      // couldn't see (a folder it can't watch) and remotes changed with other git tools.
      window.addEventListener('focus', () => {
        if (!this.root()) return;
        void this.refreshInBackground();
        void this.loadRemotes();
      });
    }

    effect(() => {
      const root = this.root();
      untracked(() => {
        this.status.set(null);
        this.error.set(null);
        this.notice.set(null);
        this.conflict.set(null);
        this.closeDiff();
        this.remotes.set(null);
        this.branches.set(null);
        this.stashes.set(null);
        this.worktrees.set(null);
        this.identity.set(null);
        this.backgroundQueued = false;
        if (root && this.available) void this.refresh();
      });
    });

    // Keep the open diff current: close it once the file has no changes (e.g. after a commit),
    // otherwise read it again, since the status is re-read after anything that can change it.
    effect(() => {
      const status = this.status();
      untracked(() => {
        const open = this.diff();
        // A read in flight (the user opening another file) already brings the diff up to date.
        if (!open || this.diffLoading()) return;
        if (status?.changes.some((c) => c.path === open.path)) void this.loadDiff(open.path);
        else this.closeDiff();
      });
    });

    // Making a file local-only or shared again changes what git tracks and .gitignore.
    effect(() => {
      if (this.workspace.sharingChanged() === 0) return;
      untracked(() => {
        if (this.available) void this.refreshInBackground();
      });
    });

    // Opening or selecting a request or environment tab (even the one shown) shows it instead.
    effect(() => {
      this.workspace.shown();
      untracked(() => this.closeDiff());
    });
  }

  async refresh(): Promise<void> {
    await this.run(
      'refresh',
      () => this.bridge.send('git.status'),
      (status) => {
        this.status.set(status);
        void this.loadRemotes();
        this.reloadBranchesIfShown();
        this.reloadStashesIfShown();
        this.reloadWorktreesIfShown();
        void this.loadIdentity();
      },
    );
  }

  /**
   * Reads the status again without showing it as an operation: for changes the user didn't ask the
   * view about (files saved or edited, other git tools). Asked while another operation or read
   * runs, it waits for it and then reads once, so a change made meanwhile is never missed. A read
   * that an operation overtakes is dropped, since the operation brings its own status.
   */
  async refreshInBackground(): Promise<void> {
    const root = this.root();
    if (!root || !this.available) return;
    if (this.busy() || this.backgroundRead) {
      this.backgroundQueued = true;
      return;
    }

    this.backgroundRead = true;
    this.backgroundQueued = false;
    const before = this.status();
    const overtaken = () =>
      this.root() !== root || this.busy() !== null || this.status() !== before;
    try {
      const status = await this.bridge.send('git.status');
      if (overtaken()) return;
      this.status.set(status);
      // A failed read's error is out of date now, but other operations' errors stay.
      if (this.failedOperation() === 'refresh') this.dismissError();
      // Other git tools may have created, deleted or moved branches, or stashed.
      this.reloadBranchesIfShown();
      this.reloadStashesIfShown();
      this.reloadWorktreesIfShown();
    } catch (error) {
      if (overtaken()) return;
      this.reportError('refresh', error);
      this.status.set(null);
    } finally {
      this.backgroundRead = false;
      this.runQueuedRead();
    }
  }

  private runQueuedRead(): void {
    if (this.backgroundQueued && !this.busy() && !this.backgroundRead) {
      void this.refreshInBackground();
    }
  }

  /** Downloads the remotes' latest commits, so the status shows what a pull would bring in. */
  async fetch(): Promise<void> {
    await this.run(
      'fetch',
      () => this.signIn.run((signIn) => this.bridge.send('git.fetch', { signIn })),
      (status) => {
        this.status.set(status);
        let text = 'No new commits on the remote.';
        if (status.upstreamGone) {
          text = `The upstream branch ${status.upstream} was deleted on the remote. Publish to create it again.`;
        } else if (status.behind) {
          text = `${status.behind} new commit${status.behind === 1 ? '' : 's'} to pull.`;
        }
        this.notice.set({ kind: 'info', text });
      },
    );
    // A fetch adds and prunes remote-tracking branches, even one that then fails on a remote.
    this.reloadBranchesIfShown();
  }

  /** Reads the commit identity; failures leave the last one (the status shows git errors). */
  async loadIdentity(): Promise<void> {
    const root = this.root();
    if (!root) return;
    try {
      const identity = await this.bridge.send('git.identity');
      if (this.root() === root) this.identity.set(identity);
    } catch {
      // Not knowing it only hides the identity form; a commit still reports a missing identity.
    }
  }

  /** Sets the name and email recorded on commits. Resolves to whether it succeeded. */
  setIdentity(name: string, email: string, global: boolean): Promise<boolean> {
    return this.run(
      'identity',
      () => this.bridge.send('git.identity.set', { name, email, global }),
      (identity) => {
        this.identity.set(identity);
        this.notice.set({
          kind: 'info',
          text: `Commits will be recorded as ${identity.name} <${identity.email}>.`,
        });
      },
    );
  }

  /** Saves every open tab with unsaved edits, so the files git sees match the editor. */
  async saveAll(): Promise<void> {
    for (const doc of this.workspace.documents().filter((d) => d.dirty)) {
      await this.workspace.save(doc.id);
    }
    for (const draft of this.environments.drafts().filter((d) => d.dirty)) {
      await this.environments.save(draft.key);
    }
    for (const plan of this.runs.drafts().filter(isRunPlanDirty)) {
      await this.runs.save(plan.key);
    }
    await this.refresh();
  }

  /** Turns the workspace folder into a git repository. */
  async init(): Promise<void> {
    await this.run(
      'init',
      () => this.bridge.send('git.init'),
      (status) => {
        this.status.set(status);
        void this.loadRemotes();
        this.notice.set({ kind: 'info', text: 'Initialized a git repository.' });
        // git init may have added a .gitignore.
        void this.workspace.refresh();
      },
    );
  }

  /**
   * Commits `paths`; with none, what is staged, or every change when nothing is. Resolves to
   * whether it succeeded.
   */
  async commit(message: string, paths: string[] = []): Promise<boolean> {
    const ok = await this.run(
      'commit',
      () => this.bridge.send('git.commit', { message, ...(paths.length ? { paths } : {}) }),
      (r) => {
        const completedMerge = this.status()?.merging === true;
        this.status.set(r.status);
        this.notice.set({
          kind: 'info',
          text: `${completedMerge ? 'Merge completed' : 'Committed'} (${r.commitId.slice(0, 7)}).`,
        });
      },
    );
    // Show the identity form, filled with whatever part git already knows.
    if (!ok && this.error()?.code === 'git.identity_unknown') await this.loadIdentity();
    return ok;
  }

  /** Stages `paths` for the next commit, or every change when none are given. */
  stage(paths?: string[]): Promise<boolean> {
    return this.run(
      'stage',
      () => this.bridge.send('git.stage', paths ? { paths } : {}),
      (status) => this.status.set(status),
    );
  }

  /** Takes `paths` out of the next commit, or every staged change when none are given. */
  unstage(paths?: string[]): Promise<boolean> {
    return this.run(
      'stage',
      () => this.bridge.send('git.unstage', paths ? { paths } : {}),
      (status) => this.status.set(status),
    );
  }

  /** Throws away the uncommitted changes of `paths`. Resolves to whether it succeeded. */
  discard(paths: string[]): Promise<boolean> {
    const affectedPaths = new Set(paths);
    for (const change of this.status()?.changes ?? []) {
      if (paths.includes(change.path) && change.originalPath) {
        affectedPaths.add(change.originalPath);
      }
    }
    return this.run(
      'discard',
      () => this.bridge.send('git.discard', { paths }),
      (status) => {
        this.status.set(status);
        this.notice.set({
          kind: 'info',
          text: `Discarded changes in ${paths.length} file${paths.length === 1 ? '' : 's'}.`,
        });
        // Restored or deleted files may be open requests or environments.
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk([...affectedPaths]);
        void this.environments.refresh([...affectedPaths]);
      },
    );
  }

  async pull(): Promise<void> {
    await this.run(
      'pull',
      () => this.signIn.run((signIn) => this.bridge.send('git.pull', { signIn })),
      (r) => {
        this.status.set(r.status);
        this.notice.set(PULL_NOTICES[r.outcome]);
        // A pull can add, change or remove request and environment files.
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk();
        void this.environments.refresh();
      },
    );
    // The pull's fetch prunes remote-tracking branches even when the merge then fails.
    this.reloadBranchesIfShown();
  }

  async push(): Promise<void> {
    // The credentials the user entered for the push, if asked: the remote accepted them even when
    // it refused the push, and the fetch below needs them when no credential helper saved them.
    let signedIn: GitSignIn | null = null;
    const ok = await this.run(
      'push',
      () =>
        this.signIn.run((signIn) => {
          signedIn = signIn;
          return this.bridge.send('git.push', { signIn });
        }),
      (status) => {
        this.status.set(status);
        // Pushing a new branch creates its remote-tracking branch.
        this.reloadBranchesIfShown();
        this.notice.set({ kind: 'info', text: `Pushed to ${status.upstream ?? 'the remote'}.` });
      },
    );
    // The remote has commits this clone hasn't seen: fetch them, so the count of commits to pull
    // is right and the user can pull straight away. The rejection stays on screen.
    if (!ok && this.error()?.code === 'git.push_rejected' && !this.busy()) {
      const root = this.root();
      this.busy.set('fetch');
      try {
        const status = await this.bridge.send('git.fetch', { signIn: signedIn });
        if (this.root() === root) {
          this.status.set(status);
          this.reloadBranchesIfShown();
        }
      } catch {
        // Keep the rejection; a pull fetches anyway.
      } finally {
        this.busy.set(null);
        this.runQueuedRead();
      }
    }
  }

  /** Shows both sides of a conflicted file. */
  async openConflict(path: string): Promise<void> {
    await this.run(
      'conflict',
      () => this.bridge.send('git.conflict', { path }),
      (conflict) => {
        this.closeDiff();
        this.conflict.set(conflict);
      },
    );
  }

  closeConflict(): void {
    this.conflict.set(null);
  }

  /** Shows what changed in a file since the last commit. */
  async openDiff(path: string): Promise<void> {
    this.conflict.set(null);
    await this.loadDiff(path, true);
  }

  closeDiff(): void {
    this.diffToken++;
    this.diff.set(null);
    this.diffLoading.set(null);
  }

  /** Reads a diff without blocking other git operations; only the latest read is shown. */
  private async loadDiff(path: string, report = false): Promise<void> {
    const root = this.root();
    if (!root) return;
    const token = ++this.diffToken;
    const current = () => token === this.diffToken && this.root() === root;
    this.diffLoading.set(path);
    try {
      const diff = await this.bridge.send('git.diff', { path });
      if (current()) this.diff.set(diff);
    } catch (error) {
      // A failed re-read means the file may have just stopped changing; the status closes it then.
      if (current() && report) this.reportError('refresh', error);
    } finally {
      if (current()) this.diffLoading.set(null);
    }
  }

  /** Reads the remotes; failures leave the last list (the status shows git errors). */
  async loadRemotes(): Promise<void> {
    const root = this.root();
    if (!root) return;
    try {
      const remotes = await this.bridge.send('git.remote.list');
      if (this.root() === root) this.remotes.set(remotes);
    } catch {
      if (this.root() === root) this.remotes.set(null);
    }
  }

  /** Adds a remote. Resolves to whether it succeeded. */
  addRemote(name: string, url: string): Promise<boolean> {
    return this.runRemote(
      () => this.bridge.send('git.remote.add', { name, url }),
      `Added the remote ${name.trim()}.`,
    );
  }

  /** Renames a remote and/or changes its URL. Resolves to whether it succeeded. */
  updateRemote(name: string, newName: string, url: string): Promise<boolean> {
    return this.runRemote(
      () => this.bridge.send('git.remote.update', { name, newName, url }),
      `Updated the remote ${newName.trim()}.`,
    );
  }

  /** Removes a remote. Resolves to whether it succeeded. */
  removeRemote(name: string): Promise<boolean> {
    return this.runRemote(
      () => this.bridge.send('git.remote.remove', { name }),
      `Removed the remote ${name}.`,
    );
  }

  private async runRemote(call: () => Promise<GitRemote[]>, text: string): Promise<boolean> {
    const ok = await this.run('remote', call, (remotes) => {
      this.remotes.set(remotes);
      this.notice.set({ kind: 'info', text });
    });
    // Renaming or removing a remote changes the branch's upstream.
    if (ok)
      await this.run(
        'refresh',
        () => this.bridge.send('git.status'),
        (s) => this.status.set(s),
      );
    return ok;
  }

  /** Branches are read once the Branches section is opened, then kept current. */
  private reloadBranchesIfShown(): void {
    if (this.branches() !== null) void this.loadBranches();
  }

  /** Reads the branches; failures leave the last list (the status shows git errors). */
  async loadBranches(): Promise<void> {
    const root = this.root();
    if (!root) return;
    try {
      const result = await this.bridge.send('git.branch.list');
      if (this.root() === root) this.branches.set(result.branches);
    } catch {
      if (this.root() === root) this.branches.set(null);
    }
  }

  /**
   * Checks out another local branch, then reloads the workspace and open tabs from disk. Open
   * tabs with unsaved edits keep them, after the user agrees. Resolves to whether it switched.
   */
  async switchBranch(name: string): Promise<boolean> {
    if (!(await this.confirmUnsavedTabs(`Switch to ${name}?`))) return false;
    return this.runBranch(
      () => this.bridge.send('git.branch.switch', { name }),
      `Switched to ${name}.`,
      true,
    );
  }

  /** Creates a branch at the current commit, optionally switching to it. */
  createBranch(name: string, switchTo: boolean): Promise<boolean> {
    const trimmed = name.trim();
    return this.runBranch(
      () => this.bridge.send('git.branch.create', { name: trimmed, switchTo }),
      switchTo ? `Created and switched to ${trimmed}.` : `Created the branch ${trimmed}.`,
      // Same commit: files don't change, but the status (branch, upstream) does.
      false,
    );
  }

  /** Checks out a remote-tracking branch as a new local branch that tracks it. */
  async checkoutRemoteBranch(branch: GitBranch): Promise<boolean> {
    const local = branch.localName ?? branch.name;
    if (!(await this.confirmUnsavedTabs(`Check out ${branch.name} as ${local}?`))) return false;
    return this.runBranch(
      () => this.bridge.send('git.branch.checkout', { name: branch.name }),
      `Checked out ${branch.name} as ${local}, tracking it.`,
      true,
    );
  }

  /**
   * Deletes a local branch. Without `force`, git keeps a branch whose commits aren't merged
   * anywhere; the error code is then `git.branch_not_merged`.
   */
  deleteBranch(name: string, force = false): Promise<boolean> {
    return this.runBranch(
      () => this.bridge.send('git.branch.delete', { name, force }),
      `Deleted the branch ${name}.`,
      false,
    );
  }

  /** Deletes a branch on its remote (`origin/x`); local branches that tracked it are kept. */
  deleteRemoteBranch(name: string): Promise<boolean> {
    return this.runBranch(
      () =>
        this.signIn.run((signIn) => this.bridge.send('git.branch.deleteRemote', { name, signIn })),
      `Deleted ${name} on the remote.`,
      false,
    );
  }

  /**
   * Merges a local or remote-tracking branch into the current one, then reloads the workspace and
   * open tabs from disk. Conflicts are left for the user to resolve, as after a pull. Resolves to
   * whether the merge ran (including when it stopped on conflicts).
   */
  async mergeBranch(branch: GitBranch): Promise<boolean> {
    const name = branch.name;
    const into = this.status()?.branch;
    const question = `Merge ${name} into ${into ?? 'the current branch'}?`;
    const consequence =
      "The merge won't update them, and saving them afterwards would overwrite the merged versions.";
    if (!(await this.confirmUnsavedTabs(question, consequence))) return false;
    const ok = await this.run(
      'branch',
      () => this.bridge.send('git.branch.merge', { name, remote: !!branch.remote }),
      (result) => {
        this.status.set(result.status);
        this.branches.set(result.branches);
        this.notice.set(
          mergeNotice(
            result.outcome,
            name,
            result.status.branch ?? into,
            result.conflictsOutsideWorkspace ?? [],
          ),
        );
        // A merge can add, change or remove request and environment files.
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk();
        void this.environments.refresh();
      },
    );
    // A merge commit needs an identity: show the form, filled with whatever git already knows.
    if (!ok && this.error()?.code === 'git.identity_unknown') await this.loadIdentity();
    return ok;
  }

  private async runBranch(
    call: () => Promise<GitBranches>,
    text: string,
    reload: boolean,
  ): Promise<boolean> {
    return this.run('branch', call, (result) => {
      this.status.set(result.status);
      this.branches.set(result.branches);
      this.notice.set({ kind: 'info', text });
      if (reload) {
        // Another branch can add, change or remove request and environment files.
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk();
        void this.environments.refresh();
      }
    });
  }

  /** Stashes are read once the Stashes section is opened, then kept current. */
  private reloadStashesIfShown(): void {
    if (this.stashes() !== null) void this.loadStashes();
  }

  /** Reads the stash list; failures leave the last list (the status shows git errors). */
  async loadStashes(): Promise<void> {
    const root = this.root();
    if (!root) return;
    try {
      const result = await this.bridge.send('git.stash.list');
      if (this.root() === root) this.stashes.set(result.stashes);
    } catch {
      if (this.root() === root) this.stashes.set(null);
    }
  }

  /**
   * Sets every uncommitted change in the workspace aside, new files included, then reloads the
   * workspace and open tabs from disk. Resolves to whether it stashed.
   */
  async stash(message = ''): Promise<boolean> {
    if (!(await this.confirmUnsavedTabs('Stash your changes?', UNSAVED_NOT_STASHED))) return false;
    return this.pushStash(message);
  }

  /**
   * Stashes the changes, then switches branch: for a switch refused over uncommitted changes.
   * Resolves to whether it switched.
   */
  async stashAndSwitch(name: string): Promise<boolean> {
    const question = `Stash your changes and switch to ${name}?`;
    if (!(await this.confirmUnsavedTabs(question, UNSAVED_NOT_STASHED))) return false;
    if (!(await this.pushStash(''))) return false;
    return this.runBranch(
      () => this.bridge.send('git.branch.switch', { name }),
      `Stashed your changes and switched to ${name}. Apply or pop the stash to bring them back.`,
      true,
    );
  }

  private pushStash(message: string): Promise<boolean> {
    const trimmed = message.trim();
    return this.runStash(
      () => this.bridge.send('git.stash.push', trimmed ? { message: trimmed } : {}),
      'Stashed your changes. The workspace is back to the last commit.',
      true,
    );
  }

  /**
   * Brings a stash entry's changes back, and with `pop` drops the entry unless it conflicted, then
   * reloads the workspace and open tabs from disk. Conflicts are left for the user to resolve.
   * Resolves to whether it ran (including when it stopped on conflicts).
   */
  async applyStash(stash: GitStash, pop: boolean): Promise<boolean> {
    const question = `${pop ? 'Pop' : 'Apply'} the stash "${stash.message}"?`;
    const consequence =
      "Applying it won't update them, and saving them afterwards would overwrite its changes.";
    if (!(await this.confirmUnsavedTabs(question, consequence))) return false;
    return this.run(
      'stash',
      () => this.bridge.send('git.stash.apply', { id: stash.id, pop }),
      (result) => {
        this.status.set(result.status);
        this.stashes.set(result.stashes);
        this.notice.set(
          stashNotice(result.outcome, stash.message, pop, result.conflictsOutsideWorkspace ?? []),
        );
        this.reloadWorkspaceFiles();
      },
    );
  }

  /** Deletes a stash entry; its changes are lost. */
  dropStash(stash: GitStash): Promise<boolean> {
    return this.runStash(
      () => this.bridge.send('git.stash.drop', { id: stash.id }),
      `Dropped the stash "${stash.message}".`,
      false,
    );
  }

  private runStash(
    call: () => Promise<GitStashes>,
    text: string,
    reload: boolean,
  ): Promise<boolean> {
    return this.run('stash', call, (result) => {
      this.status.set(result.status);
      this.stashes.set(result.stashes);
      this.notice.set({ kind: 'info', text });
      if (reload) this.reloadWorkspaceFiles();
    });
  }

  /** Worktrees are read once the Worktrees section is opened, then kept current. */
  private reloadWorktreesIfShown(): void {
    if (this.worktrees() !== null) void this.loadWorktrees();
  }

  /** Reads the worktrees; failures leave the last list (the status shows git errors). */
  async loadWorktrees(): Promise<void> {
    const root = this.root();
    if (!root) return;
    try {
      const worktrees = await this.bridge.send('git.worktree.list');
      if (this.root() === root) this.worktrees.set(worktrees);
    } catch {
      if (this.root() === root) this.worktrees.set(null);
    }
  }

  /** Asks for the folder a new worktree goes in; `null` when cancelled or failed. */
  async pickWorktreeFolder(): Promise<string | null> {
    try {
      return await this.bridge.send('git.worktree.pickFolder');
    } catch (error) {
      this.reportError('worktree', error);
      return null;
    }
  }

  /**
   * Checks out a branch (or a new one, at the current commit) in a new worktree folder. The host
   * copies the workspace's secrets, `.env` file and client certificates to it. Resolves to the new
   * worktree, or `null` when it failed.
   */
  async addWorktree(
    parentFolder: string,
    name: string,
    branch: string,
    createBranch: boolean,
  ): Promise<GitWorktree | null> {
    let created: GitWorktree | null = null;
    await this.run(
      'worktree',
      () =>
        this.bridge.send('git.worktree.add', {
          parentFolder,
          name: name.trim(),
          branch: branch.trim(),
          createBranch,
        }),
      (result) => {
        created = result.worktree;
        this.worktrees.set(result.worktrees);
        this.notice.set(
          result.warning
            ? { kind: 'warning', text: result.warning }
            : {
                kind: 'info',
                text:
                  `Created a worktree for ${result.worktree.branch} at ${result.worktree.path}, ` +
                  'with your secrets, .env file and client certificates.',
              },
        );
        // A new branch shows up in the Branches section.
        this.reloadBranchesIfShown();
      },
    );
    return created;
  }

  /**
   * Removes a worktree and its folder; its branch is kept. Without `force`, git keeps a worktree
   * with changes or new files; the error code is then `git.worktree_has_changes`.
   */
  removeWorktree(worktree: GitWorktree, force = false): Promise<boolean> {
    return this.run(
      'worktree',
      () => this.bridge.send('git.worktree.remove', { path: worktree.path, force }),
      (worktrees) => {
        this.worktrees.set(worktrees);
        this.notice.set({
          kind: 'info',
          text: worktree.prunable
            ? `Forgot the worktree at ${worktree.path}.`
            : `Removed the worktree at ${worktree.path}.`,
        });
      },
    );
  }

  /** Opens a worktree's workspace folder in place of this one (asking about unsaved tabs first). */
  openWorktree(worktree: GitWorktree): Promise<void> {
    return this.workspace.openRecent(worktree.workspaceFolder);
  }

  /** After git changed the workspace files: they can be requests, environments or run plans. */
  private reloadWorkspaceFiles(): void {
    void this.workspace.refresh();
    void this.workspace.reloadFromDisk();
    void this.environments.refresh();
  }

  /** Asks before a checkout when open tabs have unsaved edits, which git can't see. */
  private confirmUnsavedTabs(
    question: string,
    consequence = 'They stay in their tabs, and saving them later writes them to the new branch.',
  ): Promise<boolean> {
    const unsaved = this.unsavedCount();
    if (!unsaved) return Promise.resolve(true);
    return this.dialogs.confirm(
      `${question} ${unsaved} open tab${unsaved === 1 ? ' has' : 's have'} unsaved changes. ` +
        consequence,
      { title: 'Unsaved changes', confirmLabel: 'Continue' },
    );
  }

  /** Resolves one conflicted file the way the user chose. */
  async resolve(path: string, resolution: ConflictResolution): Promise<void> {
    await this.run(
      'resolve',
      () => this.bridge.send('git.resolve', { path, resolution }),
      (status) => {
        this.status.set(status);
        if (this.conflict()?.path === path) this.conflict.set(null);
        const remaining = status.changes.filter((c) => c.status === 'conflicted').length;
        this.notice.set({
          kind: 'info',
          text: remaining
            ? `Resolved ${path}. ${remaining} conflicted file(s) left.`
            : 'All conflicts are resolved. Commit to complete the merge.',
        });
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk([path]);
        void this.environments.refresh();
      },
    );
  }

  /** Abandons the merge and restores the branch to how it was before the pull. */
  async abortMerge(): Promise<void> {
    await this.run(
      'abort',
      () => this.bridge.send('git.abortMerge'),
      (status) => {
        this.status.set(status);
        this.conflict.set(null);
        this.notice.set({ kind: 'info', text: 'The merge was aborted.' });
        void this.workspace.refresh();
        void this.workspace.reloadFromDisk();
        void this.environments.refresh();
      },
    );
  }

  dismissError(): void {
    this.error.set(null);
    this.failedOperation.set(null);
  }

  private reportError(operation: GitOperation, error: unknown): void {
    this.failedOperation.set(operation);
    this.error.set(
      error instanceof BridgeError
        ? { code: error.code, message: error.message }
        : { code: 'internal_error', message: String(error) },
    );
  }

  private async run<T>(
    operation: GitOperation,
    call: () => Promise<T>,
    onSuccess: (result: T) => void,
  ): Promise<boolean> {
    const root = this.root();
    if (!root || this.busy()) return false;

    this.busy.set(operation);
    this.error.set(null);
    this.failedOperation.set(null);
    if (operation !== 'refresh') this.notice.set(null);

    try {
      const result = await call();
      // Ignore the answer if the user switched workspaces in the meantime.
      if (this.root() !== root) return false;
      onSuccess(result);
      return true;
    } catch (error) {
      if (this.root() !== root) return false;
      this.reportError(operation, error);
      if (operation === 'refresh') this.status.set(null);
      return false;
    } finally {
      this.busy.set(null);
      this.runQueuedRead();
    }
  }
}

function mergeNotice(
  outcome: MergeOutcome,
  name: string,
  into: string | null | undefined,
  outside: string[],
): GitNotice {
  const target = into ?? 'the current branch';
  switch (outcome) {
    case 'upToDate':
      return { kind: 'info', text: `${target} already contains everything in ${name}.` };
    case 'merged':
      return { kind: 'info', text: `Merged ${name} into ${target}.` };
    case 'conflicted':
      return {
        kind: 'warning',
        text:
          `Merging ${name} stopped on conflicts. Open each conflicted file below to resolve it.` +
          (outside.length
            ? ` These conflicted files are outside the workspace folder; resolve them with your ` +
              `own git tools (or abort the merge): ${outside.join(', ')}.`
            : ''),
      };
  }
}

function stashNotice(
  outcome: StashApplyOutcome,
  message: string,
  pop: boolean,
  outside: string[],
): GitNotice {
  if (outcome === 'applied') {
    return {
      kind: 'info',
      text: pop
        ? `Popped the stash "${message}": its changes are back, and it was dropped.`
        : `Applied the stash "${message}". It stays in the list; drop it when you no longer need it.`,
    };
  }
  return {
    kind: 'warning',
    text:
      `The stash "${message}" conflicts with the current files. Open each conflicted file below ` +
      `to resolve it. The stash was kept${pop ? '; drop it once you are done' : ''}.` +
      (outside.length
        ? ` These conflicted files are outside the workspace folder; resolve them with your own ` +
          `git tools: ${outside.join(', ')}.`
        : ''),
  };
}

const UNSAVED_NOT_STASHED =
  "Their edits aren't stashed: they stay in their tabs, and saving them writes them to disk again.";

const PULL_NOTICES: Record<PullOutcome, GitNotice> = {
  upToDate: { kind: 'info', text: 'Already up to date.' },
  updated: { kind: 'info', text: 'Pulled the latest changes.' },
  conflicted: {
    kind: 'warning',
    text: 'The pull stopped on merge conflicts. Open each conflicted file below to resolve it.',
  },
};
