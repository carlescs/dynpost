import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Bridge, BridgeError } from './bridge';
import {
  CapturedValueDto,
  CookieDto,
  EnvironmentSummaryDto,
  EnvironmentVariableDto,
  environmentPath,
} from '../models/messages';
import { VariableInfo, VariableLookup } from '../models/variables';
import { WorkspaceStore } from './workspace-store';
import { CHANGED_ON_DISK, DISCARD, Dialogs, changedOnDisk } from './dialogs';
import { DiskSnapshots, touches } from '../models/disk-changes';

/** An environment open in an editor tab. */
export interface EnvironmentDraft {
  /** The environment's file name; `null` for a new environment that has not been saved yet. */
  id: string | null;
  /** The draft's tab key (see `WorkspaceStore.tabs`); unlike `id`, never changes. */
  key: string;
  name: string;
  variables: EnvironmentVariableDto[];
  /** Whether requests sent with it keep cookies between them. */
  cookieJar: boolean;
  /** The color it is marked with (see `models/environment-colors.ts`), or `null`. */
  color: string | null;
  dirty: boolean;
  saving: boolean;
  /** Incremented on every edit, so a save can tell whether the draft changed meanwhile. */
  revision: number;
}

/** The draft id of the workspace-global variables (never an environment's file name). */
export const GLOBALS_ID = ':globals';

/** Whether a draft edits the workspace-global variables rather than an environment. */
export function isGlobals(draft: Pick<EnvironmentDraft, 'id'>): boolean {
  return draft.id === GLOBALS_ID;
}

/**
 * The open workspace's environments: the list, the selected one (whose variables requests are
 * sent with) and the environments open in editor tabs, next to the request tabs. Files are read
 * and written by the .NET host.
 */
@Injectable({ providedIn: 'root' })
export class EnvironmentStore {
  private readonly bridge = inject(Bridge);
  private readonly dialogs = inject(Dialogs);
  private readonly workspace = inject(WorkspaceStore);

  readonly environments = signal<EnvironmentSummaryDto[]>([]);
  readonly activeId = signal<string | null>(null);
  readonly active = computed(
    () => this.environments().find((e) => e.id === this.activeId()) ?? null,
  );
  /** The selected environment's variables, for highlighting and hovers in the editors. */
  readonly variables = signal<VariableLookup>(new Map());
  /** The environments open in editor tabs. */
  readonly drafts = signal<EnvironmentDraft[]>([]);
  /** The environment in the active tab, if an environment tab is active. */
  readonly draft = computed(
    () => this.drafts().find((d) => d.key === this.workspace.activeTab()) ?? null,
  );

  private readonly root = computed(() => this.workspace.workspace()?.root ?? null);
  private loadCount = 0;
  /** The environment files of the open drafts as last read or written, to tell real changes apart. */
  private readonly onDisk = new DiskSnapshots();

  constructor() {
    effect(() => {
      const root = this.root();
      untracked(() => {
        this.environments.set([]);
        this.activeId.set(null);
        this.variables.set(new Map());
        this.workspace.removeTabs(this.drafts().map((d) => d.key));
        this.drafts.set([]);
        this.onDisk.clear();
        if (root) void this.refresh();
      });
    });
    // Sending a request that captured values changes the selected environment's variables.
    effect(() => {
      if (this.workspace.capturesStored() === 0) return;
      untracked(() => void this.loadVariables(++this.loadCount));
    });
  }

  /** Re-reads the list, selected variables, and clean open drafts from disk. */
  async refresh(paths?: string[]): Promise<void> {
    const root = this.root();
    if (!root) return;
    const load = ++this.loadCount;
    try {
      const list = await this.bridge.send('environment.list');
      if (load !== this.loadCount || this.root() !== root) return;
      this.environments.set(list.environments);
      this.activeId.set(list.active);
      await this.reloadDrafts(list.environments, paths, load, root);
      await this.loadVariables(load);
    } catch (error) {
      this.report(error);
    }
  }

  /** Keeps an environment on this computer only, or shares it through git again. */
  async toggleLocalOnly(env: EnvironmentSummaryDto): Promise<void> {
    if (await this.workspace.setLocalOnly(environmentPath(env.id), env.name, !env.localOnly))
      await this.refresh();
  }

  /** Selects the environment requests are sent with, or none. */
  async select(id: string | null): Promise<void> {
    if (id === this.activeId()) return;
    try {
      await this.bridge.send('environment.select', { id });
      this.activeId.set(id);
      await this.loadVariables(++this.loadCount);
    } catch (error) {
      this.report(error);
      await this.refresh();
    }
  }

