import {
  AuthDto,
  BridgeMessageType,
  DateFormat,
  KeyValueDto,
  QuickOpenItemDto,
  ResponseDto,
  RunComparisonDto,
  WorkspaceSearchDto,
} from '../models/messages';
import { MockBackend } from './mock-backend';

describe('MockBackend request.send', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  const row = (key: string, value: string): KeyValueDto => ({ key, value, enabled: true });

  async function send(
    url: string,
    headers: KeyValueDto[],
    auth: AuthDto = { type: 'none' },
  ): Promise<NonNullable<ResponseDto['sent']>> {
    const reply = new MockBackend().handle({
      id: '1',
      type: 'request.send',
      payload: {
        id: 'send-1',
        request: {
          name: 'Test',
          method: 'GET',
          url,
          params: [],
          headers,
          auth,
          body: { type: 'none', content: '' },
        },
      },
    });
    await vi.advanceTimersByTimeAsync(1000);
    const result = await reply;
    if (!result.ok) throw new Error(result.error.message);
    return (result.payload as ResponseDto).sent!;
  }

  it('reports Host first and adds User-Agent, Accept-Encoding and auth, hidden', async () => {
    const sent = await send('https://a.test/x', [], { type: 'bearer', token: 'abc' });

    expect(sent.headers).toEqual([
      { key: 'Host', value: 'a.test' },
      { key: 'Authorization', value: 'Bearer ••••••' },
      { key: 'User-Agent', value: 'Dynpost' },
      { key: 'Accept-Encoding', value: 'gzip, deflate, br' },
    ]);
  });

  it('keeps the Host, User-Agent and Accept-Encoding the request sets, once each', async () => {
    const sent = await send('https://127.0.0.1/x', [
      row('Host', 'api.example.com'),
      row('User-Agent', 'curl'),
      row('Accept-Encoding', 'gzip'),
    ]);

    expect(sent.headers).toEqual([
      { key: 'Host', value: 'api.example.com' },
      { key: 'User-Agent', value: 'curl' },
      { key: 'Accept-Encoding', value: 'gzip, deflate, br' },
    ]);
  });

  it('hides an API key the request sets itself, in a header or in the query', async () => {
    const inHeader = await send('https://a.test/x', [row('x-api-key', 'explicit-secret')], {
      type: 'apiKey',
      key: 'X-Api-Key',
      value: 'configured',
      in: 'header',
    });
    expect(inHeader.headers).toContainEqual({ key: 'x-api-key', value: '••••••' });
    expect(JSON.stringify(inHeader)).not.toContain('secret');

    const inQuery = await send('https://a.test/x?api_key=actual-secret&api_key=other', [], {
      type: 'apiKey',
      key: 'api_key',
      value: 'configured',
      in: 'query',
    });
    expect(new URL(inQuery.url).searchParams.getAll('api_key')).toEqual(['••••••', '••••••']);
  });
});

describe('MockBackend response history', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('keeps the responses of saved requests and follows them when they move', async () => {
    const backend = new MockBackend();
    const call = async (type: string, payload?: unknown) => {
      const reply = backend.handle({ id: '1', type, payload } as never);
      await vi.advanceTimersByTimeAsync(1000);
      const result = await reply;
      if (!result.ok) throw new Error(result.error.message);
      return result.payload as never;
    };
    await call('workspace.open', { path: '/preview' });
    const request = await call('request.load', { path: 'requests/health.yaml' });

    const sent: ResponseDto = await call('request.send', {
      id: 's1',
      request,
      path: 'requests/health.yaml',
    });
    const unsaved: ResponseDto = await call('request.send', { id: 's2', request });
    await call('request.move', { path: 'requests/health.yaml', folder: 'requests/orders' });
    const listed: { id: string }[] = await call('history.list', {
      path: 'requests/orders/health.yaml',
    });

    expect(sent.historyId).toBeTruthy();
    expect(unsaved.historyId).toBeFalsy();
    expect(listed.map((e) => e.id)).toEqual([sent.historyId]);
    const kept: { response: ResponseDto } = await call('history.get', {
      path: 'requests/orders/health.yaml',
      id: sent.historyId,
    });
    expect(kept.response.cookies?.[0].value).toBe('••••••');
  });
});

describe('MockBackend locale.dateFormat', () => {
  it('reports the en-US patterns with twelve months and seven days', async () => {
    const reply = await new MockBackend().handle({ id: '1', type: 'locale.dateFormat' });

    if (!reply.ok) throw new Error(reply.error.message);
    const format = reply.payload as DateFormat;
    expect(format.shortDatePattern).toBe('M/d/yyyy');
    expect(format.monthNames).toHaveLength(12);
    expect(format.abbreviatedMonthNames[8]).toBe('Sep');
    expect(format.dayNames).toHaveLength(7);
    expect(format.abbreviatedDayNames[0]).toBe('Sun');
  });
});

