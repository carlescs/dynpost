/**
 * Re-indents JSON and XML text. Both formatters work on the text's own tokens instead of parsing
 * it into values, so what is written stays as written: number literals (`1.0`, ids too large for
 * a JavaScript number), duplicate keys, string escapes, entities and attribute quoting. Only the
 * whitespace between tokens changes.
 */

/** The languages `prettyPrint` can format. */
export type PrettyLanguage = 'json' | 'xml';

export interface PrettyOptions {
  /** Accept `{{variable}}` references where JSON expects a value, a key or an XML token. */
  variables?: boolean;
  /** The indentation of one level; two spaces by default. */
  indent?: string;
}

/** The text re-indented, or `null` when it isn't well-formed (or the language can't be formatted). */
export function prettyPrint(
  text: string,
  language: string,
  options: PrettyOptions = {},
): string | null {
  if (language === 'json') return prettyJsonText(text, options);
  if (language === 'xml') return prettyXmlText(text, options);
  return null;
}

/** Whether `prettyPrint` can format text of this Monaco language. */
export function canPrettyPrint(language: string): language is PrettyLanguage {
  return language === 'json' || language === 'xml';
}

// ---------------------------------------------------------------------------------------------
// JSON

const JSON_TOKEN =
  /\s*(?:("(?:[^"\\\u0000-\u001f]|\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4}))*")|(-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?)|(true|false|null)|(\{\{[^{}"]*\}\})|([{}[\]:,]))/y;

type JsonToken = { kind: 'string' | 'literal' | 'variable' | 'punct'; text: string };

function jsonToken(match: RegExpExecArray): JsonToken {
  const [, string, number, keyword, variable, punct] = match;
  if (string !== undefined) return { kind: 'string', text: string };
  if (variable !== undefined) return { kind: 'variable', text: variable };
  if (punct !== undefined) return { kind: 'punct', text: punct };
  return { kind: 'literal', text: number ?? keyword };
}

function jsonTokens(text: string, variables: boolean): JsonToken[] | null {
  const tokens: JsonToken[] = [];
  let index = 0;
  while (index < text.length) {
    JSON_TOKEN.lastIndex = index;
    const match = JSON_TOKEN.exec(text);
    // Only trailing whitespace may be left when no token matches.
    if (!match) return /^\s*$/.test(text.slice(index)) ? tokens : null;
    index = JSON_TOKEN.lastIndex;
    const token = jsonToken(match);
    if (token.kind === 'variable' && !variables) return null;
    // A literal must end at a delimiter: `12ab` or `truex` aren't JSON.
    if (token.kind === 'literal' && /[\w.$]/.test(text[index] ?? '')) return null;
    tokens.push(token);
  }
  return tokens;
}

/** Writes JSON tokens re-indented; its methods return `null` when they don't make up JSON. */
class JsonPrinter {
  private position = 0;

  constructor(
    private readonly tokens: JsonToken[],
    private readonly indent: string,
  ) {}

  print(): string | null {
    const result = this.value(0);
    return this.position === this.tokens.length ? result : null;
  }

  private value(depth: number): string | null {
    const token = this.take();
    if (!token) return null;
    if (token.kind !== 'punct') return token.text;
    if (token.text !== '{' && token.text !== '[') return null;
    const close = token.text === '{' ? '}' : ']';
    if (this.takePunct(close)) return token.text + close;
    const items = this.items(depth + 1, close);
    if (!items) return null;
    return `${token.text}\n${items.join(',\n')}\n${this.indent.repeat(depth)}${close}`;
  }

  /** The members of an object or array, one or more, up to its `close`. */
  private items(depth: number, close: '}' | ']'): string[] | null {
    const items: string[] = [];
    do {
      const key = close === '}' ? this.key() : '';
      const member = key === null ? null : this.value(depth);
      if (member === null) return null;
      items.push(this.indent.repeat(depth) + key + member);
    } while (this.takePunct(','));
    return this.takePunct(close) ? items : null;
  }

  private key(): string | null {
    const key = this.take();
    if (key?.kind !== 'string' && key?.kind !== 'variable') return null;
    return this.takePunct(':') ? `${key.text}: ` : null;
  }

  private take(): JsonToken | undefined {
    const token = this.tokens[this.position];
    this.position++;
    return token;
  }

  /** Takes the next token if it is `punct`. */
  private takePunct(punct: string): boolean {
    const token = this.tokens[this.position];
    if (token?.kind !== 'punct' || token.text !== punct) return false;
    this.position++;
    return true;
  }
}

function prettyJsonText(text: string, options: PrettyOptions): string | null {
  const tokens = jsonTokens(text, options.variables ?? false);
  return tokens?.length ? new JsonPrinter(tokens, options.indent ?? '  ').print() : null;
}

// ---------------------------------------------------------------------------------------------
// XML