  /** Opens an environment in a tab, or shows its tab if it is already open. */
  async edit(id: string): Promise<void> {
    if (this.showOpen(id)) return;
    const root = this.root();
    try {
      const environment = await this.bridge.send('environment.load', { id });
      // Another click may have opened it while loading, or another folder been opened.
      if (this.showOpen(id) || this.root() !== root) return;
      const key = this.workspace.newTabKey();
      this.onDisk.remember(key, onDiskContent(environment));
      this.drafts.update((drafts) => [
        ...drafts,
        {
          ...environment,
          cookieJar: !!environment.cookieJar,
          color: environment.color ?? null,
          id,
          key,
          dirty: false,
          saving: false,
          revision: 0,
        },
      ]);
      this.workspace.openTab(key);
    } catch (error) {
      this.report(error);
    }
  }

  /** Opens the workspace-global variables in a tab, or shows their tab if it is already open. */
  async editGlobals(): Promise<void> {
    if (this.showOpen(GLOBALS_ID)) return;
    const root = this.root();
    try {
      const globals = await this.bridge.send('globals.load');
      if (this.showOpen(GLOBALS_ID) || this.root() !== root) return;
      const key = this.workspace.newTabKey();
      this.drafts.update((drafts) => [
        ...drafts,
        {
          id: GLOBALS_ID,
          key,
          name: 'Globals',
          variables: globals.variables,
          cookieJar: false,
          color: null,
          dirty: false,
          saving: false,
          revision: 0,
        },
      ]);
      this.workspace.openTab(key);
    } catch (error) {
      this.report(error);
    }
  }

  /** Opens a new, unsaved environment in a tab. */
  create(): void {
    const key = this.workspace.newTabKey();
    this.drafts.update((drafts) => [
      ...drafts,
      {
        id: null,
        key,
        name: 'New environment',
        variables: [],
        cookieJar: false,
        color: null,
        dirty: true,
        saving: false,
        revision: 0,
      },
    ]);
    this.workspace.openTab(key);
  }

  update(
    key: string,
    patch: Partial<Pick<EnvironmentDraft, 'name' | 'variables' | 'cookieJar' | 'color'>>,
  ): void {
    this.patchDraft(key, (d) => ({ ...d, ...patch, dirty: true, revision: d.revision + 1 }));
  }

  /** Writes a draft to its file (or creates the file); a new environment is selected if none is. */
  async save(key: string): Promise<void> {
    const draft = this.drafts().find((d) => d.key === key);
    if (!draft || draft.saving) return;
    this.patchDraft(key, (d) => ({ ...d, saving: true }));
    if (isGlobals(draft)) {
      await this.saveGlobals(draft);
      return;
    }
    try {
      const environment = {
        name: draft.name,
        variables: draft.variables,
        cookieJar: draft.cookieJar,
        color: draft.color,
      };
      const saved = draft.id
        ? await this.bridge.send('environment.save', { id: draft.id, environment })
        : await this.bridge.send('environment.create', { environment });
      this.onDisk.remember(key, onDiskContent(saved.environment));

      this.patchDraft(key, (d) => {
        const base = { ...d, id: saved.id, saving: false };
        // Keep edits typed while the save was in flight; they still need saving.
        return d.revision === draft.revision
          ? {
              ...base,
              ...saved.environment,
              cookieJar: !!saved.environment.cookieJar,
              color: saved.environment.color ?? null,
              dirty: false,
            }
          : base;
      });
      this.workspace.dismissError();
      if (!draft.id && !this.activeId()) {
        await this.select(saved.id);
      }
      await this.refresh();
    } catch (error) {
      this.patchDraft(key, (d) => ({ ...d, saving: false }));
      this.report(error);
    }
  }

  private async saveGlobals(draft: EnvironmentDraft): Promise<void> {
    try {
      const saved = await this.bridge.send('globals.save', {
        globals: { variables: draft.variables },
      });
      this.patchDraft(draft.key, (d) =>
        d.revision === draft.revision
          ? { ...d, variables: saved.variables, saving: false, dirty: false }
          : { ...d, saving: false },
      );
      this.workspace.dismissError();
      await this.loadVariables(++this.loadCount);
    } catch (error) {
      this.patchDraft(draft.key, (d) => ({ ...d, saving: false }));
      this.report(error);
    }
  }

