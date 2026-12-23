import {
  QuickOpenItemDto,
  SearchFileDto,
  SearchLineDto,
  SearchRangeDto,
  WorkspaceSearchDto,
  Theme,
  AuthDto,
  BridgeErrorShape,
  BridgeMessageType,
  BridgeRequestEnvelope,
  BridgeResponseEnvelope,
  CaptureDto,
  CaptureResultDto,
  CapturedValueDto,
  ClientCertificateDto,
  EnvironmentVariableDto,
  GlobalVariablesDto,
  CookieDto,
  DateFormat,
  ERROR_CODES,
  EnvironmentDto,
  FolderSettingsDto,
  InheritedSettingsDto,
  HistoryEntryDetailsDto,
  HistorySettingsDto,
  McpStatusDto,
  OAuth2TokenDto,
  RequestDto,
  ResponseDto,
  ComparedMetric,
  ComparisonRowDto,
  RunComparisonDto,
  RunPlanDocumentDto,
  RunResultDto,
  RunScheduleDto,
  RunSampleDto,
  RunSamplesPageDto,
  RunStatsDto,
  RunSummaryDto,
  WorkspaceDto,
  WorkspaceNodeDto,
} from '../models/messages';
import { environmentColor } from '../models/environment-colors';
import { VARIABLE_PATTERN } from '../models/variables';
import { PLANS_FOLDER, REQUESTS_FOLDER } from '../models/workspace';

const EMPTY_FOLDER_SETTINGS: FolderSettingsDto = {
  headers: [],
  auth: { type: 'inherit' },
  variables: [],
};

/** The project's pages, as the host's `AboutLinks` names them. */
const ABOUT_LINKS = {
  homepage: 'https://carlescs.github.io/dynpost/',
  repository: 'https://github.com/carlescs/dynpost',
};

const US_MONTHS = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
];
const US_DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

/** The date format the browser preview reports: .NET's for en-US. */
const US_DATE_FORMAT: DateFormat = {
  culture: 'en-US',
  shortDatePattern: 'M/d/yyyy',
  shortTimePattern: 'h:mm tt',
  longTimePattern: 'h:mm:ss tt',
  dateSeparator: '/',
  timeSeparator: ':',
  amDesignator: 'AM',
  pmDesignator: 'PM',
  monthNames: US_MONTHS,
  abbreviatedMonthNames: US_MONTHS.map((name) => name.slice(0, 3)),
  monthGenitiveNames: US_MONTHS,
  abbreviatedMonthGenitiveNames: US_MONTHS.map((name) => name.slice(0, 3)),
  dayNames: US_DAYS,
  abbreviatedDayNames: US_DAYS.map((name) => name.slice(0, 3)),
};

/** A one-page PDF, the body of the simulated runs' saved PDF responses. */
/** A small SVG, answered for URLs ending in `.svg`. */
const MOCK_SVG =
  '<svg xmlns="http://www.w3.org/2000/svg" width="240" height="160" viewBox="0 0 240 160">' +
  '<rect x="10" y="10" width="220" height="140" rx="16" fill="#0ea5e9" fill-opacity="0.8"/>' +
  '<circle cx="80" cy="80" r="40" fill="#f59e0b"/>' +
  '<text x="135" y="88" font-family="sans-serif" font-size="24" fill="white">Dynpost</text></svg>';

/** A 48×32 PNG of four colors around a transparent hole, answered for URLs ending in `.png`. */
const MOCK_PNG =
  'iVBORw0KGgoAAAANSUhEUgAAADAAAAAgCAYAAABU1PscAAAAW0lEQVR42u3PoQ2AUBBEwe9JCB3RCb3QCI4iKAkP+igBcbmcmU2e3xnzeUdl7zGVNgAAAAAAWgEjOQAAAACAXsBy7ZEpC3jWLTIBAAAAAPQC/soeBAAAAAAo7QOE0pX1FMl3lQAAAABJRU5ErkJggg==';

const MOCK_PDF =
  'JVBERi0xLjQKMSAwIG9iago8PCAvVHlwZSAvQ2F0YWxvZyAvUGFnZXMgMiAwIFIgPj4KZW5kb2JqCjIg' +
  'MCBvYmoKPDwgL1R5cGUgL1BhZ2VzIC9LaWRzIFszIDAgUl0gL0NvdW50IDEgPj4KZW5kb2JqCjMgMCBv' +
  'YmoKPDwgL1R5cGUgL1BhZ2UgL1BhcmVudCAyIDAgUiAvTWVkaWFCb3ggWzAgMCAzMDAgMTQ0XSAvQ29u' +
  'dGVudHMgNCAwIFIgL1Jlc291cmNlcyA8PCAvRm9udCA8PCAvRjEgNSAwIFIgPj4gPj4gPj4KZW5kb2Jq' +
  'CjQgMCBvYmoKPDwgL0xlbmd0aCA0NiA+PgpzdHJlYW0KQlQgL0YxIDE4IFRmIDI0IDcyIFRkIChNb2Nr' +
  'IHVzZXIgcmVwb3J0KSBUaiBFVAplbmRzdHJlYW0KZW5kb2JqCjUgMCBvYmoKPDwgL1R5cGUgL0ZvbnQg' +
  'L1N1YnR5cGUgL1R5cGUxIC9CYXNlRm9udCAvSGVsdmV0aWNhID4+CmVuZG9iagp4cmVmCjAgNgowMDAw' +
  'MDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwMDkgMDAwMDAgbiAKMDAwMDAwMDA1OCAwMDAwMCBuIAowMDAw' +
  'MDAwMTE1IDAwMDAwIG4gCjAwMDAwMDAyNDEgMDAwMDAgbiAKMDAwMDAwMDMzNyAwMDAwMCBuIAp0cmFp' +
  'bGVyCjw8IC9TaXplIDYgL1Jvb3QgMSAwIFIgPj4Kc3RhcnR4cmVmCjQwNwolJUVPRgo=';

/** What credentials are shown as in what was sent. */
const MASK = '••••••';
const SESSION_COOKIE_HEADER = {
  key: 'Set-Cookie',
  value: 'preview-session=abc123; Path=/; HttpOnly',
};

type OptionalText = string | null | undefined;

/** Replaces the variables of a text. */
type Resolve = (text: OptionalText) => string;

/** The outcome of a message: the response envelope without its id. */
type Reply = { ok: true; payload: unknown } | { ok: false; error: BridgeErrorShape };
type Payload = Record<string, unknown>;
type Handlers = Partial<Record<BridgeMessageType, (payload: Payload) => Reply | Promise<Reply>>>;

const ok = (payload: unknown): Reply => ({ ok: true, payload });
const fail = (code: string, message: string): Reply => ({ ok: false, error: { code, message } });

const sample = (
  name: string,
  method: string,
  url: string,
  extra: Partial<RequestDto> = {},
): RequestDto => ({
  name,
  method,
  url,
  params: [],
  headers: [{ key: 'Accept', value: 'application/json', enabled: true }],
  auth: { type: 'inherit' },
  body: { type: 'none', content: '' },
  ...extra,
});

/**
 * In-memory stand-in for the .NET host, used when the UI runs in a plain browser
 * (`npm start`). It mimics the host's behavior closely enough for UI work — slug file names,
 * renames on save — but nothing is written to disk.
 */
export class MockBackend {
  private readonly root = '/browser-preview/my-api';
  private readonly recentWorkspaces = [{ name: 'my-api (browser preview)', path: this.root }];
  private readonly folders = new Set(['requests/users', 'requests/orders', 'plans/perf']);
  private readonly files = new Map<string, RequestDto>([
    ['requests/users/get-user.yaml', sample('Get user', 'GET', '{{baseUrl}}/users/1')],
    [
      'requests/users/create-user.yaml',
      sample('Create user', 'POST', '{{baseUrl}}/users', {
        headers: [{ key: 'Content-Type', value: 'application/json', enabled: true }],
        auth: { type: 'bearer', token: '{{apiToken}}' },
        body: { type: 'json', content: '{\n  "name": "Ada Lovelace"\n}\n' },
        description: 'Creates a user.\n\n- Needs a **bearer token** (`apiToken`).\n',
      }),
    ],
    [
      'requests/users/upload-avatar.yaml',
      sample('Upload avatar', 'POST', '{{baseUrl}}/users/1/avatar', {
        body: {
          type: 'form',
          content: '',
          fields: [
            {
              name: 'metadata',
              value: '{"title": "Profile picture"}',
              kind: 'text',
              enabled: true,
              contentType: 'application/json',
            },
            { name: 'avatar', value: 'fixtures/avatar.png', kind: 'file', enabled: true },
            {
              name: 'avatar',
              value: 'fixtures/missing.png',
              kind: 'file',
              enabled: true,
              fileName: 'backup.png',
            },
            { name: 'debug', value: 'true', kind: 'text', enabled: false },
          ],
        },
      }),
    ],
    ['requests/orders/list-orders.yaml', sample('List orders', 'GET', '{{baseUrl}}/orders')],
    ['requests/health.yaml', sample('Health check', 'GET', '{{baseUrl}}/health')],
  ]);
  private readonly environments = new Map<string, EnvironmentDto>([
    [
      'dev.yaml',
      {
        name: 'Development',
        color: 'green',
        cookieJar: true,
        variables: [
          { name: 'host', value: 'localhost:5000', secret: false },
          { name: 'baseUrl', value: 'http://{{host}}', secret: false },
          { name: 'apiToken', value: 'dev-token', secret: true },
        ],
      },
    ],
    [
      'prod.yaml',
      {
        name: 'Production',
        color: 'red',
        variables: [
          { name: 'baseUrl', value: 'https://api.example.com', secret: false },
          { name: 'apiToken', value: '', secret: true },
        ],
      },
    ],
  ]);
  private activeEnvironment: string | null = 'dev.yaml';
  /** Files kept on this computer only (git-ignored), by workspace path. */
  private readonly localOnly = new Set<string>();
  /** Run plan schedules by plan path; the mock never runs them (nor checks or times them). */
  private readonly schedules = new Map<string, RunScheduleDto>();
  /** The headers and auth folders set (their `_folder.yaml`), by folder path. */
  private readonly folderSettings = new Map<string, FolderSettingsDto>([
    [
      'requests/users',
      {
        headers: [{ key: 'Accept', value: 'application/json', enabled: true }],
        auth: { type: 'inherit' },
      },
    ],
  ]);
  private open = false;
  private theme: Theme = 'light';
  private activityOrder: string[] = [];
  private nativeTitleBar = false;
  private multipleInstances = false;
  private readonly tray = { minimizeToTray: false, closeToTray: false };
  /** The MCP server's settings; it never runs in the browser preview. */
  private mcp = { enabled: false, port: 47823, token: null as string | null };
  private historySettings: HistorySettingsDto = {
    enabled: true,
    maxEntries: 20,
    maxBodyBytes: 1024 * 1024,
  };
  /** Responses kept per request path, newest first. */
  private readonly history = new Map<string, HistoryEntryDetailsDto[]>();
  private historyCount = 0;
  /** Sends in progress, by id: calling the function cancels it. */
  private readonly sends = new Map<string, () => void>();
  /** The file names suggested for recent responses, by send id, for `response.saveBody`. */
  private readonly bodies = new Map<string, string>();
  /** Cookie jars by environment id. */
  private readonly jars = new Map<string, CookieDto[]>();
  private readonly certificates = new Map<string, ClientCertificateDto[]>();
  private globals: EnvironmentVariableDto[] = [];
  private secretSettings: { storage: 'file' | 'keychain'; useDotEnv: boolean } = {
    storage: 'file',
    useDotEnv: false,
  };
  /** Values requests captured, by environment id and variable name. */
  private readonly captured = new Map<string, Map<string, string>>();