describe('MockBackend about.openLink', () => {
  afterEach(() => vi.restoreAllMocks());

  it('opens the named page in a new browser tab', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null);

    const reply = await new MockBackend().handle({
      id: '1',
      type: 'about.openLink',
      payload: { link: 'repository' },
    });

    expect(reply.ok).toBe(true);
    expect(open).toHaveBeenCalledWith('https://github.com/carlescs/dynpost', '_blank', 'noopener');
  });

  it('rejects links it does not know', async () => {
    const open = vi.spyOn(window, 'open').mockReturnValue(null);

    const reply = await new MockBackend().handle({
      id: '1',
      type: 'about.openLink',
      payload: { link: 'toString' },
    });

    expect(reply.ok).toBe(false);
    expect(open).not.toHaveBeenCalled();
  });
});

describe('MockBackend search', () => {
  async function call(type: BridgeMessageType, payload: Record<string, unknown>) {
    const backend = new MockBackend();
    await backend.handle({ id: '1', type: 'workspace.open', payload: { path: '/demo' } });
    const result = await backend.handle({ id: '2', type, payload });
    if (!result.ok) throw new Error(result.error.message);
    return result.payload as never;
  }

  it('opens the sample workspace for a clone and rejects a blank URL', async () => {
    const backend = new MockBackend();
    const cloned = await backend.handle({
      id: '1',
      type: 'workspace.clone',
      payload: { url: 'https://example.com/api.git', parentFolder: '/preview' },
    });
    const blank = await backend.handle({
      id: '2',
      type: 'workspace.clone',
      payload: { url: ' ', parentFolder: '/preview' },
    });

    expect(cloned.ok).toBe(true);
    expect(blank.ok).toBe(false);
  });

  it('finds requests by name, method or URL words with typos for quick open', async () => {
    const items: QuickOpenItemDto[] = await call('workspace.quickOpen', { query: 'post /usars' });

    expect(items.map((i) => i.name)).toContain('Create user');
    expect(items.every((i) => i.method === 'POST')).toBe(true);
  });

  it('lists every request for an empty quick open query', async () => {
    const items: QuickOpenItemDto[] = await call('workspace.quickOpen', { query: '' });

    expect(items.length).toBeGreaterThan(3);
  });

  it('groups matching lines by file for a workspace search', async () => {
    const result: WorkspaceSearchDto = await call('workspace.search', { query: '/ORDERS' });

    expect(result.files.map((f) => f.path)).toEqual(['requests/orders/list-orders.yaml']);
    const line = result.files[0].lines[0];
    expect(line.text.substr(line.ranges[0].start, line.ranges[0].length)).toBe('/orders');
    expect(result.matchCount).toBe(1);

    const cased: WorkspaceSearchDto = await call('workspace.search', {
      query: '/ORDERS',
      matchCase: true,
    });
    expect(cased.files).toEqual([]);
  });

  it('forgives typos with a fuzzy search', async () => {
    const plain: WorkspaceSearchDto = await call('workspace.search', { query: '/ordars' });
    const fuzzy: WorkspaceSearchDto = await call('workspace.search', {
      query: '/ordars',
      fuzzy: true,
    });

    expect(plain.files).toEqual([]);
    expect(fuzzy.files.map((f) => f.path)).toContain('requests/orders/list-orders.yaml');
  });
});

describe('MockBackend run.compare', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('compares two finished runs and refuses a running one', async () => {
    const backend = new MockBackend();
    const call = async (type: string, payload?: unknown) => {
      const reply = backend.handle({ id: '1', type, payload } as never);
      await vi.advanceTimersByTimeAsync(1000);
      return reply;
    };
    const path = 'plans/perf/users-smoke.run.yaml';
    const start = async () => {
      const reply = await call('run.start', { path });
      if (!reply.ok) throw new Error(reply.error.message);
      return (reply.payload as { runId: string }).runId;
    };
    const first = await start();
    await vi.advanceTimersByTimeAsync(7000);
    const second = await start();

    const running = await call('run.compare', { baselineRunId: first, runId: second });
    expect(running.ok).toBe(false);

    await vi.advanceTimersByTimeAsync(7000);
    const reply = await call('run.compare', { baselineRunId: first, runId: second });
    if (!reply.ok) throw new Error(reply.error.message);
    const comparison = reply.payload as RunComparisonDto;
    expect(comparison.baseline.runId).toBe(first);
    expect(comparison.total.metrics.map((m) => m.metric)).toContain('p95');
    expect(comparison.requests).toHaveLength(2);
  });
});

describe('MockBackend environment.clone', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('copies an environment as "… copy" under a free file name', async () => {
    const backend = new MockBackend();
    const call = async (type: string, payload?: unknown) => {
      const reply = backend.handle({ id: '1', type, payload } as never);
      await vi.advanceTimersByTimeAsync(1000);
      return reply;
    };
    await call('workspace.open', { path: '/preview' });
    const created = await call('environment.create', {
      environment: { name: 'Stage', variables: [{ name: 'host', value: 'stage' }] },
    });
    const id = created.ok ? (created.payload as { id: string }).id : '';

    const first = await call('environment.clone', { id });
    const second = await call('environment.clone', { id });
    const missing = await call('environment.clone', { id: 'nope.yaml' });

    expect(first).toMatchObject({
      ok: true,
      payload: { id: 'stage-copy.yaml', environment: { name: 'Stage copy' } },
    });
    expect(second).toMatchObject({ ok: true, payload: { id: 'stage-copy-2.yaml' } });
    expect(missing).toMatchObject({ ok: false, error: { code: 'not_found' } });
  });
});

