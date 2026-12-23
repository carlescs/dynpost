/**
 * A JSONPath subset for filtering JSON response bodies in the viewer: `$`, `.name`, `['name']`,
 * `[0]` (negative counts from the end), `[*]` and `.*`, `[0,2]`, slices `[1:3]`, recursive
 * descent `..name` / `..*`, and filters `[?(@.price < 10)]` comparing a child (or `@`) with a
 * number, string, `true`, `false` or `null` (`==`, `!=`, `<`, `<=`, `>`, `>=`), or `[?(@.name)]`
 * for children that have it.
 */

export type JsonValue =
  null | boolean | number | string | JsonValue[] | { [key: string]: JsonValue };

export type JsonPathResult = { ok: true; matches: JsonValue[] } | { ok: false; error: string };

type Segment =
  | { kind: 'child'; names: (string | number)[]; recursive: boolean }
  | { kind: 'wildcard'; recursive: boolean }
  | { kind: 'slice'; start: number | null; end: number | null; step: number; recursive: boolean }
  | { kind: 'filter'; filter: Filter; recursive: boolean };

interface Filter {
  path: (string | number)[];
  op: '==' | '!=' | '<' | '<=' | '>' | '>=' | 'exists';
  value?: JsonValue;
}

/** Runs `path` on `value`; the matches are in document order. */
export function queryJsonPath(value: JsonValue, path: string): JsonPathResult {
  let segments: Segment[];
  try {
    segments = parse(path.trim());
  } catch (error) {
    return { ok: false, error: error instanceof Error ? error.message : String(error) };
  }
  let nodes: JsonValue[] = [value];
  for (const segment of segments) {
    const next: JsonValue[] = [];
    for (const node of nodes) {
      for (const target of segment.recursive ? descendants(node) : [node])
        apply(segment, target, next);
    }
    nodes = next;
  }
  return { ok: true, matches: nodes };
}

/** Pretty JSON of what `path` matches: the value itself for a single match on a definite path, else an array. */
export function filterJson(
  text: string,
  path: string,
): { text: string; count: number } | { error: string } {
  let value: JsonValue;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: 'The body is not valid JSON.' };
  }
  const result = queryJsonPath(value, path);
  if (!result.ok) return { error: result.error };
  const definite = isDefinite(path);
  const shown = definite && result.matches.length === 1 ? result.matches[0] : result.matches;
  return { text: JSON.stringify(shown, null, 2) ?? '', count: result.matches.length };
}