  /** Run plan files by path. */
  private readonly runPlans = new Map<string, string>([
    [
      'plans/perf/users-smoke.run.yaml',
      [
        'name: Users smoke load',
        'requests:',
        '  - requests/users/get-user.yaml',
        '  - requests/users/create-user.yaml',
        'load:',
        '  threads: 10',
        '  iterations: 20',
        '  rampUp: 2s',
        '  thinkTime: 100ms',
        'bodies:',
        '  requests/users/create-user.yaml:',
        '    folder: perf/bodies/create-user',
        "    pattern: '*.json'",
        'assert:',
        '  requests/users/create-user.yaml:',
        '    status: 201',
        'thresholds:',
        '  p95: 500ms',
        '  errorRate: 1%',
        '',
      ].join('\n'),
    ],
    [
      'plans/perf/users-soak.run.yaml',
      [
        'name: Users soak load',
        'requests:',
        '  - requests/users/get-user.yaml',
        '  - requests/users/create-user.yaml',
        '  - requests/orders/list-orders.yaml',
        'order: random',
        'weights:',
        '  requests/orders/list-orders.yaml: 3',
        'load:',
        '  threads: 50',
        '  duration: 10m',
        '  rampUp: 30s',
        '  thinkTime:',
        '    min: 100ms',
        '    max: 1s',
        'assert:',
        '  requests/users/create-user.yaml:',
        '    status: 201',
        '    maxTime: 2s',
        'thresholds:',
        '  p95: 800ms',
        '  errorRate: 1%',
        '',
      ].join('\n'),
    ],
  ]);
  /** Simulated runs by id: when they started and, once stopped, when they ended. */
  private readonly runs = new Map<
    string,
    { path: string; name: string; startedAt: number; endedAt: number | null }
  >();
  private static readonly RUN_MS = 6000;

  /** What answers each message that works without an open workspace, as in the host. */
  private readonly appHandlers: Handlers = {
    // Sending works without a workspace, like in the host.
    'request.send': (payload) =>
      this.send(
        payload['id'] as string,
        payload['request'] as RequestDto,
        (payload['path'] as OptionalText) ?? null,
        (payload['folder'] as OptionalText) ?? null,
      ),
    'request.pickFile': () => ok(null),
    'request.pickFiles': (payload) => this.requestPickFiles(payload),
    'request.inspectFiles': (payload) => this.requestInspectFiles(payload),
    'response.saveBody': (payload) => this.responseSaveBody(payload),
    'request.cancel': (payload) => this.requestCancel(payload),
    'workspace.openLast': () => ok(null),
    'workspace.recent': () => ok(this.recentWorkspaces),
    'workspace.recent.remove': (payload) => this.workspaceRecentRemove(payload),
    'settings.get': () => ok(this.settings()),
    'settings.setTheme': (payload) => this.settingsSetTheme(payload),
    'settings.setHistory': (payload) => this.settingsSetHistory(payload),
    'settings.setActivityOrder': (payload) => this.settingsSetActivityOrder(payload),
    'mcp.status': () => ok(this.mcpStatus()),
    'mcp.set': (payload) => this.mcpSet(payload),
    'mcp.regenerateToken': () => this.mcpRegenerateToken(),
    'about.get': () =>
      ok({
        version: 'browser preview',
        runtime: navigator.userAgent,
        operatingSystem: navigator.platform,
        homepage: ABOUT_LINKS.homepage,
        repository: ABOUT_LINKS.repository,
      }),
    'about.openLink': (payload) => this.aboutOpenLink(payload),
    // The browser preview has no regional settings to read; it formats dates as en-US does.
    'locale.dateFormat': () => ok(US_DATE_FORMAT),
    // The browser preview is never installed, so it cannot update itself.
    'update.check': () => ok({ state: 'unsupported' }),
    'update.restart': () =>
      fail(ERROR_CODES.updateFailed, 'The browser preview cannot update itself.'),
    // The browser preview's tab is the browser's to close.
    'app.quit': () => ok(null),
    // The browser preview is the browser's window: it has no title bar of its own to draw.
    'window.get': () => ok({ frame: 'native', platform: 'web', maximized: false, tray: false }),
    'window.minimize': () => ok(null),
    'window.hide': () => ok(null),
    'window.toggleMaximize': () => ok(null),
    'window.startDrag': () => ok(null),
    'window.startResize': () => ok(null),
    'settings.setTray': () =>
      fail('settings.tray_unsupported', "The browser preview can't show a tray icon."),
    'settings.setTitleBar': (payload) => this.settingsSetTitleBar(payload),
    'settings.setMultipleInstances': (payload) => this.settingsSetMultipleInstances(payload),
    // The browser preview has no file system: any folder will do, and a clone opens the sample.
    'workspace.pickCloneFolder': () => ok('/preview'),
    'workspace.clone': (payload) => this.workspaceClone(payload),
    'workspace.pick': () => this.workspaceOpen(),
    'workspace.open': () => this.workspaceOpen(),
    'runPlan.list': (payload) => this.runPlanList(payload),
    'runPlan.open': (payload) => this.runPlanOpen(payload),
    'runPlan.save': (payload) => this.runPlanSave(payload),
    'runPlan.move': (payload) => this.runPlanMove(payload),
    'runPlan.delete': (payload) => this.runPlanDelete(payload),
    'runSchedule.get': (payload) => this.runScheduleGet(payload),
    'runSchedule.preview': () => ok({ nextRuns: [], error: null }),
    'runSchedule.set': (payload) => this.runScheduleSet(payload),
    'run.start': (payload) => this.runStart(payload),
    'run.cancel': (payload) => this.runCancel(payload),
    'run.progress': (payload) => this.runProgress(payload),
    'run.samples': (payload) => this.runSamples(payload),
    'run.response': (payload) =>
      /^\d+\.pdf$/.test(payload['file'] as string)
        ? ok({ body: MOCK_PDF })
        : fail('response_not_found', 'The response was not saved.'),
    'run.delete': (payload) => this.runDelete(payload),
    'run.clear': (payload) => this.runClear(payload),
    'run.list': (payload) => this.runList(payload),
    'run.compare': (payload) => this.runCompare(payload),
    'runFolder.list': () =>
      ok(
        [...this.folders]
          .filter((f) => f.startsWith(`${PLANS_FOLDER}/`))
          .sort((a, b) => a.localeCompare(b)),
      ),
  };

  /** What answers each message that needs an open workspace. */
  private readonly workspaceHandlers: Handlers = {
    // A browser has no file manager to open; pretend it was shown.
    'workspace.reveal': () => ok(null),
    'workspace.tree': () => ok(this.workspace()),
    'workspace.quickOpen': (payload) => ok(this.quickOpen(String(payload['query'] ?? ''))),
    'workspace.search': (payload) =>
      ok(this.search(String(payload['query'] ?? ''), !!payload['matchCase'], !!payload['fuzzy'])),
    'workspace.exportFormats': () =>
      ok([
        { id: 'postman', name: 'Postman collection v2.1', extension: '.postman_collection.json' },
        { id: 'insomnia', name: 'Insomnia v4', extension: '.insomnia.json' },
        { id: 'openapi', name: 'OpenAPI 3.0', extension: '.openapi.json' },
        { id: 'har', name: 'HAR 1.2', extension: '.har' },
      ]),
    'workspace.export': (payload) => this.workspaceExport(payload),
    'workspace.import': (payload) => this.workspaceImport(payload),
    'environment.list': () =>
      ok({
        active: this.activeEnvironment,
        environments: [...this.environments]
          .map(([id, env]) => ({
            id,
            name: env.name,
            color: env.color ?? null,
            localOnly: this.localOnly.has(`environments/${id}`),
          }))
          .sort((a, b) => a.name.localeCompare(b.name)),
      }),
    'environment.load': (payload) => this.environmentLoad(payload),
    'environment.create': (payload) => this.environmentSave(payload),
    'environment.save': (payload) => this.environmentSave(payload),
    'request.parseCurl': (payload) => this.requestParseCurl(payload),
    'request.copyAsCurl': (payload) => this.requestCopyAsCurl(payload),
    'secrets.getSettings': () =>
      ok({
        ...this.secretSettings,
        keychainAvailable: false,
        keychainName: 'the system keychain',
      }),
    'secrets.setSettings': (payload) => this.secretsSetSettings(payload),
    'globals.load': () => ok({ variables: structuredClone(this.globals) }),
    'globals.save': (payload) => this.globalsSave(payload),
    'certificate.list': (payload) =>
      ok(structuredClone(this.certificates.get(payload['environment'] as string) ?? [])),
    'certificate.save': (payload) => this.certificateSave(payload),
    'cookie.list': (payload) =>
      ok(structuredClone(this.jars.get(payload['environment'] as string) ?? [])),
    'cookie.delete': (payload) => this.cookieDelete(payload),
    'cookie.clear': (payload) => this.cookieClear(payload),
    'capture.list': (payload) => ok(this.capturedList(payload['environment'] as string)),
    'capture.clear': (payload) => this.captureClear(payload),
    'oauth2.token.status': (payload) =>
      ok(this.oauth2Tokens.get(this.oauth2Key(payload['auth'] as AuthDto)) ?? null),
    'oauth2.token.get': (payload) => this.oauth2TokenGet(payload),
    'oauth2.token.clear': (payload) => this.oauth2TokenClear(payload),
    'oauth2.signIn.cancel': () => ok(false),
    'environment.clone': (payload) => this.environmentClone(payload),
    'environment.delete': (payload) => this.environmentDelete(payload),
    'environment.select': (payload) => this.environmentSelect(payload),
    'request.viewFile': (payload) => this.requestViewFile(payload),
    'request.load': (payload) => this.requestLoad(payload),
    'request.create': (payload) => this.requestCreate(payload),
    'request.save': (payload) => this.requestSave(payload),
    'folder.create': (payload) => this.folderCreate(payload),
    'folder.rename': (payload) => this.folderRename(payload),
    'folder.move': (payload) => this.folderMove(payload),
    'request.move': (payload) => this.requestMove(payload),
    'request.duplicate': (payload) => this.requestDuplicate(payload),
    'folder.duplicate': (payload) => this.folderDuplicate(payload),
    'sharing.set': (payload) => this.sharingSet(payload),
    'request.delete': (payload) => this.requestDelete(payload),
    'history.list': (payload) =>
      ok((this.history.get(payload['path'] as string) ?? []).map((h) => h.entry)),
    'history.get': (payload) => this.historyGet(payload),
    'history.delete': (payload) => this.historyDelete(payload),
    'folder.settings.load': (payload) => this.folderSettingsLoad(payload),
    'folder.settings.save': (payload) => this.folderSettingsSave(payload),
    'folder.settings.inherited': (payload) => ok(this.inherited(payload['path'] as string)),
    'folder.delete': (payload) => this.folderDelete(payload),
    'runFolder.rename': (payload) => this.folderRename(payload),
    'runFolder.move': (payload) => this.folderMove(payload),
    'runFolder.duplicate': (payload) => this.folderDuplicate(payload),
    'runFolder.delete': (payload) => this.folderDelete(payload),
  };

