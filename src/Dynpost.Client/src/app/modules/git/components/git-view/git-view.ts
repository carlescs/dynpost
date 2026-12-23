import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  faArrowDown,
  faArrowUp,
  faBan,
  faCheck,
  faCircleExclamation,
  faCloudArrowDown,
  faFloppyDisk,
  faUser,
  faChevronDown,
  faChevronRight,
  faCodeBranch,
  faFolder,
  faFolderOpen,
  faListUl,
  faMinus,
  faPlus,
  faRotateLeft,
  faSitemap,
  faRotate,
  faSpinner,
  faTriangleExclamation,
  faXmark,
} from '@fortawesome/free-solid-svg-icons';
import { GitChange } from '../../../../models/messages';
import { STATUS_BADGES, fileName, folderOf } from '../../models/git-format';
import { GitHistoryStore } from '../../../../services/git-history-store';
import { GitOperation, GitStore } from '../../../../services/git-store';
import { WorkspaceStore } from '../../../../services/workspace-store';
import { GitHistoryList } from '../git-history-list/git-history-list';
import { GitRemotes } from '../git-remotes/git-remotes';
import { GitBranches } from '../git-branches/git-branches';
import { GitStashes } from '../git-stashes/git-stashes';
import { GitWorktrees } from '../git-worktrees/git-worktrees';
import { Dialogs } from '../../../../services/dialogs';
import { openCloneDialog } from '../../../../components/clone-dialog/open-clone-dialog';

@Component({
  selector: 'app-git-view',
  imports: [FaIconComponent, GitHistoryList, GitRemotes, GitBranches, GitStashes, GitWorktrees],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  templateUrl: './git-view.html',
})
export class GitView {
  protected readonly git = inject(GitStore);
  private readonly dialogs = inject(Dialogs);
  protected readonly workspace = inject(WorkspaceStore);
  private readonly history = inject(GitHistoryStore);
  protected readonly badges = STATUS_BADGES;
  protected readonly message = signal('');
  /** Whether the list shows the working tree's changes or the commit history. */
  protected readonly tab = signal<'changes' | 'history'>('changes');
  /** Whether changes are listed flat, with their folder, or grouped under folders. */
  protected readonly viewMode = signal<'list' | 'tree'>('list');
  /** Tree folders the user collapsed, by path. */
  protected readonly collapsed = signal(new Set<string>());
  protected readonly fileName = fileName;
  protected readonly folder = folderOf;

  protected showHistory(): void {
    this.tab.set('history');
    if (this.history.commits() === null) void this.history.load();
  }

  protected tabClass(tab: 'changes' | 'history'): string {
    return this.tab() === tab
      ? 'border-sky-600 text-slate-800'
      : 'border-transparent text-slate-500 hover:text-slate-800';
  }

  constructor() {
    // Prefill the identity form with whatever part of the identity git already knows.
    effect(() => {
      const identity = this.git.identity();
      untracked(() => {
        if (identity?.name && !this.identityName()) this.identityName.set(identity.name);
        if (identity?.email && !this.identityEmail()) this.identityEmail.set(identity.email);
      });
    });
    // Offer git's merge commit message once a merge starts, unless the user typed one already.
    effect(() => {
      const mergeMessage = this.git.status()?.mergeMessage;
      if (mergeMessage && !untracked(this.message).trim()) this.message.set(mergeMessage);
    });
  }

  protected async abortMerge(): Promise<void> {
    if (
      await this.dialogs.confirm(
        'Your branch goes back to how it was before the merge, and any conflict resolutions so far are lost.',
        { title: 'Abort the merge?', confirmLabel: 'Abort merge', danger: true },
      )
    ) {
      void this.git.abortMerge();
    }
  }
  protected readonly canCommit = computed(
    () =>
      this.git.busy() === null &&
      this.message().trim().length > 0 &&
      this.git.changeCount() > 0 &&
      this.git.conflicts().length === 0,
  );

  /** What the commit button commits: the staged changes, or every change when none are. */
  protected readonly commitLabel = computed(() => {
    const status = this.git.status();
    if (status?.merging) return 'Commit merge';
    const staged = this.git.stagedChanges().length;
    return staged ? `Commit staged (${staged})` : 'Commit all';
  });