  /**
   * Copies an environment, as saved on disk, into a new "… copy" environment with the same secret
   * values and client certificates, and opens the copy in a tab.
   */
  async clone(id: string): Promise<void> {
    try {
      const saved = await this.bridge.send('environment.clone', { id });
      this.workspace.dismissError();
      await this.refresh();
      await this.edit(saved.id);
    } catch (error) {
      this.report(error);
    }
  }

  /** Deletes a draft's environment, after asking the user, and closes its tab. */
  async deleteDraft(key: string): Promise<void> {
    const draft = this.drafts().find((d) => d.key === key);
    if (!draft) return;
    if (!draft.id) {
      this.remove(key);
      return;
    }
    if (
      !(await this.dialogs.confirm(
        `Delete the environment "${draft.name}" and the secret values and cookies stored for it?`,
        { title: 'Delete environment?', confirmLabel: 'Delete', danger: true },
      ))
    ) {
      return;
    }
    try {
      await this.bridge.send('environment.delete', { id: draft.id });
      this.remove(key);
      await this.refresh();
    } catch (error) {
      this.report(error);
    }
  }

  /** The cookies kept for an environment; `null` when they can't be read (the error is reported). */
  async cookies(id: string): Promise<CookieDto[] | null> {
    try {
      return await this.bridge.send('cookie.list', { environment: id });
    } catch (error) {
      this.report(error);
      return null;
    }
  }

  /** Deletes one cookie from an environment's jar; returns the cookies left, or `null` on failure. */
  async deleteCookie(id: string, cookie: CookieDto): Promise<CookieDto[] | null> {
    try {
      return await this.bridge.send('cookie.delete', {
        environment: id,
        name: cookie.name,
        domain: cookie.domain,
        path: cookie.path,
      });
    } catch (error) {
      this.report(error);
      return null;
    }
  }

  /** Deletes every cookie kept for an environment; returns whether it worked. */
  async clearCookies(id: string): Promise<boolean> {
    try {
      await this.bridge.send('cookie.clear', { environment: id });
      return true;
    } catch (error) {
      this.report(error);
      return false;
    }
  }

  /** The values requests captured for an environment, or `null` when they can't be read. */
  async capturedValues(id: string): Promise<CapturedValueDto[] | null> {
    try {
      return await this.bridge.send('capture.list', { environment: id });
    } catch (error) {
      this.report(error);
      return null;
    }
  }

  /**
   * Forgets one captured value of an environment, or all of them without `name`; returns what is
   * left, or `null` on failure.
   */
  async clearCaptured(id: string, name?: string): Promise<CapturedValueDto[] | null> {
    try {
      const left = await this.bridge.send('capture.clear', { environment: id, name });
      if (id === this.activeId()) await this.loadVariables(++this.loadCount);
      return left;
    } catch (error) {
      this.report(error);
      return null;
    }
  }

  /** Closes a draft's tab, after asking (unless `ask` is false) if it has unsaved changes. */
  async close(key: string, ask = true): Promise<void> {
    const draft = this.drafts().find((d) => d.key === key);
    if (!draft) return;
    if (
      ask &&
      draft.dirty &&
      !(await this.dialogs.confirm(
        `Discard unsaved changes to the environment "${draft.name || 'Untitled'}"?`,
        DISCARD,
      ))
    ) {
      return;
    }
    this.remove(key);
  }

  /** Shows the tab of the environment `id` if it is open; returns whether it was. */
  private showOpen(id: string): boolean {
    const open = this.drafts().find((d) => d.id === id);
    if (open) this.workspace.activateTab(open.key);
    return !!open;
  }

  private remove(key: string): void {
    this.onDisk.forget(key);
    this.drafts.update((drafts) => drafts.filter((d) => d.key !== key));
    this.workspace.removeTabs([key]);
  }

  private patchDraft(key: string, change: (draft: EnvironmentDraft) => EnvironmentDraft): void {
    this.drafts.update((drafts) => drafts.map((d) => (d.key === key ? change(d) : d)));
  }

  private async reloadDrafts(
    environments: EnvironmentSummaryDto[],
    paths: string[] | undefined,
    load: number,
    root: string,
  ): Promise<void> {
    const available = new Set(environments.map((environment) => environment.id));
    const isStale = () => load !== this.loadCount || this.root() !== root;
    const globals = this.drafts().find(
      (draft) => isGlobals(draft) && !draft.dirty && touches(paths, 'dynpost.yaml'),
    );
    if (globals) await this.reloadGlobals(globals.key, isStale);
    if (isStale()) return;
    const targets = this.drafts().filter(
      (draft) => draft.id && !isGlobals(draft) && touches(paths, environmentPath(draft.id)),
    );
    for (const { key, id } of targets) {
      if (isStale()) return;
      if (available.has(id!)) await this.reloadDraft(key, id!, isStale);
      else this.detachDraft(key, id!);
    }
  }