  async handle(request: BridgeRequestEnvelope): Promise<BridgeResponseEnvelope> {
    const { id, type } = request;
    const reply = await this.reply(type, (request.payload ?? {}) as Payload);
    return { id, ...reply };
  }

  private reply(type: BridgeMessageType, payload: Payload): Reply | Promise<Reply> {
    const appHandler = this.appHandlers[type];
    if (appHandler) return appHandler(payload);
    if (!this.open) return fail(ERROR_CODES.noWorkspace, 'Open a workspace folder first.');
    const handler = this.workspaceHandlers[type];
    return handler
      ? handler(payload)
      : fail(ERROR_CODES.unknownMessage, `Unknown message type '${type}'.`);
  }

  private settings() {
    return {
      theme: this.theme,
      history: { ...this.historySettings },
      activityOrder: [...this.activityOrder],
      nativeTitleBar: this.nativeTitleBar,
      tray: { ...this.tray },
      multipleInstances: this.multipleInstances,
    };
  }

  private mcpStatus(): McpStatusDto {
    return {
      ...this.mcp,
      running: false,
      url: `http://localhost:${this.mcp.port}/mcp`,
      error: this.mcp.enabled ? 'The MCP server runs only in the desktop app.' : null,
    };
  }

  /** No file dialog in a browser: pretend the user picked files from the workspace. */
  private requestPickFiles(payload: Payload): Reply {
    const picked = [{ path: 'fixtures/avatar.png', isAbsolute: false }];
    if (payload['multiple']) picked.push({ path: 'fixtures/report.pdf', isAbsolute: false });
    return ok(picked);
  }

  private requestInspectFiles(payload: Payload): Reply {
    return ok(
      ((payload['paths'] as string[]) ?? []).map((path) => {
        const isAbsolute = /^(?:\/|[A-Za-z]:[\\/]|\\\\)/.test(path);
        const outside = !isAbsolute && path.split(/[\\/]/).includes('..');
        return {
          path,
          isAbsolute,
          exists: !outside && !path.includes('missing'),
          size: outside || path.includes('missing') ? null : 2048 + path.length * 97,
          error: outside
            ? `The file path '${path}' must stay inside the workspace, or be an absolute path.`
            : null,
        };
      }),
    );
  }

  private responseSaveBody(payload: Payload): Reply {
    // No save dialog in a browser: pretend the user picked a file in their downloads folder.
    const name = this.bodies.get(payload['id'] as string);
    return name
      ? ok({ path: `/browser-preview/Downloads/${name}` })
      : fail(ERROR_CODES.notFound, 'The response is no longer available; send it again.');
  }

  private requestCancel(payload: Payload): Reply {
    const cancel = this.sends.get(payload['id'] as string);
    cancel?.();
    return ok(!!cancel);
  }

  private workspaceRecentRemove(payload: Payload): Reply {
    const path = payload['path'] as string;
    const index = this.recentWorkspaces.findIndex((recent) => recent.path === path);
    if (index >= 0) this.recentWorkspaces.splice(index, 1);
    return ok(null);
  }

  private settingsSetTheme(payload: Payload): Reply {
    this.theme = payload['theme'] as Theme;
    return ok(this.settings());
  }

  private settingsSetHistory(payload: Payload): Reply {
    const history = payload as unknown as HistorySettingsDto;
    if (history.maxEntries < 1 || history.maxEntries > 500) {
      return fail('settings.invalid_history', 'Keep between 1 and 500 responses per request.');
    }
    if (history.maxBodyBytes < 0 || history.maxBodyBytes > 50 * 1024 * 1024) {
      return fail('settings.invalid_history', 'The body size limit must be between 0 and 50 MB.');
    }
    this.historySettings = { ...history };
    return ok(this.settings());
  }

  private settingsSetActivityOrder(payload: Payload): Reply {
    const order = (payload['order'] as string[] | undefined) ?? [];
    if (new Set(order).size !== order.length || order.some((id) => !id.trim())) {
      return fail(
        'settings.invalid_activity_order',
        'The activity order must list distinct, non-empty view ids.',
      );
    }
    this.activityOrder = [...order];
    return ok(this.settings());
  }

  private mcpSet(payload: Payload): Reply {
    const port = (payload['port'] as number | undefined) ?? this.mcp.port;
    if (!Number.isInteger(port) || port < 1024 || port > 65535) {
      return fail('mcp.invalid_port', 'Choose a port between 1024 and 65535.');
    }
    const enabled = payload['enabled'] === true;
    this.mcp = { enabled, port, token: this.mcp.token ?? (enabled ? mockToken() : null) };
    return ok(this.mcpStatus());
  }

  private mcpRegenerateToken(): Reply {
    this.mcp = { ...this.mcp, token: mockToken() };
    return ok(this.mcpStatus());
  }

  private aboutOpenLink(payload: Payload): Reply {
    const link = payload['link'] as string;
    const url = Object.hasOwn(ABOUT_LINKS, link)
      ? ABOUT_LINKS[link as keyof typeof ABOUT_LINKS]
      : undefined;
    if (!url) return fail(ERROR_CODES.invalidRequest, `Unknown link '${link}'.`);
    window.open(url, '_blank', 'noopener');
    return ok(null);
  }

  private settingsSetTitleBar(payload: Payload): Reply {
    this.nativeTitleBar = payload['native'] === true;
    return ok(this.settings());
  }

  private settingsSetMultipleInstances(payload: Payload): Reply {
    this.multipleInstances = payload['allowed'] === true;
    return ok(this.settings());
  }

  private workspaceClone(payload: Payload): Reply {
    if (!String(payload['url'] ?? '').trim()) {
      return fail(ERROR_CODES.invalidRequest, "Enter the remote's URL.");
    }
    this.open = true;
    return ok(this.workspace());
  }

  private workspaceOpen(): Reply {
    this.open = true;
    return ok(this.workspace());
  }

  private workspaceExport(payload: Payload): Reply {
    // No save dialog in a browser: pretend the user picked a file next to the workspace.
    const insomnia = payload['format'] === 'insomnia';
    const path = `${this.root}${insomnia ? '.insomnia.json' : '.postman_collection.json'}`;
    const envFiles =
      payload['includeEnvironments'] && !insomnia
        ? [...this.environments.keys()].map((id) =>
            id.replace(/\.yaml$/, '.postman_environment.json'),
          )
        : [];
    return ok({
      path,
      files: [path, ...envFiles],
      requests: this.files.size,
      environments: payload['includeEnvironments'] ? this.environments.size : 0,
      warnings: ['Browser preview: nothing was written to disk.'],
    });
  }

  private workspaceImport(payload: Payload): Reply {
    // No open dialog in a browser: import a small sample collection.
    const parent = (payload['folder'] as string) ?? REQUESTS_FOLDER;
    let name = 'Imported sample';
    for (let n = 2; this.exists(parent ? `${parent}/${name}` : name); n++) {
      name = `Imported sample ${n}`;
    }
    const folder = parent ? `${parent}/${name}` : name;
    this.folders.add(folder);
    this.files.set(
      `${folder}/list-products.yaml`,
      sample('List products', 'GET', '{{baseUrl}}/products', {
        params: [{ key: 'limit', value: '20', enabled: false }],
      }),
    );
    return ok({
      format: 'Postman collection v2.1',
      folder,
      requests: 1,
      folders: 1,
      environments: [],
      plans: [],
      warnings: ['Browser preview: a sample collection was imported instead of a file.'],
    });
  }

  private environmentLoad(payload: Payload): Reply {
    const env = this.environments.get(payload['id'] as string);
    return env ? ok(structuredClone(env)) : fail(ERROR_CODES.notFound, 'Not found.');
  }

  private environmentSave(payload: Payload): Reply {
    const env = structuredClone(payload['environment'] as EnvironmentDto);
    env.name = env.name.trim();
    env.variables = env.variables
      .filter((v) => v.name.trim() || v.value)
      .map((v) => ({ ...v, name: v.name.trim() }))
      .sort((a, b) => Number(a.secret) - Number(b.secret));
    if (!env.name) return fail(ERROR_CODES.invalidRequest, 'The environment needs a name.');
    const bad = env.variables.find((v) => !v.name || /[{}\s]/.test(v.name));
    if (bad) return fail(ERROR_CODES.invalidRequest, `'${bad.name}' is not a valid name.`);
    env.color = env.color?.trim().toLowerCase() || null;
    if (env.color && !environmentColor(env.color))
      return fail(ERROR_CODES.invalidRequest, `'${env.color}' is not an environment color.`);
    let id = payload['id'] as string | undefined;
    if (!id) {
      id = `${slug(env.name)}.yaml`;
      for (let n = 2; this.environments.has(id); n++) id = `${slug(env.name)}-${n}.yaml`;
    }
    env.cookieJar = !!env.cookieJar;
    if (!env.cookieJar) this.jars.delete(id);
    this.environments.set(id, env);
    return ok({ id, environment: structuredClone(env) });
  }