  /**
   * The lists of changes: staged and not yet staged, or a single list during a merge, whose
   * commit records every change.
   */
  protected readonly sections = computed<ChangeSection[]>(() => {
    const status = this.git.status();
    if (!status) return [];
    const collapsed = this.collapsed();
    const section = (id: SectionId, title: string, changes: GitChange[]): ChangeSection => ({
      id,
      title,
      changes,
      rows: this.viewMode() === 'list' ? listRows(id, changes) : buildTree(id, changes, collapsed),
    });
    if (status.merging) return [section('merge', 'Merge changes', status.changes)];
    const staged = this.git.stagedChanges();
    const sections = [section('unstaged', 'Changes', this.git.unstagedChanges())];
    return staged.length ? [section('staged', 'Staged changes', staged), ...sections] : sections;
  });

  /** Whether staging a change is possible: not during a merge, and not for a conflicted file. */
  protected canStage(change: GitChange): boolean {
    return !this.git.status()?.merging && change.status !== 'conflicted';
  }

  /** The paths in a section that can be staged, unstaged or discarded. */
  protected stageablePaths(section: ChangeSection): string[] {
    return section.changes.filter((c) => this.canStage(c)).map((c) => c.path);
  }

  protected toggleStage(section: ChangeSection, paths?: string[]): void {
    if (this.git.busy() !== null) return;
    if (section.id === 'staged') void this.git.unstage(paths);
    else void this.git.stage(paths);
  }

  protected readonly faChevronDown = faChevronDown;
  protected readonly faChevronRight = faChevronRight;
  protected readonly faFolder = faFolder;
  protected readonly faListUl = faListUl;
  protected readonly faMinus = faMinus;
  protected readonly faPlus = faPlus;
  protected readonly faRotateLeft = faRotateLeft;
  protected readonly faSitemap = faSitemap;
  protected readonly faCodeBranch = faCodeBranch;
  protected readonly faArrowDown = faArrowDown;
  protected readonly faArrowUp = faArrowUp;
  protected readonly faBan = faBan;
  protected readonly faCheck = faCheck;
  protected readonly faRotate = faRotate;
  protected readonly faSpinner = faSpinner;
  protected readonly faFolderOpen = faFolderOpen;
  protected readonly faXmark = faXmark;
  protected readonly faCircleExclamation = faCircleExclamation;
  protected readonly faTriangleExclamation = faTriangleExclamation;
  protected readonly faCloudArrowDown = faCloudArrowDown;
  protected readonly faFloppyDisk = faFloppyDisk;
  protected readonly faUser = faUser;

  /** The identity form's fields, prefilled with any part git already knows. */
  protected readonly identityName = signal('');
  protected readonly identityEmail = signal('');
  protected readonly identityGlobal = signal(true);

  /** A branch without an upstream can pull once a remote is set: from its namesake there. */
  protected readonly canPull = computed(() => {
    const status = this.git.status();
    if (!status?.branch || status.upstreamGone) return false;
    return !!status.upstream || this.git.hasRemotes();
  });

  protected readonly pullTitle = computed(() => {
    const status = this.git.status();
    if (!status?.branch) return 'No branch is checked out';
    if (status.upstreamGone) return `${status.upstream} was deleted on the remote`;
    if (status.upstream) return 'Pull from ' + status.upstream;
    return this.git.hasRemotes()
      ? `Pull ${status.branch} from the remote`
      : 'Add a remote to pull from';
  });

  protected readonly pushTitle = computed(() => {
    const status = this.git.status();
    if (!status?.branch) return 'No branch is checked out';
    if (status.unborn) return 'Commit your changes before publishing the branch';
    if (status.upstreamGone) return 'Publish the branch again';
    return status.upstream ? 'Push to ' + status.upstream : 'Publish the branch';
  });

  protected async saveIdentity(): Promise<void> {
    await this.git.setIdentity(this.identityName(), this.identityEmail(), this.identityGlobal());
  }