  private async reloadGlobals(key: string, isStale: () => boolean): Promise<void> {
    try {
      const { variables } = await this.bridge.send('globals.load');
      if (isStale()) return;
      this.patchDraft(key, (current) =>
        current.dirty ? current : { ...current, variables, revision: current.revision + 1 },
      );
    } catch {
      // Keep the open globals if dynpost.yaml can't currently be read.
    }
  }

  /** The file of an open environment is gone: closes it, or keeps its unsaved edits as a new one. */
  private detachDraft(key: string, id: string): void {
    const current = this.drafts().find((candidate) => candidate.key === key);
    if (current?.id !== id) return;
    if (current.dirty) {
      this.onDisk.forget(key);
      this.patchDraft(key, (candidate) => ({ ...candidate, id: null }));
    } else {
      this.remove(key);
    }
  }

  /** Re-reads an open environment, asking first when it has unsaved edits. */
  private async reloadDraft(key: string, id: string, isStale: () => boolean): Promise<void> {
    try {
      const environment = await this.bridge.send('environment.load', { id });
      if (isStale()) return;
      const content = onDiskContent(environment);
      const current = this.drafts().find((candidate) => candidate.key === key);
      // Unchanged (such as after the app's own save): leave the draft alone.
      if (current?.id !== id || !this.onDisk.differs(key, content)) return;
      const accepted = await this.onDisk.accept(key, content, current.dirty, () => {
        this.workspace.activateTab(key);
        return this.dialogs.confirm(
          changedOnDisk(`The environment "${current.name}"`),
          CHANGED_ON_DISK,
        );
      });
      if (!accepted) return;
      this.patchDraft(key, (candidate) =>
        candidate.id === id
          ? {
              ...candidate,
              ...environment,
              cookieJar: !!environment.cookieJar,
              color: environment.color ?? null,
              dirty: false,
              revision: candidate.revision + 1,
            }
          : candidate,
      );
    } catch {
      // Keep an open draft if its file exists but cannot currently be read.
    }
  }

  private async loadVariables(load: number): Promise<void> {
    const id = this.activeId();
    // The workspace globals apply below the environment's variables.
    const globals = await this.globalVariables();
    const own = id ? await this.environmentVariables(id) : [];
    if (load === this.loadCount) this.variables.set(new Map([...globals, ...own]));
  }

  private async globalVariables(): Promise<[string, VariableInfo][]> {
    try {
      const { variables } = await this.bridge.send('globals.load');
      return usable(variables).map((v) => [
        v.name,
        { value: v.value, secret: v.secret, global: true },
      ]);
    } catch {
      // Unreadable globals are reported when sending.
      return [];
    }
  }

  /** An environment's variables, with the values captured from responses over its own. */
  private async environmentVariables(id: string): Promise<[string, VariableInfo][]> {
    let variables: EnvironmentVariableDto[];
    try {
      ({ variables } = await this.bridge.send('environment.load', { id }));
    } catch {
      // An unreadable environment defines nothing; sending explains why.
      return [];
    }
    const own = usable(variables).map((v): [string, VariableInfo] => [
      v.name,
      { value: v.value, secret: v.secret },
    ]);
    const secret = new Set(variables.filter((v) => v.secret).map((v) => v.name));
    try {
      // Captured values take precedence, as when sending.
      const captured = await this.bridge.send('capture.list', { environment: id });
      return [
        ...own,
        ...captured.map((c): [string, VariableInfo] => [
          c.name,
          { value: c.value, secret: secret.has(c.name), captured: true },
        ]),
      ];
    } catch {
      // Unreadable captured values are reported when sending.
      return own;
    }
  }

  private report(error: unknown): void {
    this.workspace.error.set(
      error instanceof BridgeError || error instanceof Error ? error.message : String(error),
    );
  }
}

/** The variables that have a value here: a secret without one isn't defined on this computer. */
function usable(variables: EnvironmentVariableDto[]): EnvironmentVariableDto[] {
  return variables.filter((v) => !v.secret || v.value);
}

/** What an environment draft shows of its file, to compare what was read or written. */
function onDiskContent(environment: {
  name: string;
  variables: EnvironmentVariableDto[];
  cookieJar?: boolean | null;
  color?: string | null;
}): unknown {
  return {
    name: environment.name,
    variables: environment.variables,
    cookieJar: !!environment.cookieJar,
    color: environment.color ?? null,
  };
}
