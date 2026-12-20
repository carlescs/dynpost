import { comboKeys, formatCombo, matches, SHORTCUTS } from './shortcuts';

describe('shortcuts', () => {
  it('formats key combinations for Windows/Linux and macOS', () => {
    expect(comboKeys({ key: 'Tab', mod: true, shift: true }, false)).toEqual([
      'Ctrl',
      'Shift',
      'Tab',
    ]);
    expect(comboKeys({ key: 'Tab', mod: true, shift: true }, true)).toEqual(['⌘', '⇧', '⇥']);
    expect(comboKeys({ key: 's', mod: true }, false)).toEqual(['Ctrl', 'S']);
    expect(comboKeys({ key: 'PageDown', mod: true }, false)).toEqual(['Ctrl', 'PgDn']);

    expect(formatCombo({ key: 's', mod: true }, false)).toBe('Ctrl+S');
    expect(formatCombo({ key: 'Enter', mod: true }, true)).toBe('⌘↩');
    expect(SHORTCUTS.length).toBeGreaterThan(0);
  });

  it('matches keyboard events against combos', () => {
    const ctrlS = new KeyboardEvent('keydown', { key: 's', ctrlKey: true });
    const altS = new KeyboardEvent('keydown', { key: 's', ctrlKey: true, altKey: true });
    const shiftTab = new KeyboardEvent('keydown', { key: 'Tab', metaKey: true, shiftKey: true });

    expect(matches({ key: 's', mod: true }, ctrlS)).toBe(true);
    expect(matches({ key: 's', mod: true }, altS)).toBe(false);
    expect(matches({ key: 'Tab', mod: true, shift: true }, shiftTab)).toBe(true);
    expect(matches({ key: 'Tab', mod: true }, shiftTab)).toBe(false);
  });
});