  /** Pulls, after a warning when unsaved tabs could later overwrite what the pull brings in. */
  protected async pull(): Promise<void> {
    const unsaved = this.git.unsavedCount();
    if (
      unsaved &&
      !(await this.dialogs.confirm(
        `${unsaved} open tab(s) have unsaved changes. The pull won't update them, and saving them afterwards would overwrite the pulled versions.`,
        { title: 'Pull anyway?', confirmLabel: 'Pull' },
      ))
    ) {
      return;
    }
    void this.git.pull();
  }

  protected async commit(): Promise<void> {
    if (!this.canCommit()) return;
    if (await this.git.commit(this.message())) this.message.set('');
  }

  protected async discard(paths: string[]): Promise<void> {
    const conflicted = new Set(this.git.conflicts().map((c) => c.path));
    const targets = paths.filter((p) => !conflicted.has(p));
    if (!targets.length || this.git.busy() !== null) return;
    const what =
      targets.length === 1
        ? `your changes to ${targets[0]}`
        : `your changes to ${targets.length} files`;
    const keepsStaged = this.git
      .stagedChanges()
      .some((c) => c.unstaged && targets.includes(c.path));
    const ok = await this.dialogs.confirm(
      `Discard ${what}? This cannot be undone.` + (keepsStaged ? ' What is staged is kept.' : ''),
      {
        title: 'Discard changes?',
        confirmLabel: 'Discard',
        danger: true,
      },
    );
    if (!ok) return;
    await this.git.discard(targets);
  }

  protected toggleFolder(key: string): void {
    this.collapsed.update((set) => {
      const next = new Set(set);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });
  }

  protected busyIcon(operation: GitOperation, icon: typeof faCheck): typeof faCheck {
    return this.git.busy() === operation ? faSpinner : icon;
  }

  protected spin(operation: GitOperation): 'spin' | undefined {
    return this.git.busy() === operation ? 'spin' : undefined;
  }

  protected describe(change: GitChange): string {
    return change.originalPath ? `${change.originalPath} → ${change.path}` : change.path;
  }

  protected cloneRepository(): void {
    void openCloneDialog(this.dialogs);
  }
}

type SectionId = 'staged' | 'unstaged' | 'merge';

/** One list of changes in the view, with its rows. */
interface ChangeSection {
  id: SectionId;
  title: string;
  changes: GitChange[];
  rows: ChangeRow[];
}

/** A line of the changes list: a file, or (in the tree view) a folder heading. */
interface ChangeRow {
  key: string;
  depth: number;
  name: string;
  change?: GitChange;
}

function listRows(section: SectionId, changes: GitChange[]): ChangeRow[] {
  return changes.map((change) => ({
    key: `${section}:file:${change.status}:${change.path}`,
    depth: 0,
    name: '',
    change,
  }));
}

/**
 * Groups changes under their folders, folders first, skipping the contents of collapsed ones.
 * Folder keys start with the section, so each list's folders collapse on their own.
 */
function buildTree(section: SectionId, changes: GitChange[], collapsed: Set<string>): ChangeRow[] {
  interface Node {
    folders: Map<string, Node>;
    files: GitChange[];
  }
  const root: Node = { folders: new Map(), files: [] };
  for (const change of changes) {
    const parts = change.path.split('/');
    let node = root;
    for (const part of parts.slice(0, -1)) {
      let next = node.folders.get(part);
      if (!next) {
        next = { folders: new Map(), files: [] };
        node.folders.set(part, next);
      }
      node = next;
    }
    node.files.push(change);
  }

  const rows: ChangeRow[] = [];
  const walk = (node: Node, prefix: string, depth: number): void => {
    for (const [name, child] of [...node.folders].sort(([a], [b]) => a.localeCompare(b))) {
      const path = prefix + name;
      const key = `${section}:folder:${path}`;
      rows.push({ key, depth, name });
      if (!collapsed.has(key)) walk(child, path + '/', depth + 1);
    }
    for (const change of [...node.files].sort((a, b) =>
      fileName(a.path).localeCompare(fileName(b.path)),
    )) {
      rows.push({
        key: `${section}:file:${change.status}:${change.path}`,
        depth,
        name: fileName(change.path),
        change,
      });
    }
  };
  walk(root, '', 0);
  return rows;
}
