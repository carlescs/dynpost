import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { CompareStore } from './compare-store';
import { GitHistoryStore } from './git-history-store';
import { GitStore } from './git-store';
import { WorkspaceStore } from './workspace-store';

/** The sections of the settings page, in the order its navigation lists them. */
export type SettingsSection = 'general' | 'history' | 'secrets' | 'mcp';

/**
 * The settings page, shown in the main area instead of the editor tabs until it is closed, a tab
 * is opened, or another screen (a git diff, conflict or commit, a comparison) is opened.
 */
@Injectable({ providedIn: 'root' })
export class SettingsPageStore {
  private readonly workspace = inject(WorkspaceStore);
  private readonly git = inject(GitStore);
  private readonly history = inject(GitHistoryStore);
  private readonly compare = inject(CompareStore);

  /** Whether the settings page is shown. */
  readonly open = signal(false);
  /** The section the page shows. */
  readonly section = signal<SettingsSection>('general');

  /**
   * Which other screen covering the editor tabs is shown (a conflict, commit, diff or comparison),
   * as a string so that re-reading the same one in the background doesn't count as opening it.
   */
  private readonly otherScreen = computed(() =>
    [
      this.git.conflict()?.path ?? '',
      this.history.reviewing() ? 'commit' : '',
      this.git.diff()?.path ?? '',
      this.compare.open() ? 'compare' : '',
    ].join('|'),
  );

  constructor() {
    // Opening or selecting a tab (even the one shown) shows it instead.
    effect(() => {
      this.workspace.shown();
      untracked(() => this.close());
    });
    // So does opening one of the other screens; closing one leaves the page as it is.
    effect(() => {
      if (this.otherScreen() !== '|||') untracked(() => this.close());
    });
  }

  /** Shows the settings page, at `section` if given. */
  show(section?: SettingsSection): void {
    if (section) this.section.set(section);
    this.open.set(true);
  }

  close(): void {
    this.open.set(false);
  }
}