function isDefinite(path: string): boolean {
  return !/\*|\.\.|\[\?|:|,/.test(path);
}

function descendants(node: JsonValue): JsonValue[] {
  const all: JsonValue[] = [node];
  const visit = (value: JsonValue) => {
    if (value === null || typeof value !== 'object') return;
    for (const child of Array.isArray(value) ? value : Object.values(value)) {
      all.push(child);
      visit(child);
    }
  };
  visit(node);
  return all;
}

function apply(segment: Segment, node: JsonValue, out: JsonValue[]): void {
  if (node === null || typeof node !== 'object') return;
  switch (segment.kind) {
    case 'child':
      for (const name of segment.names) {
        const child = childOf(node, name);
        if (child !== undefined) out.push(child);
      }
      break;
    case 'wildcard':
      out.push(...Object.values(node));
      break;
    case 'slice':
      if (Array.isArray(node)) out.push(...slice(node, segment));
      break;
    case 'filter':
      out.push(...Object.values(node).filter((child) => matches(segment.filter, child)));
      break;
  }
}

/** The child `name` selects: an index of an array (negative from the end) or a key of an object. */
function childOf(
  node: JsonValue[] | { [key: string]: JsonValue },
  name: string | number,
): JsonValue | undefined {
  if (Array.isArray(node)) return typeof name === 'number' ? node.at(name) : undefined;
  return typeof name === 'string' && Object.hasOwn(node, name) ? node[name] : undefined;
}

function slice(
  node: JsonValue[],
  { start, end, step }: Extract<Segment, { kind: 'slice' }>,
): JsonValue[] {
  return node.slice(start ?? 0, end ?? node.length).filter((_, i) => i % step === 0);
}

function matches(filter: Filter, node: JsonValue): boolean {
  const value = valueAt(node, filter.path);
  if (value === undefined) return false;
  if (filter.op === 'exists') return true;
  const other = filter.value;
  if (filter.op === '==') return value === other;
  if (filter.op === '!=') return value !== other;
  if (typeof value === 'number' && typeof other === 'number') {
    return inOrder(filter.op, value, other);
  }
  return typeof value === 'string' && typeof other === 'string' && inOrder(filter.op, value, other);
}

function valueAt(node: JsonValue, path: (string | number)[]): JsonValue | undefined {
  let value: JsonValue | undefined = node;
  for (const name of path) {
    if (value === undefined || value === null || typeof value !== 'object') return undefined;
    // Unlike a path's own `[-1]`, a filter's negative index selects nothing.
    if (Array.isArray(value) && Number(name) < 0) return undefined;
    value = childOf(value, name);
  }
  return value;
}

function inOrder<T extends number | string>(op: '<' | '<=' | '>' | '>=', a: T, b: T): boolean {
  switch (op) {
    case '<':
      return a < b;
    case '<=':
      return a <= b;
    case '>':
      return a > b;
    case '>=':
      return a >= b;
  }
}

function parse(path: string): Segment[] {
  if (!path.startsWith('$')) throw new Error('A JSONPath starts with $.');
  const segments: Segment[] = [];
  let i = 1;
  while (i < path.length) {
    const { segment, next } = readSegment(path, i);
    segments.push(segment);
    i = next;
  }
  return segments;
}

/** The segment (`.name`, `..name`, `[…]` or `..[…]`) at `at`, and where the next one starts. */
function readSegment(path: string, at: number): { segment: Segment; next: number } {
  const recursive = path.startsWith('..', at);
  const dotted = !recursive && path[at] === '.';
  const start = recursive ? at + 2 : at + Number(dotted);
  if (path[start] === '[' && !dotted) {
    const close = findClose(path, start);
    const segment = parseBracket(path.slice(start + 1, close).trim(), recursive);
    return { segment, next: close + 1 };
  }
  if (!recursive && !dotted) throw new Error(`Unexpected '${path[start]}' at ${start}.`);
  const name = readName(path, start);
  if (dotted && !name) throw new Error(`Expected a name after '.' at ${start}.`);
  const segment: Segment =
    name === '*' ? { kind: 'wildcard', recursive } : { kind: 'child', names: [name], recursive };
  return { segment, next: start + name.length };
}

function readName(path: string, start: number): string {
  const match = /^(\*|[^.[\]\s]+)/.exec(path.slice(start));
  return match ? match[1] : '';
}

function findClose(path: string, open: number): number {
  let depth = 0;
  let i = open;
  while (i < path.length) {
    const c = path[i];
    if (c === "'" || c === '"') {
      i = quoteEnd(path, i);
      continue;
    }
    if (c === '[' || c === '(') depth++;
    else if (c === ']' || c === ')') depth--;
    if (depth === 0 && c === ']') return i;
    i++;
  }
  throw new Error(`A '[' at ${open} isn't closed.`);
}

/** Where the quoted text that starts at `start` ends: past its closing quote, or past the text. */
function quoteEnd(text: string, start: number): number {
  const quote = text[start];
  let i = start + 1;
  while (i < text.length && text[i] !== quote) i += text[i] === '\\' ? 2 : 1;
  return i + 1;
}

function parseBracket(inner: string, recursive: boolean): Segment {
  if (inner === '*') return { kind: 'wildcard', recursive };
  if (inner.startsWith('?'))
    return { kind: 'filter', filter: parseFilter(inner.slice(1).trim()), recursive };
  if (/^-?\d*:-?\d*(:\d+)?$/.test(inner)) {
    const [start, end, step] = inner.split(':');
    return {
      kind: 'slice',
      start: start ? Number(start) : null,
      end: end ? Number(end) : null,
      step: step ? Math.max(Number(step), 1) : 1,
      recursive,
    };
  }
  const names = splitTopLevel(inner).map((part) => {
    const text = part.trim();
    if (/^-?\d+$/.test(text)) return Number(text);
    if (/^'.*'$|^".*"$/s.test(text)) return unquote(text);
    throw new Error(`'${text}' is not an index or a quoted name.`);
  });
  return { kind: 'child', names, recursive };
}

function parseFilter(text: string): Filter {
  const match =
    /^\(\s*@((?:\.[^.\s=!<>()[\]]+|\[[^\]]+\])*)\s*(?:(==|!=|<=|>=|<|>)\s*(.+?))?\s*\)$/s.exec(
      text,
    );
  if (!match) throw new Error(`'${text}' is not a supported filter, such as ?(@.price < 10).`);
  const path = [...match[1].matchAll(/\.([^.[\]]+)|\[([^\]]+)\]/g)].map((m) => {
    if (m[1] !== undefined) return m[1];
    return /^-?\d+$/.test(m[2]) ? Number(m[2]) : unquote(m[2].trim());
  });
  if (!match[2]) return { path, op: 'exists' };
  const raw = match[3].trim();
  let value: JsonValue;
  if (/^'.*'$/s.test(raw)) value = unquote(raw);
  else {
    try {
      value = JSON.parse(raw);
    } catch {
      throw new Error(`'${raw}' is not a number, a quoted string, true, false or null.`);
    }
  }
  return { path, op: match[2] as Filter['op'], value };
}