  private requestParseCurl(payload: Payload): Reply {
    // Roughly as the host reads it: the URL, -X, -H and -d (bash quoting only).
    const command = String(payload['command'] ?? '');
    const words = [...command.matchAll(/'([^']*)'|"([^"]*)"|(\S+)/g)].map(
      (m) => m[1] ?? m[2] ?? m[3],
    );
    if (words[0] !== 'curl')
      return fail(ERROR_CODES.invalidRequest, 'Paste a command that starts with curl.');
    let method = '';
    let url = '';
    let data = '';
    const headers: { key: string; value: string; enabled: boolean }[] = [];
    const rest = words.slice(1).values();
    const value = () => rest.next().value ?? '';
    for (const word of rest) {
      if (word === '-X' || word === '--request') method = value().toUpperCase();
      else if (word === '-H' || word === '--header') {
        const [key, ...parts] = value().split(':');
        headers.push({ key: key.trim(), value: parts.join(':').trim(), enabled: true });
      } else if (word.startsWith('-d') || word.startsWith('--data')) data = value();
      else if (!word.startsWith('-')) url = word;
    }
    method ||= data ? 'POST' : 'GET';
    return ok({
      request: {
        name: `${method} ${url.replace(/^\w+:\/\/[^/]*/, '') || '/'}`,
        method,
        url,
        params: [],
        headers,
        auth: { type: 'inherit' },
        body: data ? { type: 'text', content: data } : { type: 'none', content: '' },
      },
      warnings: [],
    });
  }

  private requestCopyAsCurl(payload: Payload): Reply {
    const dto = payload['request'] as RequestDto;
    const quote = (text: string) => `'${text.replaceAll("'", "'\\''")}'`;
    const parts = [`curl -X ${dto.method} ${quote(dto.url)}`];
    for (const h of dto.headers.filter((h) => h.enabled && h.key))
      parts.push(`-H ${quote(`${h.key}: ${h.value}`)}`);
    if (dto.body.type !== 'none' && dto.body.content)
      parts.push(`--data-raw ${quote(dto.body.content)}`);
    return ok(parts.join(' \\\n  '));
  }

  private secretsSetSettings(payload: Payload): Reply {
    this.secretSettings = {
      storage: 'file',
      useDotEnv: !!payload['useDotEnv'],
    };
    return ok({
      ...this.secretSettings,
      keychainAvailable: false,
      keychainName: 'the system keychain',
    });
  }

  private globalsSave(payload: Payload): Reply {
    this.globals = structuredClone(
      ((payload['globals'] as GlobalVariablesDto | undefined)?.variables ?? []).filter(
        (v) => v.name,
      ),
    );
    return ok({ variables: structuredClone(this.globals) });
  }

  private certificateSave(payload: Payload): Reply {
    const saved = ((payload['certificates'] ?? []) as ClientCertificateDto[])
      .filter((c) => c.certificate)
      .map((c) => ({
        host: c.host,
        certificate: c.certificate,
        key: c.key || null,
        hasPassphrase: !!c.passphrase,
      }));
    this.certificates.set(payload['environment'] as string, saved);
    return ok(structuredClone(saved));
  }

  private cookieDelete(payload: Payload): Reply {
    const id = payload['environment'] as string;
    const left = (this.jars.get(id) ?? []).filter(
      (c) =>
        c.name !== payload['name'] || c.domain !== payload['domain'] || c.path !== payload['path'],
    );
    this.jars.set(id, left);
    return ok(structuredClone(left));
  }

  private cookieClear(payload: Payload): Reply {
    this.jars.delete(payload['environment'] as string);
    return ok(null);
  }

  private captureClear(payload: Payload): Reply {
    const id = payload['environment'] as string;
    const name = payload['name'] as string | undefined;
    if (name) this.captured.get(id)?.delete(name);
    else this.captured.delete(id);
    return ok(this.capturedList(id));
  }

  private async oauth2TokenGet(payload: Payload): Promise<Reply> {
    const auth = payload['auth'] as AuthDto;
    if (!auth.tokenUrl || !auth.clientId) {
      return fail(ERROR_CODES.invalidRequest, 'Enter the OAuth 2.0 token URL and client id.');
    }
    await new Promise((resolve) => setTimeout(resolve, 400));
    return ok(this.newOAuth2Token(auth));
  }

  private oauth2TokenClear(payload: Payload): Reply {
    this.oauth2Tokens.delete(this.oauth2Key(payload['auth'] as AuthDto));
    return ok(null);
  }

  private environmentClone(payload: Payload): Reply {
    const original = this.environments.get(payload['id'] as string);
    if (!original) return fail(ERROR_CODES.notFound, 'Environment not found.');
    const copy = { ...structuredClone(original), name: `${original.name} copy` };
    let id = `${slug(copy.name)}.yaml`;
    for (let n = 2; this.environments.has(id); n++) id = `${slug(copy.name)}-${n}.yaml`;
    this.environments.set(id, copy);
    return ok({ id, environment: structuredClone(copy) });
  }

  private environmentDelete(payload: Payload): Reply {
    const id = payload['id'] as string;
    this.environments.delete(id);
    this.jars.delete(id);
    this.captured.delete(id);
    if (this.activeEnvironment === id) this.activeEnvironment = null;
    return ok(null);
  }

  private environmentSelect(payload: Payload): Reply {
    this.activeEnvironment = (payload['id'] as string | null) ?? null;
    return ok(null);
  }

  private requestViewFile(payload: Payload): Reply {
    const path = payload['path'] as OptionalText;
    const dto = path ? this.files.get(path) : (payload['request'] as RequestDto);
    return dto ? ok(this.yaml(dto)) : fail(ERROR_CODES.notFound, 'File not found.');
  }

  private requestLoad(payload: Payload): Reply {
    const file = this.files.get(payload['path'] as string);
    return file ? ok(structuredClone(file)) : fail(ERROR_CODES.notFound, 'File not found.');
  }

  private requestCreate(payload: Payload): Reply {
    const folder = payload['folder'] as string;
    const dto = this.clean(payload['request'] as RequestDto);
    if (!dto.name) return fail(ERROR_CODES.invalidRequest, 'The request needs a name.');
    const path = this.freePath(folder, dto.name);
    this.files.set(path, dto);
    return ok({ path, request: structuredClone(dto) });
  }

  private requestSave(payload: Payload): Reply {
    let path = payload['path'] as string;
    const dto = this.clean(payload['request'] as RequestDto);
    if (!dto.name) return fail(ERROR_CODES.invalidRequest, 'The request needs a name.');
    const previous = this.files.get(path);
    const folder = path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '';
    const stem = path.slice(path.lastIndexOf('/') + 1).replace(/\.ya?ml$/, '');
    this.files.set(path, dto);
    if (previous && previous.name !== dto.name && stem === slug(previous.name)) {
      const target = this.freePath(folder, dto.name, path);
      this.files.delete(path);
      this.files.set(target, dto);
      this.moveHistory(path, target);
      path = target;
    }
    return ok({ path, request: structuredClone(dto) });
  }

  private folderCreate(payload: Payload): Reply {
    const parent = payload['parent'] as string;
    const name = ((payload['name'] as string) ?? '').trim();
    if (!name || /[\\/<>:"|?*]/.test(name) || name.startsWith('.')) {
      return fail(ERROR_CODES.invalidPath, `'${name}' is not a valid folder name.`);
    }
    const path = parent ? `${parent}/${name}` : name;
    if (this.exists(path)) return fail(ERROR_CODES.alreadyExists, `'${path}' already exists.`);
    this.folders.add(path);
    return ok({ path });
  }

  private folderRename(payload: Payload): Reply {
    const path = payload['path'] as string;
    const name = ((payload['name'] as string) ?? '').trim();
    if (!name || /[\\/<>:"|?*]/.test(name) || name.startsWith('.')) {
      return fail(ERROR_CODES.invalidPath, `'${name}' is not a valid folder name.`);
    }
    const target = join(parentOf(path), name);
    if (target === path) return ok({ path });
    if (this.exists(target)) return fail(ERROR_CODES.alreadyExists, `'${target}' already exists.`);
    this.relocateFolder(path, target);
    return ok({ path: target });
  }

  private folderMove(payload: Payload): Reply {
    const path = payload['path'] as string;
    const parent = payload['parent'] as string;
    if (parent === parentOf(path)) return ok({ path });
    if (isWithin(parent, path)) {
      return fail(ERROR_CODES.invalidPath, `'${path}' can't be moved into itself.`);
    }
    const target = join(parent, nameOf(path));
    if (this.exists(target)) return fail(ERROR_CODES.alreadyExists, `'${target}' already exists.`);
    this.relocateFolder(path, target);
    return ok({ path: target });
  }

  private requestMove(payload: Payload): Reply {
    const path = payload['path'] as string;
    const folder = payload['folder'] as string;
    const dto = this.files.get(path);
    if (!dto) return fail(ERROR_CODES.notFound, `The request file '${path}' does not exist.`);
    const target = join(folder, nameOf(path));
    if (target === path) return ok({ path });
    if (this.exists(target)) return fail(ERROR_CODES.alreadyExists, `'${target}' already exists.`);
    this.files.delete(path);
    this.files.set(target, dto);
    this.moveHistory(path, target);
    return ok({ path: target });
  }

  private requestDuplicate(payload: Payload): Reply {
    const path = payload['path'] as string;
    const dto = this.files.get(path);
    if (!dto) return fail(ERROR_CODES.notFound, `The request file '${path}' does not exist.`);
    const copy = { ...structuredClone(dto), name: `${dto.name} copy` };
    const target = this.freePath(parentOf(path), copy.name);
    this.files.set(target, copy);
    return ok({ path: target, request: structuredClone(copy) });
  }

  private folderDuplicate(payload: Payload): Reply {
    const path = payload['path'] as string;
    if (!this.folders.has(path))
      return fail(ERROR_CODES.notFound, `The folder '${path}' does not exist.`);
    let target = `${path} copy`;
    for (let n = 2; this.exists(target); n++) target = `${path} copy ${n}`;
    const copyPath = (p: string) => target + p.slice(path.length);
    for (const folder of [...this.folders].filter((f) => isWithin(f, path)))
      this.folders.add(copyPath(folder));
    for (const [file, dto] of [...this.files].filter(([f]) => isWithin(f, path)))
      this.files.set(copyPath(file), structuredClone(dto));
    for (const [plan, yaml] of [...this.runPlans].filter(([p]) => isWithin(p, path)))
      this.runPlans.set(copyPath(plan), yaml);
    return ok({ path: target });
  }

  private sharingSet(payload: Payload): Reply {
    const path = payload['path'] as string;
    const localOnly = payload['localOnly'] as boolean;
    const exists =
      this.files.has(path) ||
      this.runPlans.has(path) ||
      (path.startsWith('environments/') && this.environments.has(path.slice(13)));
    if (!exists) return fail(ERROR_CODES.notFound, `The file '${path}' does not exist.`);
    if (localOnly) this.localOnly.add(path);
    else this.localOnly.delete(path);
    return ok({ path, localOnly });
  }

  private requestDelete(payload: Payload): Reply {
    const path = payload['path'] as string;
    if (!this.files.delete(path))
      return fail(ERROR_CODES.notFound, `The request file '${path}' does not exist.`);
    this.history.delete(path);
    return ok(null);
  }

  private historyGet(payload: Payload): Reply {
    const found = this.history
      .get(payload['path'] as string)
      ?.find((h) => h.entry.id === payload['id']);
    return found
      ? ok(structuredClone(found))
      : fail(ERROR_CODES.notFound, 'That response is no longer kept in the history.');
  }

  private historyDelete(payload: Payload): Reply {
    const path = payload['path'] as string;
    const id = payload['id'] as OptionalText;
    const left = id ? (this.history.get(path) ?? []).filter((h) => h.entry.id !== id) : [];
    if (left.length) this.history.set(path, left);
    else this.history.delete(path);
    return ok(left.map((h) => h.entry));
  }

  private folderSettingsLoad(payload: Payload): Reply {
    const path = payload['path'] as string;
    if (path !== REQUESTS_FOLDER && !this.folders.has(path))
      return fail(ERROR_CODES.notFound, `The folder '${path}' does not exist.`);
    return ok(structuredClone(this.folderSettings.get(path) ?? EMPTY_FOLDER_SETTINGS));
  }

  private folderSettingsSave(payload: Payload): Reply {
    const path = payload['path'] as string;
    if (path !== REQUESTS_FOLDER && !this.folders.has(path))
      return fail(ERROR_CODES.notFound, `The folder '${path}' does not exist.`);
    const given = payload['settings'] as FolderSettingsDto;
    const settings: FolderSettingsDto = {
      headers: given.headers
        .filter((h) => h.key || h.value)
        .map((h) => ({ ...h, key: h.key.trim() })),
      auth: given.auth,
      variables: (given.variables ?? [])
        .filter((v) => v.key || v.value)
        .map((v) => ({ ...v, key: v.key.trim() })),
    };
    const names = settings.headers.map((h) => h.key.toLowerCase());
    if (names.some((name, i) => names.indexOf(name) !== i))
      return fail(ERROR_CODES.invalidRequest, 'A header is defined more than once.');
    const variableNames = settings.variables!.map((v) => v.key);
    if (variableNames.some((name) => !/^[^{}\s]+$/.test(name)))
      return fail(
        ERROR_CODES.invalidRequest,
        'Every variable needs a name without spaces or braces.',
      );
    if (variableNames.some((name, i) => variableNames.indexOf(name) !== i))
      return fail(ERROR_CODES.invalidRequest, 'A variable is defined more than once.');
    if (!settings.headers.length && settings.auth.type === 'inherit' && !settings.variables!.length)
      this.folderSettings.delete(path);
    else this.folderSettings.set(path, structuredClone(settings));
    return ok(settings);
  }

  private folderDelete(payload: Payload): Reply {
    const path = payload['path'] as string;
    for (const kept of [this.folderSettings, this.folders, this.files, this.history]) {
      deleteWithin(kept, path);
    }
    for (const plan of [...this.runPlans.keys()].filter((p) => isWithin(p, path))) {
      this.runPlans.delete(plan);
      for (const [runId, run] of this.runs) if (run.path === plan) this.runs.delete(runId);
    }
    return ok(null);
  }

  private runPlanList(payload: Payload): Reply {
    const path = payload['path'] as string;
    return ok(
      [...this.runPlans]
        .sort(([a], [b]) => a.localeCompare(b))
        .map(([planPath, yaml]) => ({
          path: planPath,
          name: /^name:\s*(.+)$/m.exec(yaml)?.[1] ?? null,
          error: null,
          localOnly: this.localOnly.has(planPath),
          scheduled: !!this.schedules.get(planPath)?.enabled,
        })),
    );
  }

  private runPlanOpen(payload: Payload): Reply {
    const path = payload['path'] as string;
    const yaml = this.runPlans.get(path);
    return yaml === undefined
      ? fail(ERROR_CODES.notFound, 'The run plan does not exist.')
      : ok(planDocument(path, yaml));
  }

  private runPlanSave(payload: Payload): Reply {
    const path = payload['path'] as string;
    const yaml = payload['yaml'] as string;
    const planName = (text: string | undefined) => /^name:\s*(.+)$/m.exec(text ?? '')?.[1]?.trim();
    const previous = planName(this.runPlans.get(path));
    const renamed = planName(yaml);
    const slash = path.lastIndexOf('/');
    const folder = path.slice(0, slash + 1);
    const extension = /\.run\.ya?ml$/i.exec(path)?.[0] ?? '.run.yaml';
    const stem = path.slice(slash + 1, path.length - extension.length);
    let savedPath = path;
    if (previous && renamed && stem === slug(previous, 'plan') && slug(renamed, 'plan') !== stem) {
      savedPath = `${folder}${slug(renamed, 'plan')}${extension}`;
      for (let n = 2; this.runPlans.has(savedPath); n++) {
        savedPath = `${folder}${slug(renamed, 'plan')}-${n}${extension}`;
      }
      this.runPlans.delete(path);
      for (const run of this.runs.values()) if (run.path === path) run.path = savedPath;
    }
    this.runPlans.set(savedPath, yaml);
    return ok({ ...planDocument(path, yaml), path: savedPath });
  }

  private runPlanMove(payload: Payload): Reply {
    const path = payload['path'] as string;
    const yaml = this.runPlans.get(path);
    if (yaml === undefined) return fail(ERROR_CODES.notFound, 'The run plan does not exist.');
    const target = join(payload['folder'] as string, nameOf(path));
    if (target === path) return ok({ path });
    if (this.exists(target)) return fail(ERROR_CODES.alreadyExists, `'${target}' already exists.`);
    this.runPlans.delete(path);
    this.runPlans.set(target, yaml);
    for (const run of this.runs.values()) if (run.path === path) run.path = target;
    if (this.localOnly.delete(path)) this.localOnly.add(target);
    return ok({ path: target });
  }

  private runPlanDelete(payload: Payload): Reply {
    const path = payload['path'] as string;
    if (!this.runPlans.delete(path)) {
      return fail(ERROR_CODES.notFound, 'The run plan does not exist.');
    }
    for (const [runId, run] of this.runs) if (run.path === path) this.runs.delete(runId);
    this.schedules.delete(path);
    return ok(null);
  }

  private runScheduleGet(payload: Payload): Reply {
    const path = payload['path'] as string;
    return ok(this.schedules.get(path) ?? null);
  }

  private runScheduleSet(payload: Payload): Reply {
    const path = payload['path'] as string;
    const schedule = payload['schedule'] as RunScheduleDto | null;
    if (!schedule) {
      this.schedules.delete(path);
      return ok(null);
    }
    if (!this.runPlans.has(path)) return fail(ERROR_CODES.notFound, 'The run plan does not exist.');
    const saved = { ...schedule, nextRun: null };
    this.schedules.set(path, saved);
    return ok(saved);
  }

  private runStart(payload: Payload): Reply {
    const path = payload['path'] as string;
    const yaml = this.runPlans.get(path);
    if (yaml === undefined) return fail(ERROR_CODES.notFound, 'The run plan does not exist.');
    const problem = planDocument(path, yaml).error;
    if (problem) return fail(ERROR_CODES.invalidFile, problem);
    const threads = Number(/threads:\s*(\d+)/.exec(yaml)?.[1] ?? 1);
    if (threads > 200 && !payload['confirmLarge']) {
      return fail(
        ERROR_CODES.confirmationRequired,
        `This run starts ${threads} threads, which is a lot for a desktop app.`,
      );
    }
    const runId = `run-${this.runs.size + 1}`;
    const name = /^name:\s*(.+)$/m.exec(yaml)?.[1] ?? path;
    this.runs.set(runId, { path, name, startedAt: Date.now(), endedAt: null });
    return ok({ runId });
  }

  private runCancel(payload: Payload): Reply {
    const run = this.runs.get(payload['runId'] as string);
    if (!run) return fail('run_not_found', 'There is no such run.');
    run.endedAt ??= Date.now();
    return ok(null);
  }

  private runProgress(payload: Payload): Reply {
    const run = this.runs.get(payload['runId'] as string);
    return run
      ? ok(this.simulateRun(payload['runId'] as string, run))
      : fail('run_not_found', 'There is no such run.');
  }

  private runSamples(payload: Payload): Reply {
    const runId = payload['runId'] as string;
    const run = this.runs.get(runId);
    if (!run) return fail('run_not_found', 'There is no such run.');
    const sent = this.simulateRun(runId, run).total.samples;
    const log = Array.from({ length: Math.min(sent, 10_000) }, (_, i) => this.simulateSample(i));
    const matching = payload['failedOnly'] ? log.filter((s) => s.error) : log;
    const offset = Math.min(Math.max(0, payload['offset'] as number), matching.length);
    const limit = Math.min(Math.max(1, payload['limit'] as number), 500);
    return ok({
      offset,
      matching: matching.length,
      logged: log.length,
      sent,
      samples: matching.slice(offset, offset + limit),
    } satisfies RunSamplesPageDto);
  }

  private runDelete(payload: Payload): Reply {
    const runIds = (payload['runIds'] as string[] | undefined) ?? [];
    if (!runIds.length) return fail('invalid_request', 'Choose the runs to delete.');
    for (const runId of runIds) {
      const run = this.runs.get(runId);
      if (run && this.simulateRun(runId, run).state === 'running')
        return fail('invalid_request', 'Stop the run before deleting it.');
    }
    const missing = runIds.filter((runId) => !this.runs.delete(runId));
    return missing.length ? fail('run_not_found', 'There is no such run.') : ok(null);
  }

  private runClear(payload: Payload): Reply {
    const path = payload['path'] as string;
    const runs = [...this.runs].filter(([, run]) => run.path === path);
    if (runs.some(([id, run]) => this.simulateRun(id, run).state === 'running'))
      return fail('invalid_request', 'Stop the run of this plan before clearing its history.');
    for (const [id] of runs) this.runs.delete(id);
    return ok(null);
  }

  private runList(payload: Payload): Reply {
    const path = payload['path'] as string;
    return ok(
      [...this.runs]
        .filter(([, run]) => run.path === path && Date.now() - run.startedAt >= MockBackend.RUN_MS)
        .reverse()
        .map(([id, run]) => summarizeRun(this.simulateRun(id, run))),
    );
  }

  private runCompare(payload: Payload): Reply {
    const ids = [payload['baselineRunId'] as string, payload['runId'] as string];
    if (!ids[0] || !ids[1] || ids[0] === ids[1])
      return fail('invalid_request', 'Choose two different runs to compare.');
    const results: RunResultDto[] = [];
    for (const id of ids) {
      const run = this.runs.get(id);
      if (!run) return fail('run_not_found', 'There is no such run.');
      const result = this.simulateRun(id, run);
      if (result.state === 'running')
        return fail('invalid_request', 'Wait for the run to finish before comparing it.');
      results.push(result);
    }
    return ok(compareRuns(results[0], results[1]));
  }

  /** OAuth 2.0 tokens by environment and settings, like the host's cache (but in memory). */
  private readonly oauth2Tokens = new Map<string, OAuth2TokenDto>();

  private oauth2Key(auth: AuthDto): string {
    return [
      this.activeEnvironment ?? '',
      auth.grant,
      auth.tokenUrl,
      auth.clientId,
      auth.scope,
    ].join('\n');
  }

  private newOAuth2Token(auth: AuthDto): OAuth2TokenDto {
    const now = Date.now();
    const token: OAuth2TokenDto = {
      obtained: new Date(now).toISOString(),
      expires: new Date(now + 3600_000).toISOString(),
      expired: false,
      refreshable: auth.grant === 'authorizationCode',
      scope: auth.scope ?? '',
    };
    this.oauth2Tokens.set(this.oauth2Key(auth), token);
    return token;
  }

  /**
   * Pretends to send a request: after a short delay it answers with an echo of what would be
   * sent. Like the host, it resolves variables from the selected environment and refuses
   * requests with undefined ones.
   */
  private async send(
    id: string,
    unresolved: RequestDto,
    path: string | null,
    folder: string | null,
  ): Promise<Reply> {
    const inherited = this.inherited(path ? parentOf(path) : (folder ?? ''));
    const dto = resolveRequest(
      withFolderDefaults(unresolved, inherited),
      this.variableResolver(inherited),
    );

    const problem = this.sendProblem(dto);
    if (problem) return problem;

    const { auth } = dto;
    const url = httpUrl(dto.url.trim());
    if (!url) {
      return fail(
        ERROR_CODES.invalidRequest,
        `'${dto.url.trim()}' is not a valid http or https URL.`,
      );
    }
    for (const param of enabledRows(dto.params)) url.searchParams.append(param.key, param.value);
    if (apiKeyPlace(auth) === 'query' && !url.searchParams.has(auth.key!)) {
      url.searchParams.append(auth.key!, auth.value ?? '');
    }

    const started = performance.now();
    if (await this.waitForResponse(id)) {
      return fail(ERROR_CODES.cancelled, 'The request was cancelled.');
    }

    const headers = enabledRows(dto.headers).map((h) => ({ key: h.key, value: h.value }));
    // Like the host, auth only adds a header the request doesn't set itself.
    const authHeader = authHeaderOf(auth);
    if (authHeader && !headers.some(named(authHeader.key))) headers.push(authHeader);
    const jar = this.useCookieJar(url.hostname);

    const body = JSON.stringify({
      preview: 'Browser preview: nothing was sent. This is what the host would send.',
      method: dto.method,
      url: url.toString(),
      headers: Object.fromEntries(headers.map((h) => [h.key, h.value])),
      auth: auth.type,
      body: dto.body.type === 'none' ? null : (dto.body.fields ?? dto.body.content),
    });
    const responseHeaders = [
      { key: 'Content-Type', value: 'application/json; charset=utf-8' },
      { key: 'Content-Length', value: String(new TextEncoder().encode(body).length) },
      SESSION_COOKIE_HEADER,
    ];
    const captures = dto.captures?.length
      ? dto.captures.map((c) => this.capture(c, responseHeaders, body))
      : null;
    const durationMs = Math.round(performance.now() - started);
    const segment = url.pathname.split('/').filter(Boolean).pop() ?? 'response';
    const fileName = segment.includes('.') ? segment : `${segment}.json`;
    this.bodies.set(id, fileName);
    const response = {
      status: 200,
      statusText: 'OK',
      headers: responseHeaders,
      contentType: 'application/json',
      body,
      bodyEncoding: 'text',
      size: new TextEncoder().encode(body).length,
      truncated: false,
      durationMs,
      fileName,
      timings: {
        dns: 2.4,
        connect: 6.1,
        tls: url.protocol === 'https:' ? 21.7 : null,
        wait: Math.max(durationMs - 40, 1),
        download: 3.2,
      },
      redirects: [],
      sent: {
        method: dto.method,
        url: maskedUrl(url, auth),
        headers: sentHeaders(url, headers, jar, auth),
        parts: sentParts(dto.body),
      },
      cookies: [
        {
          name: 'preview-session',
          value: 'abc123',
          path: '/',
          secure: false,
          httpOnly: true,
        },
      ],
      captures,
    } satisfies ResponseDto;
    return ok(this.recordHistory(path, dto.method, { ...response, ...sampleImage(url) }));
  }

  /** Why a resolved request can't be sent, if so; gets the OAuth 2.0 token it needs otherwise. */
  private sendProblem(dto: RequestDto): Reply | null {
    const { auth } = dto;
    if (auth.type === 'oauth2' && !this.oauth2Tokens.has(this.oauth2Key(auth))) {
      if (auth.grant === 'authorizationCode') {
        return fail(
          'oauth2.sign_in_required',
          "There is no OAuth 2.0 access token yet: use 'Get new token' on the Auth tab to sign in.",
        );
      }
      this.newOAuth2Token(auth);
    }
    const missing = missingVariables(dto);
    if (!missing.length) return null;
    return fail(
      ERROR_CODES.invalidRequest,
      `The request uses variables that aren't defined: ${missing.join(', ')}. ` +
        (this.activeEnvironment ? 'Add them to the environment.' : 'No environment is selected.'),
    );
  }

  /**
   * Replaces `{{variables}}` with the selected environment's values, the folders' and, generated
   * as they are used, the built-in ones; those that aren't defined stay as written.
   */
  private variableResolver(inherited: InheritedSettingsDto): Resolve {
    const variables = this.variables();
    // Folder variables are defaults: the environment's win. Roughly like the host, they may use
    // environment variables and folder variables listed before them.
    for (const v of inherited.variables.filter((v) => !variables.has(v.name))) {
      variables.set(
        v.name,
        v.value.replace(VARIABLE_PATTERN, (match, name: string) => variables.get(name) ?? match),
      );
    }
    // Built-in variables, roughly as the host generates them (one value per reference and send).
    const now = new Date();
    const builtIn: Record<string, () => string> = {
      $uuid: () => crypto.randomUUID(),
      $timestamp: () => String(Math.floor(now.getTime() / 1000)),
      $isoTimestamp: () => now.toISOString(),
      $randomInt: () => String(Math.floor(Math.random() * 1001)),
    };
    const generated = (name: string) => {
      if (!variables.has(name) && Object.hasOwn(builtIn, name))
        variables.set(name, builtIn[name]());
      return variables.get(name);
    };
    return (text) =>
      (text ?? '').replace(VARIABLE_PATTERN, (match, name: string) => generated(name) ?? match);
  }

  /** Takes as long as a response might; whether the send was cancelled meanwhile. */
  private async waitForResponse(id: string): Promise<boolean> {
    const cancelled = await new Promise<boolean>((resolve) => {
      const timer = setTimeout(() => resolve(false), 300 + Math.random() * 500);
      this.sends.set(id, () => {
        clearTimeout(timer);
        resolve(true);
      });
    });
    this.sends.delete(id);
    return cancelled;
  }

  /** The cookies to send, when the environment keeps them; the response's is kept for the next send. */
  private useCookieJar(domain: string): CookieDto[] {
    const id = this.activeEnvironment;
    if (!id || !this.environments.get(id)?.cookieJar) return [];
    const jar = this.jars.get(id) ?? [];
    if (!jar.some((c) => c.name === 'preview-session')) {
      this.jars.set(id, [
        ...jar,
        {
          name: 'preview-session',
          value: 'abc123',
          domain,
          path: '/',
          secure: false,
          httpOnly: true,
        },
      ]);
    }
    return jar;
  }

  /** Keeps a response in a request's history, like the host; returns it with its entry id. */
  private recordHistory(path: string | null, method: string, response: ResponseDto): ResponseDto {
    if (!path || !this.files.has(path) || !this.historySettings.enabled) return response;
    const id = `preview-${++this.historyCount}`;
    const kept: ResponseDto = {
      ...structuredClone(response),
      headers: response.headers.map((h) =>
        /^set-cookie$/i.test(h.key) ? { ...h, value: h.value.replace(/=[^;]*/, '=••••••') } : h,
      ),
      cookies: response.cookies?.map((c) => ({ ...c, value: '••••••' })),
      historyId: null,
    };
    const entry = {
      id,
      sentAt: new Date().toISOString(),
      method,
      url: response.sent?.url ?? '',
      status: response.status,
      statusText: response.statusText,
      durationMs: response.durationMs,
      size: response.size,
      contentType: response.contentType,
    };
    const entries = [{ entry, response: kept }, ...(this.history.get(path) ?? [])];
    this.history.set(path, entries.slice(0, this.historySettings.maxEntries));
    return { ...response, historyId: id };
  }

  private capturedList(id: string): CapturedValueDto[] {
    return [...(this.captured.get(id) ?? [])]
      .sort(([a], [b]) => Number(a > b) - Number(a < b))
      .map(([name, value]) => ({ name, value }));
  }

  /** A simplified version of the host's capture rules: `header:Name` and `$.a.b[0]` paths. */
  private capture(
    rule: CaptureDto,
    headers: { key: string; value: string }[],
    body: string,
  ): CaptureResultDto {
    const result = (value: string | null, error?: string): CaptureResultDto => ({
      ...rule,
      value,
      error: error ?? null,
    });
    const expression = rule.expression.trim();
    let value: unknown;
    if (/^header:/i.test(expression)) {
      const name = expression.slice(7).trim().toLowerCase();
      value = headers.find((h) => h.key.toLowerCase() === name)?.value;
    } else if (expression.startsWith('$')) {
      value = JSON.parse(body);
      for (const [, key, index] of expression.slice(1).matchAll(/\.([^.[]+)|\[(\d+)\]/g)) {
        value = (value as Record<string, unknown> | null)?.[key ?? Number(index)];
      }
    } else {
      return result(null, `'${expression}' is neither a JSONPath nor a header.`);
    }
    if (value === undefined || value === null) {
      return result(null, `${expression} matches nothing in the response.`);
    }
    if (!this.activeEnvironment) {
      return result(null, 'Not stored: no environment is selected.');
    }
    const text = typeof value === 'string' ? value : JSON.stringify(value);
    const values = this.captured.get(this.activeEnvironment) ?? new Map<string, string>();
    values.set(rule.variable, text);
    this.captured.set(this.activeEnvironment, values);
    return result(text);
  }

  /** The selected environment's values, with references between variables expanded. */
  private variables(): Map<string, string> {
    const env = this.activeEnvironment ? this.environments.get(this.activeEnvironment) : null;
    const raw = new Map(
      (env?.variables ?? []).filter((v) => v.value).map((v) => [v.name, v.value]),
    );
    for (const [name, value] of this.captured.get(this.activeEnvironment ?? '') ?? []) {
      raw.set(name, value);
    }
    // Workspace globals apply below the environment's values.
    for (const v of this.globals) if (v.value && !raw.has(v.name)) raw.set(v.name, v.value);
    const resolved = new Map<string, string>();
    const resolve = (name: string, seen: Set<string>): string | undefined => {
      if (resolved.has(name)) return resolved.get(name);
      const value = raw.get(name);
      if (value === undefined || seen.has(name)) return undefined;
      const result = value.replace(
        VARIABLE_PATTERN,
        (match, inner: string) => resolve(inner, new Set([...seen, name])) ?? match,
      );
      resolved.set(name, result);
      return result;
    };
    for (const name of raw.keys()) resolve(name, new Set());
    return resolved;
  }

  private moveHistory(path: string, target: string): void {
    for (const [file, entries] of [...this.history].filter(([f]) => isWithin(f, path))) {
      this.history.delete(file);
      this.history.set(target + file.slice(path.length), entries);
    }
  }

  /** What everything directly inside `folder` inherits from it and the folders above. */
  private inherited(folder: string): InheritedSettingsDto {
    const result: InheritedSettingsDto = {
      headers: [],
      auth: { type: 'none' },
      authFolder: null,
      variables: [],
    };
    if (!isWithin(folder, REQUESTS_FOLDER)) return result;
    const segments = folder.split('/');
    for (let i = 1; i <= segments.length; i++) {
      const path = segments.slice(0, i).join('/');
      const settings = this.folderSettings.get(path);
      if (!settings) continue;
      for (const header of settings.headers.filter((h) => h.enabled && h.key)) {
        result.headers = result.headers.filter(
          (h) => h.key.toLowerCase() !== header.key.toLowerCase(),
        );
        result.headers.push({ key: header.key, value: header.value, folder: path });
      }
      if (settings.auth.type !== 'inherit') {
        result.auth = structuredClone(settings.auth);
        result.authFolder = path;
      }
      for (const variable of (settings.variables ?? []).filter((v) => v.enabled && v.key)) {
        result.variables = result.variables.filter((v) => v.name !== variable.key);
        result.variables.push({ name: variable.key, value: variable.value, folder: path });
      }
    }
    return result;
  }

  private relocateFolder(path: string, target: string): void {
    const move = (p: string) => target + p.slice(path.length);
    for (const [folder, settings] of [...this.folderSettings].filter(([f]) => isWithin(f, path))) {
      this.folderSettings.delete(folder);
      this.folderSettings.set(move(folder), settings);
    }
    this.moveHistory(path, target);
    for (const folder of [...this.folders].filter((f) => isWithin(f, path))) {
      this.folders.delete(folder);
      this.folders.add(move(folder));
    }
    for (const [file, dto] of [...this.files].filter(([f]) => isWithin(f, path))) {
      this.files.delete(file);
      this.files.set(move(file), dto);
    }
    for (const [plan, yaml] of [...this.runPlans].filter(([p]) => isWithin(p, path))) {
      this.runPlans.delete(plan);
      this.runPlans.set(move(plan), yaml);
      for (const run of this.runs.values()) if (run.path === plan) run.path = move(plan);
    }
  }

  private exists(path: string): boolean {
    const lower = path.toLowerCase();
    return [...this.folders, ...this.files.keys(), ...this.runPlans.keys()].some(
      (p) => p.toLowerCase() === lower,
    );
  }

  /** A rough YAML rendering of a request, standing in for the host's request file format. */
  private yaml(dto: RequestDto): string {
    const quote = (text: string) => (/^[\w./:{}$-]*$/.test(text) ? text : JSON.stringify(text));
    const lines = [`name: ${quote(dto.name)}`, `method: ${dto.method}`, `url: ${quote(dto.url)}`];
    for (const [key, rows] of [
      ['params', dto.params],
      ['headers', dto.headers],
    ] as const) {
      const filled = rows.filter((r) => r.key);
      if (filled.length) lines.push(`${key}:`);
      for (const r of filled) lines.push(`  ${quote(r.key)}: ${quote(r.value)}`);
    }
    if (dto.auth.type !== 'inherit') lines.push('auth:', `  type: ${dto.auth.type}`);
    if (dto.body.type !== 'none') {
      lines.push('body:', `  type: ${dto.body.type}`);
      if (dto.body.content)
        lines.push('  content: |', ...dto.body.content.split('\n').map((l) => `    ${l}`));
    }
    return lines.join('\n') + '\n';
  }

  private clean(dto: RequestDto): RequestDto {
    const rows = (list: RequestDto['params']) => list.filter((r) => r.key || r.value);
    return {
      ...structuredClone(dto),
      name: dto.name.trim(),
      params: rows(dto.params),
      headers: rows(dto.headers),
    };
  }

  private freePath(folder: string, name: string, current?: string): string {
    for (let attempt = 1; ; attempt++) {
      const file = `${slug(name)}${attempt > 1 ? `-${attempt}` : ''}.yaml`;
      const path = folder ? `${folder}/${file}` : file;
      if (path === current || !this.files.has(path)) return path;
    }
  }

  /** Roughly the host's quick open: every word must appear, give or take typos, in the name, path or URL. */
  private quickOpen(query: string): QuickOpenItemDto[] {
    const terms = query.split(' ').filter(Boolean);
    const items: { score: number; item: QuickOpenItemDto }[] = [];
    for (const [path, dto] of [...this.files].sort(([a], [b]) => a.localeCompare(b))) {
      const item: QuickOpenItemDto = {
        path,
        name: dto.name,
        method: dto.method,
        url: dto.url,
        nameMatches: [],
        pathMatches: [],
        urlMatches: [],
      };
      let score = 0;
      const matched = terms.every((term) => {
        if (term.toUpperCase() === dto.method) {
          score += 10;
          return true;
        }
        for (const [text, key] of [
          [dto.name, 'nameMatches'],
          [dto.url, 'urlMatches'],
          [path, 'pathMatches'],
        ] as const) {
          const [match] = typoMatches(term.toLowerCase(), text.toLowerCase());
          if (match) {
            for (let i = 0; i < match.length; i++) item[key].push(match.start + i);
            score += match.length * 10 - match.typos * 15;
            return true;
          }
        }
        return false;
      });
      if (matched) items.push({ score, item });
    }
    return items
      .sort((a, b) => b.score - a.score)
      .slice(0, 50)
      .map(({ item }) => ({
        ...item,
        nameMatches: [...new Set(item.nameMatches)].sort((a, b) => a - b),
        pathMatches: [...new Set(item.pathMatches)].sort((a, b) => a - b),
        urlMatches: [...new Set(item.urlMatches)].sort((a, b) => a - b),
      }));
  }

  /**
   * Roughly the host's workspace search, over the requests written out as JSON instead of YAML. Its
   * fuzzy search only forgives mistyped letters (not missing or extra ones) and doesn't rank the files.
   */
  private search(query: string, matchCase: boolean, fuzzy: boolean): WorkspaceSearchDto {
    const files: SearchFileDto[] = [];
    let matchCount = 0;
    if (!query) return { files, matchCount, truncated: false };
    const needle = matchCase ? query : query.toLowerCase();
    for (const [path, dto] of [...this.files].sort(([a], [b]) => a.localeCompare(b))) {
      const lines: SearchLineDto[] = [];
      JSON.stringify(dto, null, 2)
        .split('\n')
        .forEach((raw, index) => {
          const text = raw.trim();
          const haystack = matchCase ? text : text.toLowerCase();
          const ranges: SearchRangeDto[] = [];
          if (fuzzy) {
            ranges.push(
              ...typoMatches(needle, haystack).map(({ start, length }) => ({ start, length })),
            );
          } else {
            for (
              let at = haystack.indexOf(needle);
              at >= 0;
              at = haystack.indexOf(needle, at + needle.length)
            ) {
              ranges.push({ start: at, length: needle.length });
            }
          }
          if (ranges.length) lines.push({ line: index + 1, text, ranges });
          matchCount += ranges.length;
        });
      if (lines.length) files.push({ path, name: dto.name, method: dto.method, lines });
    }
    return { files, matchCount, truncated: false };
  }

  private workspace(): WorkspaceDto {
    const nodes = (folder: string): WorkspaceNodeDto[] => {
      const prefix = folder ? `${folder}/` : '';
      const direct = (p: string) => p.startsWith(prefix) && !p.slice(prefix.length).includes('/');
      const byPath = (a: { path: string }, b: { path: string }) => a.path.localeCompare(b.path);
      const folders = [...this.folders]
        .filter(direct)
        .map((path) => ({
          path,
          name: path.slice(prefix.length),
          kind: 'folder' as const,
          children: nodes(path),
        }))
        .sort(byPath);
      const files = [...this.files]
        .filter(([path]) => direct(path))
        .map(([path, dto]) => ({
          path,
          name: dto.name,
          kind: 'request' as const,
          method: dto.method,
          localOnly: this.localOnly.has(path),
        }))
        .sort(byPath);
      return [...folders, ...files];
    };
    return { name: 'my-api (browser preview)', root: this.root, nodes: nodes(REQUESTS_FOLDER) };
  }

  /**
   * The `index`th fake request of a simulated run: one in fifty fails, and one in ten is a PDF
   * report whose response was saved, as if the plan had `saveResponses`.
   */
  private simulateSample(index: number): RunSampleDto {
    const create = index % 2 === 1;
    const failed = index % 50 === 49;
    const succeeded = create ? 201 : 200;
    if (index % 10 === 4) {
      return {
        request: 'requests/users/get-report.yaml',
        thread: (index % 10) + 1,
        iteration: Math.floor(index / 10) + 1,
        atMs: index * 25,
        latencyMs: 120 + ((index * 37) % 200),
        status: 200,
        error: null,
        method: 'GET',
        url: `https://api.example.com/users/${index}/report`,
        dataRow: null,
        responsePreview: null,
        contentType: 'application/pdf',
        responseFile: `${index + 1}.pdf`,
      };
    }
    return {
      request: create ? 'requests/users/create-user.yaml' : 'requests/users/get-user.yaml',
      thread: (index % 10) + 1,
      iteration: Math.floor(index / 10) + 1,
      atMs: index * 25,
      latencyMs: 40 + ((index * 37) % 200),
      status: failed ? 500 : succeeded,
      error: failed ? 'HTTP 500' : null,
      method: create ? 'POST' : 'GET',
      url: create ? 'https://api.example.com/users' : `https://api.example.com/users/${index}`,
      dataRow: null,
      bodyFile: create
        ? `perf/bodies/create-user/${String((index >> 1) % 5).padStart(3, '0')}.json`
        : null,
      responsePreview: failed
        ? '{"error":"boom"}'
        : JSON.stringify({ id: index, name: `User ${index}` }, null, 2),
      contentType: 'application/json',
    };
  }

  /** Fake numbers that grow while the simulated run lasts, so the dashboard can be tried out. */
  private simulateRun(
    runId: string,
    run: { path: string; name: string; startedAt: number; endedAt: number | null },
  ): RunResultDto {
    const elapsed = Math.min((run.endedAt ?? Date.now()) - run.startedAt, MockBackend.RUN_MS);
    const finished = run.endedAt !== null || elapsed >= MockBackend.RUN_MS;
    let state: RunResultDto['state'] = 'running';
    if (run.endedAt !== null) state = 'cancelled';
    else if (finished) state = 'completed';
    const seconds = Math.floor(elapsed / 1000);
    const samples = Math.floor((elapsed / 1000) * 40);
    const errors = Math.floor(samples * 0.02);
    /** `scale` is the share of the samples, `slow` stretches the latencies. */
    const stats = (scale: number, slow = 1): RunStatsDto => ({
      samples: Math.floor(samples * scale),
      errors: Math.floor(errors * scale),
      errorPercent: samples ? 2 : 0,
      min: 12 * slow,
      average: 85 * slow,
      median: 70 * slow,
      p90: 160 * slow,
      p95: 210 * slow,
      p99: 380 * slow,
      max: 450 * slow,
      throughput: 40 * scale,
      bytesSent: samples * 200 * scale,
      bytesReceived: samples * 1500 * scale,
      statusCodes: { '200': Math.floor(samples * 0.98 * scale), '500': Math.floor(errors * scale) },
      errorReasons: errors ? { 'HTTP 500': Math.floor(errors * scale) } : {},
    });
    const total = stats(1);
    const thresholds = [
      { name: 'p95', limit: '500ms', actual: '210ms', passed: true },
      { name: 'errorRate', limit: '1%', actual: '2%', passed: false },
    ];
    return {
      runId,
      planPath: run.path,
      planName: run.name,
      state,
      startedAt: new Date(run.startedAt).toISOString(),
      elapsedMs: elapsed,
      threads: 10,
      activeThreads: finished ? 0 : 10,
      total,
      requests: [
        { request: 'requests/users/get-user.yaml', stats: stats(0.5, 0.6) },
        { request: 'requests/users/create-user.yaml', stats: stats(0.5) },
      ],
      timeline: Array.from({ length: seconds + 1 }, (_, second) => ({
        second,
        samples: Math.min(40, 16 + second * 12),
        errors: second % 3 === 2 ? 2 : 0,
        averageMs: 70 + ((second * 17) % 40),
      })),
      thresholds,
      passed: finished && run.endedAt === null ? thresholds.every((t) => t.passed) : null,
      failedSamples: errors
        ? [
            {
              request: 'requests/users/create-user.yaml',
              thread: 3,
              iteration: 4,
              atMs: 2500,
              latencyMs: 450,
              status: 500,
              error: 'HTTP 500',
              method: 'POST',
              url: 'https://api.example.com/users',
              dataRow: null,
              responsePreview: '{"error":"boom"}',
              bodyFile: 'perf/bodies/create-user/002.json',
            },
          ]
        : [],
      slowestSamples: samples
        ? [
            {
              request: 'requests/users/get-user.yaml',
              thread: 7,
              iteration: 2,
              atMs: 900,
              latencyMs: 270,
              status: 200,
              error: null,
              method: 'GET',
              url: 'https://api.example.com/users/42',
              dataRow: { userId: '42' },
              responsePreview: '{"id":42,"name":"Ada"}',
            },
          ]
        : [],
      message: null,
    };
  }
}

function planDocument(path: string, yaml: string): RunPlanDocumentDto {
  return {
    path,
    yaml,
    error: /^name:\s*\S/m.test(yaml) ? null : 'The plan needs a name.',
  };
}

/** Like the host: the folders' headers come first unless the request sets them, and their auth replaces `inherit`. */
function withFolderDefaults(dto: RequestDto, inherited: InheritedSettingsDto): RequestDto {
  const own = new Set(dto.headers.filter((h) => h.enabled).map((h) => h.key.toLowerCase()));
  return {
    ...dto,
    headers: [
      ...inherited.headers
        .filter((h) => !own.has(h.key.toLowerCase()))
        .map((h) => ({ key: h.key, value: h.value, enabled: true })),
      ...dto.headers,
    ],
    auth: dto.auth.type === 'inherit' ? inherited.auth : dto.auth,
  };
}

function resolveRequest(dto: RequestDto, resolve: Resolve): RequestDto {
  const resolveRow = <T extends { key: string; value: string }>(row: T): T => ({
    ...row,
    key: resolve(row.key),
    value: resolve(row.value),
  });
  return {
    ...dto,
    url: resolve(applyPathParams(dto, resolve)),
    params: dto.params.map(resolveRow),
    headers: dto.headers.map(resolveRow),
    auth: Object.fromEntries(
      Object.entries(dto.auth).map(([k, v]) => [k, k === 'type' ? v : resolve(v as string)]),
    ) as RequestDto['auth'],
    body: {
      ...dto.body,
      content: resolve(dto.body.content),
      variables: resolve(dto.body.variables),
      fields: dto.body.fields?.map((f) => ({
        ...f,
        name: resolve(f.name),
        value: resolve(f.value),
        contentType: resolve(f.contentType),
        fileName: resolve(f.fileName),
      })),
    },
  };
}

/** Path variables, roughly as the host applies them: whole `:name` segments with a value. */
function applyPathParams(dto: RequestDto, resolve: Resolve): string {
  return (dto.pathParams ?? [])
    .filter((p) => p.value)
    .reduce(
      (url, p) =>
        url.replace(
          new RegExp(`(?<=/):${p.key}(?=[/;.?#]|$)`, 'g'),
          encodeURIComponent(resolve(p.value)),
        ),
      dto.url,
    );
}

/** The variables a resolved request still refers to, so nothing defines them. */
function missingVariables({ url, params, headers, auth, body }: RequestDto): string[] {
  const text = [
    url,
    ...[...params, ...headers].filter((r) => r.enabled).flatMap((r) => [r.key, r.value]),
    auth.token,
    auth.username,
    auth.password,
    auth.key,
    auth.value,
    auth.tokenUrl,
    auth.clientId,
    auth.clientSecret,
    body.content,
    body.variables,
    ...(body.fields ?? [])
      .filter((f) => f.enabled)
      .flatMap((f) => [f.name, f.value, f.contentType, f.fileName]),
  ].join('\n');
  return [...new Set([...text.matchAll(VARIABLE_PATTERN)].map((m) => m[1]))].sort();
}

/** The http or https URL written in `text`, whose scheme may be missing. */
function httpUrl(text: string): URL | null {
  const url = URL.parse(text.includes('://') ? text : `http://${text}`);
  return url?.protocol === 'http:' || url?.protocol === 'https:' ? url : null;
}

const enabledRows = (rows: RequestDto['params']) => rows.filter((r) => r.enabled && r.key);

const named = (name: string) => (h: { key: string }) => h.key.toLowerCase() === name.toLowerCase();

/** Where the API key of `auth` goes; `null` when it isn't one. */
function apiKeyPlace(auth: AuthDto): AuthDto['in'] | null {
  return auth.type === 'apiKey' && auth.key ? (auth.in ?? 'header') : null;
}

function authHeaderOf(auth: AuthDto): { key: string; value: string } | null {
  if (apiKeyPlace(auth) === 'header') return { key: auth.key!, value: auth.value ?? '' };
  if (auth.type === 'basic') return { key: 'Authorization', value: 'Basic token' };
  if (auth.type === 'bearer' || auth.type === 'oauth2') {
    return { key: 'Authorization', value: 'Bearer token' };
  }
  return null;
}

/**
 * The request's headers as the host would report them: Host first, the handler's additions merged
 * into the request's own, and credentials hidden wherever they appear.
 */
function sentHeaders(
  url: URL,
  headers: { key: string; value: string }[],
  jar: CookieDto[],
  auth: AuthDto,
): { key: string; value: string }[] {
  const ownEncoding = headers.find(named('Accept-Encoding'));
  const own = (ownEncoding?.value ?? '')
    .split(',')
    .map((e) => e.trim())
    .filter(Boolean);
  const added = ['gzip', 'deflate', 'br'].filter((e) => !own.includes(e));
  const acceptEncoding = [...own, ...added].join(', ');
  const sent = [
    { key: 'Host', value: headers.find(named('Host'))?.value ?? url.host },
    ...headers
      .filter((h) => !named('Host')(h))
      .map((h) => (h === ownEncoding ? { ...h, value: acceptEncoding } : maskedHeader(h, auth))),
  ];
  if (!headers.some(named('User-Agent'))) sent.push({ key: 'User-Agent', value: 'Dynpost' });
  if (!ownEncoding) sent.push({ key: 'Accept-Encoding', value: acceptEncoding });
  if (jar.length) {
    sent.push({ key: 'Cookie', value: jar.map((c) => `${c.name}=${c.value}`).join('; ') });
  }
  return sent;
}

function maskedHeader(
  header: { key: string; value: string },
  auth: AuthDto,
): { key: string; value: string } {
  if (/^(proxy-)?authorization$/i.test(header.key)) {
    const [scheme, ...credentials] = header.value.split(' ');
    return { ...header, value: credentials.length ? `${scheme} ${MASK}` : MASK };
  }
  const isApiKey = apiKeyPlace(auth) === 'header' && named(auth.key!)(header);
  return isApiKey ? { ...header, value: MASK } : header;
}

function maskedUrl(url: URL, auth: AuthDto): string {
  const masked = new URL(url);
  if (apiKeyPlace(auth) === 'query') {
    const params = [...masked.searchParams].map(([k, v]) => [k, k === auth.key ? MASK : v]);
    masked.search = new URLSearchParams(params).toString();
  }
  return masked.toString();
}

/** The parts of a multipart body, as the host reports them; `null` for other bodies. */
function sentParts(body: RequestDto['body']) {
  if (body.type !== 'form' || !body.fields) return null;
  return body.fields
    .filter((f) => f.enabled && f.name)
    .map((f) =>
      f.kind === 'file'
        ? {
            name: f.name,
            fileName: f.fileName || (f.value.split(/[\\/]/).pop() ?? ''),
            contentType: f.contentType || 'application/octet-stream',
            size: 2048,
          }
        : {
            name: f.name,
            fileName: null,
            contentType: f.contentType || null,
            size: new TextEncoder().encode(f.value).length,
          },
    );
}

/** URLs ending in .svg or .png answer with a sample image, so the image preview can be tried. */
function sampleImage(url: URL): Partial<ResponseDto> {
  const image = /\.(svg|png)$/i.exec(url.pathname)?.[1].toLowerCase();
  if (!image) return {};
  const svg = image === 'svg';
  const contentType = svg ? 'image/svg+xml' : 'image/png';
  return {
    headers: [{ key: 'Content-Type', value: contentType }, SESSION_COOKIE_HEADER],
    contentType,
    body: svg ? MOCK_SVG : MOCK_PNG,
    bodyEncoding: svg ? 'text' : 'base64',
    size: svg ? MOCK_SVG.length : 148,
  };
}

function parentOf(path: string): string {
  return path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '';
}

function nameOf(path: string): string {
  return path.slice(path.lastIndexOf('/') + 1);
}

function join(folder: string, name: string): string {
  return folder ? `${folder}/${name}` : name;
}

function isWithin(path: string, folder: string): boolean {
  return path === folder || path.startsWith(`${folder}/`);
}

/** Deletes the entries at or below `folder`. */
function deleteWithin(entries: Map<string, unknown> | Set<string>, folder: string): void {
  for (const path of [...entries.keys()]) if (isWithin(path, folder)) entries.delete(path);
}

function slug(name: string, fallback = 'request'): string {
  const value = name
    .normalize('NFD')
    .replace(/\p{Mn}/gu, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
  return value || fallback;
}

/** A random token like the host's: 32 bytes as lower-case hex. */
function mockToken(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(32)), (b) =>
    b.toString(16).padStart(2, '0'),
  ).join('');
}

/**
 * Where `pattern` appears in `text` with at most the typos the host forgives (none for 1–3
 * characters, one for 4–6, two for longer), counting only mistyped letters; in order, not overlapping.
 */
function typoMatches(
  pattern: string,
  text: string,
): { start: number; length: number; typos: number }[] {
  let allowed = 2;
  if (pattern.length <= 3) allowed = 0;
  else if (pattern.length <= 6) allowed = 1;
  const found: { start: number; length: number; typos: number }[] = [];
  if (!pattern) return found;
  let start = 0;
  while (start + pattern.length <= text.length) {
    let typos = 0;
    for (let i = 0; i < pattern.length && typos <= allowed; i++) {
      if (text[start + i] !== pattern[i]) typos++;
    }
    if (typos <= allowed) {
      found.push({ start, length: pattern.length, typos });
      start += pattern.length;
    } else {
      start++;
    }
  }
  return found;
}

/** The history entry of a run, like the host's `RunSummaryDto.From`. */
function summarizeRun(result: RunResultDto): RunSummaryDto {
  return {
    runId: result.runId,
    planPath: result.planPath,
    planName: result.planName,
    state: result.state,
    startedAt: result.startedAt,
    elapsedMs: result.elapsedMs,
    passed: result.passed,
    samples: result.total.samples,
    errors: result.total.errors,
    errorPercent: result.total.errorPercent,
    p95: result.total.p95,
    throughput: result.total.throughput,
  };
}

/** The metrics `run.compare` reports: which way is better, and the noise tolerance (absolute, relative). */
const COMPARED_METRICS: [ComparedMetric, 'lower' | 'higher' | 'neutral', number, number][] = [
  ['samples', 'neutral', 0, 0],
  ['errorPercent', 'lower', 0.1, 0],
  ['average', 'lower', 0.5, 0.05],
  ['median', 'lower', 0.5, 0.05],
  ['p90', 'lower', 0.5, 0.05],
  ['p95', 'lower', 0.5, 0.05],
  ['p99', 'lower', 0.5, 0.05],
  ['max', 'lower', 0.5, 0.05],
  ['throughput', 'higher', 0.01, 0.05],
];

/** `change` as a percentage of `before`; `null` when there was nothing before. */
function percentChange(before: number, change: number): number | null {
  if (before === 0) return change === 0 ? 0 : null;
  return (100 * change) / before;
}

/** A comparison of two runs, like the host's `CompareRuns` (in less detail). */
function compareRuns(baseline: RunResultDto, current: RunResultDto): RunComparisonDto {
  const row = (
    key: string,
    name: string,
    before: RunStatsDto | undefined,
    after: RunStatsDto | undefined,
  ): ComparisonRowDto => ({
    key,
    name,
    inBaseline: !!before,
    inCurrent: !!after,
    metrics:
      before && after
        ? COMPARED_METRICS.map(([metric, direction, absolute, relative]) => {
            const change = after[metric] - before[metric];
            const changePercent = percentChange(before[metric], change);
            const significant =
              Math.abs(change) > absolute &&
              (relative <= 0 ||
                changePercent === null ||
                Math.abs(changePercent) >= 100 * relative);
            let verdict: 'same' | 'better' | 'worse' = 'same';
            if (significant && direction !== 'neutral') {
              verdict = change < 0 === (direction === 'lower') ? 'better' : 'worse';
            }
            return {
              metric,
              baseline: before[metric],
              current: after[metric],
              change,
              changePercent,
              verdict,
            };
          })
        : [],
  });
  const before = new Map(baseline.requests.map((r) => [r.request, r.stats]));
  const after = new Set(current.requests.map((r) => r.request));
  return {
    baseline: summarizeRun(baseline),
    current: summarizeRun(current),
    total: row('', 'Total', baseline.total, current.total),
    requests: [
      ...current.requests.map((r) => row(r.request, r.request, before.get(r.request), r.stats)),
      ...baseline.requests
        .filter((r) => !after.has(r.request))
        .map((r) => row(r.request, r.request, r.stats, undefined)),
    ],
    environments: [],
  };
}