/**
 * Markup that is copied as it is: declarations, comments, CDATA and doctypes. A doctype may have
 * one internal subset in brackets; each part matches one way only, so no input backtracks badly.
 */
const XML_VERBATIM =
  /<\?[\s\S]*?\?>|<!--[\s\S]*?-->|<!\[CDATA\[[\s\S]*?\]\]>|<!DOCTYPE[^<>[]*(?:\[[^\]]*\][^<>[]*)?>/iy;
/** A start, end or empty-element tag; attribute values may contain `>`. */
const XML_TAG = /<(\/?)([^\s/>"'=<]+)((?:[^<>"']|"[^"]*"|'[^']*')*?)(\/?)>/y;

type XmlToken =
  | { kind: 'open' | 'close' | 'empty'; name: string; text: string }
  | { kind: 'verbatim' | 'text'; text: string };

/** The token of a tag, or `null` for one that both closes and is empty (`</a/>`). */
function xmlTag([text, slash, name, , selfClosing]: RegExpExecArray): XmlToken | null {
  if (slash) return selfClosing ? null : { kind: 'close', name, text };
  return { kind: selfClosing ? 'empty' : 'open', name, text };
}

function xmlTokens(text: string): XmlToken[] | null {
  const tokens: XmlToken[] = [];
  let index = 0;
  while (index < text.length) {
    if (text[index] !== '<') {
      const end = text.indexOf('<', index);
      const content = text.slice(index, end < 0 ? text.length : end);
      tokens.push({ kind: 'text', text: content });
      index += content.length;
      continue;
    }
    XML_VERBATIM.lastIndex = index;
    const verbatim = XML_VERBATIM.exec(text);
    if (verbatim) {
      tokens.push({ kind: 'verbatim', text: verbatim[0] });
      index = XML_VERBATIM.lastIndex;
      continue;
    }
    XML_TAG.lastIndex = index;
    const tag = XML_TAG.exec(text);
    const token = tag && xmlTag(tag);
    if (!token) return null;
    tokens.push(token);
    index = XML_TAG.lastIndex;
  }
  return tokens;
}

/** Writes XML tokens re-indented, one line at a time. */
class XmlPrinter {
  private readonly lines: string[] = [];
  private readonly open: string[] = [];
  private sawElement = false;
  private position = 0;

  constructor(
    private readonly tokens: XmlToken[],
    private readonly indent: string,
    private readonly variables: boolean,
  ) {}

  /** The text, or `null` when it isn't well-formed. */
  print(): string | null {
    while (this.position < this.tokens.length) {
      const token = this.tokens[this.position];
      this.position++;
      if (!this.write(token)) return null;
    }
    return this.open.length === 0 && this.sawElement ? this.lines.join('\n') : null;
  }

  /** Writes a token (an element that fits on one line, whole); `false` when it can't be there. */
  private write(token: XmlToken): boolean {
    switch (token.kind) {
      case 'open':
        if (!this.startElement()) return false;
        this.writeOpen(token.name, token.text);
        return true;
      case 'close':
        if (this.open.pop() !== token.name) return false;
        this.line(token.text);
        return true;
      case 'empty':
        if (!this.startElement()) return false;
        this.line(token.text);
        return true;
      case 'verbatim':
        this.line(token.text);
        return true;
      case 'text':
        return this.writeText(token.text.trim());
    }
  }

  /** Whether an element can start here: there is only one root. */
  private startElement(): boolean {
    if (this.sawElement && this.open.length === 0) return false;
    this.sawElement = true;
    return true;
  }

  private writeOpen(name: string, text: string): void {
    // An element that is empty or holds only text stays on one line: <name>Ada</name>.
    const next = this.tokens[this.position];
    const content = next?.kind === 'text' ? next.text.trim() : '';
    const closeAt = this.position + (next?.kind === 'text' ? 1 : 0);
    const close = this.tokens[closeAt];
    if (close?.kind === 'close' && close.name === name) {
      this.line(text + content + close.text);
      this.position = closeAt + 1;
      return;
    }
    this.line(text);
    this.open.push(name);
  }

  private writeText(content: string): boolean {
    if (!content) return true;
    // Text outside the root element isn't XML, except a `{{variable}}` standing for markup.
    const isMarkup = this.variables && /^(\{\{[^{}]*\}\}\s*)+$/.test(content);
    if (this.open.length === 0 && !isMarkup) return false;
    this.line(content);
    return true;
  }

  private line(text: string): void {
    this.lines.push(this.indent.repeat(this.open.length) + text);
  }
}

function prettyXmlText(text: string, options: PrettyOptions): string | null {
  const tokens = xmlTokens(text.trim());
  if (!tokens?.length) return null;
  return new XmlPrinter(tokens, options.indent ?? '  ', options.variables ?? false).print();
}