/** Splits at the commas outside quotes. */
function splitTopLevel(text: string): string[] {
  const parts: string[] = [];
  let from = 0;
  let i = 0;
  while (i < text.length) {
    if (text[i] === "'" || text[i] === '"') {
      i = quoteEnd(text, i);
      continue;
    }
    if (text[i] === ',') {
      parts.push(text.slice(from, i));
      from = i + 1;
    }
    i++;
  }
  parts.push(text.slice(from));
  return parts;
}

function unquote(text: string): string {
  return text.slice(1, -1).replace(/\\(.)/g, '$1');
}

const IDENTIFIER = /^[A-Za-z_$][\w$]*$/;

/** A token of a JSON text: a punctuation mark, a string, or a number or keyword. */
interface Token {
  kind: 'mark' | 'string' | 'literal';
  text: string;
  start: number;
  end: number;
  /** Whether a `:` follows, so a string may be a key. */
  beforeColon: boolean;
}

function* scanTokens(text: string): Generator<Token> {
  let start = skipSpace(text, 0);
  while (start < text.length) {
    const kind = tokenKind(text[start]);
    const end = tokenEnd(text, start, kind);
    const next = skipSpace(text, end);
    yield {
      kind,
      text: text.slice(start, end),
      start,
      // The space after a string belongs to it.
      end: kind === 'string' ? next : end,
      beforeColon: text[next] === ':',
    };
    start = next;
  }
}

function tokenKind(first: string): Token['kind'] {
  if (first === '"') return 'string';
  return '{}[],:'.includes(first) ? 'mark' : 'literal';
}

function tokenEnd(text: string, start: number, kind: Token['kind']): number {
  if (kind === 'mark') return start + 1;
  if (kind === 'string') return quoteEnd(text, start);
  let i = start;
  while (i < text.length && !/[\s,\]}]/.test(text[i])) i++;
  return i;
}

function skipSpace(text: string, start: number): number {
  let i = start;
  while (i < text.length && /\s/.test(text[i])) i++;
  return i;
}

/** Whether `offset` is in the token; a brace or bracket also takes the space before it. */
function covers({ kind, text, start, end }: Token, offset: number): boolean {
  if (kind === 'mark') return offset <= start && text !== ',' && text !== ':';
  return offset >= start && (kind === 'string' ? offset < end : offset <= end);
}

/** The objects and arrays a scan of a JSON text is inside of, and where in each. */
class JsonPosition {
  private readonly stack: { array: boolean; index: number; key: string | null }[] = [];
  private lastKey: string | null = null;

  get atTop(): boolean {
    return this.stack.length === 0;
  }

  path(): string {
    return (
      '$' +
      this.stack
        .map(({ array, index, key }) => {
          if (array) return `[${index}]`;
          if (key === null) return '';
          return IDENTIFIER.test(key) ? `.${key}` : `['${escapeName(key, "'")}']`;
        })
        .join('')
    );
  }

  /** Reads a string, which may be a key of the object; `false` when it isn't valid. */
  readString(token: Token): boolean {
    let value: string;
    try {
      value = JSON.parse(token.text);
    } catch {
      return false;
    }
    const top = this.stack.at(-1);
    if (token.beforeColon && top && !top.array) {
      top.key = value;
      this.lastKey = value;
    }
    return true;
  }

  readMark(mark: string): void {
    const top = this.stack.at(-1);
    if (mark === '{' || mark === '[') this.stack.push({ array: mark === '[', index: 0, key: null });
    else if (mark === '}' || mark === ']') this.stack.pop();
    else if (top && mark === ':') top.key = this.lastKey;
    else if (top?.array) top.index++;
    else if (top) top.key = null;
  }
}

/**
 * The JSONPath of the value at `offset` in the JSON `text` (a key or a value), such as
 * `$.items[2].id`; `$` at the top, `null` when the text isn't JSON up to there.
 */