describe('MockBackend workspace, folders, git, settings and mcp', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  async function setup() {
    const backend = new MockBackend();
    const call = async (type: BridgeMessageType, payload?: unknown) => {
      const reply = backend.handle({ id: '1', type, payload } as never);
      await vi.advanceTimersByTimeAsync(1000);
      const result = await reply;
      if (!result.ok) throw new Error(`${type}: ${result.error.message}`);
      return result.payload as never;
    };
    await call('workspace.open', { path: '/preview' });
    return { backend, call };
  }

  it('handles folder, request, sharing, and globals operations', async () => {
    const { call } = await setup();

    const tree = await call('workspace.tree');
    expect(tree).toBeTruthy();

    await call('folder.create', { parent: 'requests', name: 'temp' });
    await call('folder.rename', { path: 'requests/temp', name: 'renamed' });
    await call('folder.duplicate', { path: 'requests/renamed' });
    await call('folder.settings.load', { path: 'requests/renamed' });
    await call('folder.settings.save', {
      path: 'requests/renamed',
      settings: {
        headers: [{ key: 'X-Env', value: '1', enabled: true }],
        auth: { type: 'none' },
        variables: [],
      },
    });
    await call('folder.settings.inherited', { path: 'requests/renamed' });
    await call('folder.delete', { path: 'requests/renamed-copy' });

    const created = (await call('request.create', {
      folder: 'requests/renamed',
      request: {
        name: 'Ping',
        method: 'GET',
        url: 'https://api.test/ping',
        params: [],
        headers: [],
        auth: { type: 'none' },
        body: { type: 'none', content: '' },
      },
    })) as { path: string };
    await call('request.duplicate', { path: created.path });
    await call('sharing.set', { path: created.path, localOnly: true });
    await call('request.viewFile', {
      request: {
        name: 'Ping',
        method: 'GET',
        url: 'https://api.test/ping',
        params: [],
        headers: [],
        auth: { type: 'none' },
        body: { type: 'none', content: '' },
      },
    });
    await call('request.delete', { path: created.path });

    const globals = await call('globals.load');
    expect(globals).toBeTruthy();
    await call('globals.save', {
      globals: { variables: [{ name: 'api', value: 'v1', secret: false }] },
    });
  });

  it('handles search, curl, environments, cookies, certificates, captures, and run plans', async () => {
    const { call } = await setup();

    await call('workspace.quickOpen', { query: 'users' });
    await call('workspace.search', { query: 'users', matchCase: false, fuzzy: false });

    await call('request.parseCurl', { command: 'curl -X POST https://api.test/items -d "{}"' });
    await call('request.copyAsCurl', {
      request: {
        name: 'Ping',
        method: 'GET',
        url: 'https://api.test/ping',
        params: [],
        headers: [],
        auth: { type: 'none' },
        body: { type: 'none', content: '' },
      },
      resolve: false,
      includeSecrets: false,
      shell: 'posix',
    });

    const envs = (await call('environment.list')) as { environments: { id: string }[] };
    const envId = envs.environments[0].id;
    await call('environment.load', { id: envId });
    await call('environment.select', { id: envId });
    await call('cookie.list', { environment: envId });
    await call('certificate.list', { environment: envId });
    await call('capture.list', { environment: envId });

    const plans = (await call('runPlan.list')) as { path: string }[];
    await call('runPlan.open', { path: plans[0].path });
    await call('runFolder.list');
    await call('runSchedule.get', { path: plans[0].path });
    await call('runSchedule.preview', { cron: '0 * * * *' });
  });

  it('handles settings, secrets, mcp, about, and window messages', async () => {
    const { call } = await setup();

    await call('settings.get');
    await call('settings.setTheme', { theme: 'dark' });
    await call('settings.setHistory', { enabled: true, maxEntries: 10, maxBodyBytes: 1024 });
    await call('settings.setTitleBar', { native: false });
    expect(await call('settings.setMultipleInstances', { allowed: true })).toMatchObject({
      multipleInstances: true,
    });
    await call('settings.setActivityOrder', { order: ['explorer', 'git'] });

    await call('secrets.getSettings');
    await call('secrets.setSettings', { storage: 'file', useDotEnv: true });

    await call('mcp.status');
    await call('mcp.set', { enabled: true, port: 4999 });
    await call('mcp.regenerateToken');

    await call('about.get');
    await call('window.get');
    await call('window.toggleMaximize');
    await call('workspace.exportFormats');
  });
});
