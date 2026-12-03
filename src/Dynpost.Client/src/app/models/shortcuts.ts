/** What a keyboard shortcut does; `Shortcuts.run` carries each one out. */
export type ShortcutAction =
  | 'save'
  | 'send'
  | 'newRequest'
  | 'openFolder'
  | 'close'
  | 'nextTab'
  | 'previousTab'
  | 'toggleSidebar'
  | 'quickOpen'
  | 'search'
  | 'explorer'
  | 'environments'
  | 'runs'
  | 'git'
  | 'settings'
  | 'help'
  | 'quit';

/** A key combination. `mod` is Ctrl, or Cmd on macOS (either is accepted everywhere). */
export interface KeyCombo {
  key: string;
  mod?: boolean;
  shift?: boolean;
}

export interface Shortcut {
  action: ShortcutAction;
  label: string;
  keys: KeyCombo[];
  /** Only offered by the desktop app (the browser preview can't, e.g., quit). */
  desktopOnly?: boolean;
}

/** Every shortcut, in the order the shortcuts dialog lists them. */
export const SHORTCUTS: readonly Shortcut[] = [
  { action: 'send', label: 'Send the request', keys: [{ key: 'Enter', mod: true }] },
  { action: 'save', label: 'Save', keys: [{ key: 's', mod: true }] },
  { action: 'newRequest', label: 'New request', keys: [{ key: 'n', mod: true }] },
  { action: 'openFolder', label: 'Open a workspace folder', keys: [{ key: 'o', mod: true }] },
  {
    action: 'close',
    label: 'Close the tab, or the open settings, diff or commit',
    keys: [
      { key: 'w', mod: true },
      { key: 'F4', mod: true },
    ],
  },
  {
    action: 'nextTab',
    label: 'Next tab',
    keys: [
      { key: 'Tab', mod: true },
      { key: 'PageDown', mod: true },
    ],
  },
  {
    action: 'previousTab',
    label: 'Previous tab',
    keys: [
      { key: 'Tab', mod: true, shift: true },
      { key: 'PageUp', mod: true },
    ],
  },
  { action: 'toggleSidebar', label: 'Show or hide the sidebar', keys: [{ key: 'b', mod: true }] },
  { action: 'quickOpen', label: 'Open a request by name', keys: [{ key: 'p', mod: true }] },
  {
    action: 'search',
    label: 'Search the workspace',
    keys: [{ key: 'f', mod: true, shift: true }],
  },
  { action: 'explorer', label: 'Explorer', keys: [{ key: '1', mod: true }] },
  { action: 'environments', label: 'Environments', keys: [{ key: '2', mod: true }] },
  { action: 'runs', label: 'Load runs', keys: [{ key: '3', mod: true }] },
  { action: 'git', label: 'Source control', keys: [{ key: '4', mod: true }] },
  { action: 'settings', label: 'Settings', keys: [{ key: ',', mod: true }] },
  { action: 'help', label: 'Keyboard shortcuts', keys: [{ key: 'F1' }] },
  { action: 'quit', label: 'Quit Dynpost', keys: [{ key: 'q', mod: true }], desktopOnly: true },
];

/** Whether the app runs on macOS, where shortcuts are shown with ⌘ instead of Ctrl. */
export const IS_MAC =
  typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.userAgent);

/** How a key is labelled on Windows and Linux, when its `KeyboardEvent.key` name is too long. */
const KEY_NAMES: Readonly<Record<string, string>> = {
  PageDown: 'PgDn',
  PageUp: 'PgUp',
  Delete: 'Del',
  Escape: 'Esc',
  ArrowUp: '↑',
  ArrowDown: '↓',
  ArrowLeft: '←',
  ArrowRight: '→',
};

/** How a key is labelled on macOS, whose keyboards print symbols on these keys. */
const MAC_KEY_NAMES: Readonly<Record<string, string>> = {
  ...KEY_NAMES,
  Enter: '↩',
  Tab: '⇥',
  Delete: '⌦',
  Backspace: '⌫',
  Escape: '⎋',
};

/**
 * The keys of a combination, one label per key, as printed on the keyboard: e.g.
 * `['Ctrl', 'Shift', 'Tab']` (`['⌘', '⇧', '⇥']` on macOS).
 */
export function comboKeys(combo: KeyCombo, mac = IS_MAC): string[] {
  const names = mac ? MAC_KEY_NAMES : KEY_NAMES;
  const key = names[combo.key] ?? (combo.key.length === 1 ? combo.key.toUpperCase() : combo.key);
  const keys: string[] = [];
  if (combo.mod) keys.push(mac ? '⌘' : 'Ctrl');
  if (combo.shift) keys.push(mac ? '⇧' : 'Shift');
  keys.push(key);
  return keys;
}

/** A combination as plain text, e.g. `Ctrl+Shift+Tab` (`⌘⇧⇥` on macOS), for titles. */
export function formatCombo(combo: KeyCombo, mac = IS_MAC): string {
  return comboKeys(combo, mac).join(mac ? '' : '+');
}

/** Whether `event` presses `combo`. */
export function matches(combo: KeyCombo, event: KeyboardEvent): boolean {
  const mod = event.ctrlKey || event.metaKey;
  return (
    !event.altKey &&
    mod === !!combo.mod &&
    event.shiftKey === !!combo.shift &&
    event.key.toLowerCase() === combo.key.toLowerCase()
  );
}