export function jsonPathAt(text: string, offset: number): string | null {
  const position = new JsonPosition();
  for (const token of scanTokens(text)) {
    if (token.kind === 'string' && !position.readString(token)) return null;
    if (covers(token, offset)) return position.path();
    if (token.kind === 'mark') position.readMark(token.text);
    if (position.atTop && token.end > offset) return '$';
  }
  return position.atTop ? '$' : null;
}

/** A suggestion for the JSONPath being typed: what the list shows and the path it completes to. */
export interface JsonPathCompletion {
  label: string;
  /** The text before the caret once the suggestion is taken. */
  text: string;
  /** Whether `label` is a key (otherwise an array selector such as `[*]`). */
  kind: 'key' | 'index';
}

/**
 * Suggestions for the JSONPath `text` (what is before the caret) typed against `value`: the keys of
 * what the path before the last `.`, `..`, `[` or `['` matches that start with (or else contain)
 * what follows it, ignoring case, and `[*]` for arrays. Empty when that path isn't valid.
 */
export function jsonPathCompletions(
  value: JsonValue,
  text: string,
  limit = 50,
): JsonPathCompletion[] {
  const split = splitPartial(text);
  if (!split) return [];
  const { base, sep, partial, quote } = split;
  const result = queryJsonPath(value, base || '$');
  if (!result.ok || !base.startsWith('$')) return [];
  const nodes = sep === '..' ? result.matches.flatMap(descendants) : result.matches;

  const arrays = nodes.filter((node) => Array.isArray(node));
  const completions = matchingKeys(nodes, partial).map((key): JsonPathCompletion => ({
    label: key,
    kind: 'key',
    text: base + keySelector(key, sep, quote ?? "'"),
  }));
  if (arrays.length && quote === null && (partial === '' || partial === '*')) {
    const recursive = sep === '..';
    const wildcard = `${base}${recursive ? '..' : ''}[*]`;
    completions.unshift({ label: '[*]', kind: 'index', text: wildcard });
    const longest = arrays.reduce((length, node) => Math.max(length, node.length), 0);
    for (let i = 0; !recursive && i < Math.min(longest, 3); i++) {
      completions.push({ label: `[${i}]`, kind: 'index', text: `${base}[${i}]` });
    }
  }
  return completions.filter((c) => c.text !== text).slice(0, limit);
}

/** The keys of the objects in `nodes` that contain `partial`, those that start with it first. */
function matchingKeys(nodes: JsonValue[], partial: string): string[] {
  const keys = new Set<string>();
  for (const node of nodes) {
    if (node === null || typeof node !== 'object' || Array.isArray(node)) continue;
    for (const key of Object.keys(node)) keys.add(key);
  }
  const needle = partial.toLowerCase();
  return [...keys]
    .map((key) => ({ key, at: key.toLowerCase().indexOf(needle) }))
    .filter((k) => k.at >= 0)
    .sort((a, b) => Number(a.at !== 0) - Number(b.at !== 0))
    .map((k) => k.key);
}

/** How a path goes on to select `key` after the separator `sep`. */
function keySelector(key: string, sep: '.' | '..' | '[', quote: string): string {
  if (sep === '[') return `[${quote}${escapeName(key, quote)}${quote}]`;
  if (IDENTIFIER.test(key)) return `${sep}${key}`;
  return `${sep === '..' ? '..' : ''}['${escapeName(key, "'")}']`;
}

/** Splits the typed path into the part already complete and the name being typed after it. */
function splitPartial(
  text: string,
): { base: string; sep: '.' | '..' | '['; partial: string; quote: string | null } | null {
  if (/^\s*\$?$/.test(text)) return { base: '$', sep: '.', partial: '', quote: null };
  // Inside an open bracket: `[` or `['par` / `["par`.
  const bracket = /^(.*)\[\s*(?:(['"])((?:[^\\]|\\.)*))?$/s.exec(text);
  if (bracket && !(bracket[2] && bracket[3].includes(bracket[2]))) {
    if (bracket[2] === undefined && !/^\s*$/.test(text.slice(bracket[1].length + 1))) return null;
    return {
      base: bracket[1],
      sep: '[',
      partial: (bracket[3] ?? '').replace(/\\(.)/g, '$1'),
      quote: bracket[2] ?? null,
    };
  }
  const dot = /^(.*?)(\.\.|\.)([^.[\]\s'"]*)$/s.exec(text);
  if (dot) return { base: dot[1], sep: dot[2] as '.' | '..', partial: dot[3], quote: null };
  return null;
}

function escapeName(name: string, quote: string): string {
  return name.replaceAll('\\', '\\\\').replaceAll(quote, `\\${quote}`);
}
