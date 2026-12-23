/**
 * Messages exchanged with the .NET host over the Photino bridge. Keep in sync with
 * `src/Dynpost.Desktop/Bridge/BridgeMessages.cs`.
 */

export interface KeyValueDto {
  key: string;
  value: string;
  enabled: boolean;
}

export interface AuthDto {
  /** `inherit` uses the auth of the closest folder above that sets one. */
  type: 'inherit' | 'none' | 'basic' | 'digest' | 'bearer' | 'apiKey' | 'oauth2';
  username?: string | null;
  password?: string | null;
  token?: string | null;
  key?: string | null;
  value?: string | null;
  in?: 'header' | 'query' | null;
  /** OAuth 2.0 only, like the fields below. */
  grant?: 'clientCredentials' | 'authorizationCode' | null;
  authUrl?: string | null;
  tokenUrl?: string | null;
  redirectUri?: string | null;
  clientId?: string | null;
  clientSecret?: string | null;
  scope?: string | null;
  audience?: string | null;
  /** How the client secret is sent to the token endpoint. */
  credentials?: 'header' | 'body' | null;
}

/** The headers, auth and variables a folder sets for every request and folder in it. */
/** Where secret values are kept. */
export type SecretStorage = 'file' | 'keychain';

/** Where secret values are kept, and whether `.env` values are used. */
export interface SecretSettingsDto {
  storage: SecretStorage;
  useDotEnv: boolean;
  /** Whether the operating system's credential store can be used on this computer. */
  keychainAvailable: boolean;
  /** What the credential store is called, e.g. `Windows Credential Manager`. */
  keychainName: string;
}

/** The shell a cURL command is quoted for. */
export type CurlShell = 'posix' | 'cmd' | 'powershell';

/** A request read from a cURL command. */
export interface ParsedCurlDto {
  request: RequestDto;
  /** Options that were skipped or not carried over exactly. */
  warnings: string[];
}

/** The workspace-global variables: they apply with every environment, and without one. */
export interface GlobalVariablesDto {
  variables: EnvironmentVariableDto[];
}

/** A client certificate of an environment (mutual TLS). */
export interface ClientCertificateDto {
  /** The host it is for (`*.example.com`, `host:port`); empty for every host. */
  host: string;
  /** The certificate file (PKCS#12 or PEM), workspace-relative or absolute. */
  certificate: string;
  /** The PEM private key file, when the key is in its own file. */
  key?: string | null;
  /** Whether a passphrase is stored (results only). */
  hasPassphrase?: boolean;
  /** When saving: the new passphrase, `''` for none, `null` to keep the stored one. */
  passphrase?: string | null;
}

/** How a request is sent; unset values are inherited from the folders, or the default. */
export interface RequestSettingsDto {
  /** The timeout in milliseconds; 0 for none. */
  timeoutMs?: number | null;
  followRedirects?: boolean | null;
  maxRedirects?: number | null;
  /** Whether the server's TLS certificate must be valid and trusted. */
  verifyTls?: boolean | null;
  /** `1.1` or `2`. */
  httpVersion?: string | null;
}

export interface FolderSettingsDto {
  headers: KeyValueDto[];
  /** Type `inherit` passes on the auth of the folders above. */
  auth: AuthDto;
  /** Variables for the requests below it; the selected environment's win over them. */
  variables?: KeyValueDto[] | null;
  /** How the requests below it are sent. */
  settings?: RequestSettingsDto | null;
}

/** A header inherited from a folder. */
export interface InheritedHeaderDto {
  key: string;
  value: string;
  /** The folder that sets it. */
  folder: string;
}

/** A variable inherited from a folder. */
export interface InheritedVariableDto {
  name: string;
  /** Its value as written, possibly with `{{variable}}` references. */
  value: string;
  /** The folder that sets it. */
  folder: string;
}

/** What the requests and folders directly inside a folder inherit. */
export interface InheritedSettingsDto {
  headers: InheritedHeaderDto[];
  /** The inherited auth; type `none` when no folder sets one. */
  auth: AuthDto;
  /** The folder the auth comes from; `null` when no folder sets one. */
  authFolder: string | null;
  /** The inherited variables (the selected environment's win over them). */
  variables: InheritedVariableDto[];
  /** The inherited request settings; unset values are not set by any folder. */
  settings?: RequestSettingsDto | null;
}

/** A cached OAuth 2.0 token, as far as the UI needs to know (the token itself stays in the host). */
export interface OAuth2TokenDto {
  /** ISO 8601 date-times. */
  obtained: string;
  /** `null` when the server didn't say. */
  expires?: string | null;
  expired: boolean;
  /** Whether it can be renewed without signing in again. */
  refreshable: boolean;
  scope: string;
}

export interface BodyDto {
  type: 'none' | 'json' | 'text' | 'form' | 'urlencoded' | 'graphql' | 'binary';
  content: string;
  variables?: string | null;
  /**
   * The fields of a `form` or `urlencoded` body. Missing or `null` when the body is still the text
   * of an older file (`name=value` lines in `content`), which is kept until the body is edited.
   */
  fields?: FormFieldDto[] | null;
}

/** A field of a `form` (multipart) or `urlencoded` body. */
export interface FormFieldDto {
  name: string;
  /** The text of a text field, or the path of a file field (workspace-relative or absolute). */
  value: string;
  kind: 'text' | 'file';
  enabled: boolean;
  /** The part's content type; empty for the default (for files, from the extension). */
  contentType?: string | null;
  /** For file fields: the file name sent; empty for the file's own name. */
  fileName?: string | null;
  /** For `urlencoded` bodies: percent-encode the name and value instead of sending them as written. */
  encode?: boolean;
}

/** A file picked for a request body: workspace-relative when it is inside the workspace. */
export interface PickedFileDto {
  path: string;
  isAbsolute: boolean;
}

/** What a request body's file path points at. */
export interface RequestFileInfoDto {
  path: string;
  isAbsolute: boolean;
  exists: boolean;
  /** Size in bytes; `null` when the file doesn't exist. */
  size?: number | null;
  /** Why the path can't be sent (outside the workspace, no workspace open…). */
  error?: string | null;
}

/** Stores a value from a successful response in a variable of the selected environment. */
export interface CaptureDto {
  variable: string;
  /** A JSONPath into the JSON body (`$.access_token`) or a header (`header:ETag`). */
  expression: string;
}

export interface RequestDto {
  name: string;
  method: string;
  url: string;
  params: KeyValueDto[];
  headers: KeyValueDto[];
  auth: AuthDto;
  body: BodyDto;
  /** Notes about the request, in Markdown; empty or missing when there are none. */
  description?: string | null;
  /** Values to capture from a successful response. */
  captures?: CaptureDto[] | null;
  /** The values of the URL's `:name` path variables, in the URL's order. */
  pathParams?: KeyValueDto[] | null;
  /** How the request is sent; unset values are inherited. */
  settings?: RequestSettingsDto | null;
}

export interface SavedRequestDto {
  path: string;
  request: RequestDto;
}

export interface ResponseDto {
  status: number;
  /** The reason phrase, e.g. `Not Found`; may be empty. */
  statusText: string;
  /** In the order received; names may repeat. */
  headers: { key: string; value: string }[];
  /** The media type without parameters, e.g. `application/json`. */
  contentType?: string | null;
  /** The body as text, or base64 when `bodyEncoding` is `base64` (binary content). */
  body: string;
  bodyEncoding: 'text' | 'base64';
  /** Size of the received body in bytes. */
  size: number;
  /** Whether the body was too large and was cut off. */
  truncated: boolean;
  durationMs: number;
  /** The file name suggested when saving the body (from `Content-Disposition`, or the URL and type). */
  fileName?: string;
  /** Where the time went, in milliseconds; absent when it wasn't measured. */
  timings?: TimingsDto | null;
  /** The redirects followed before this response, in order. */
  redirects?: RedirectDto[] | null;
  /** The request as it went on the wire (after redirects), with secrets hidden. */
  sent?: SentRequestDto | null;
  /** The cookies set by this response and by the redirects before it. */
  cookies?: ResponseCookieDto[] | null;
  /** What the request's capture rules did; missing when it has none. */
  captures?: CaptureResultDto[] | null;
  /** The id of the request's history entry that keeps this response; `null` when it wasn't kept. */
  historyId?: string | null;
}

/** A response kept in a request's history (in `.dynpost/history/`), as listed. */
export interface HistoryEntryDto {
  id: string;
  /** ISO date the request was sent. */
  sentAt: string;
  method: string;
  /** The URL it was sent to, with secrets hidden. */
  url: string;
  status: number;
  statusText: string;
  durationMs: number;
  /** The size of the body as received, in bytes. */
  size: number;
  contentType?: string | null;
  /** The body was binary and too large to keep (text bodies are cut off instead). */
  bodyOmitted?: boolean;
}

/** An entry of a request's history with the response kept (cookie values and secrets hidden). */
export interface HistoryEntryDetailsDto {
  entry: HistoryEntryDto;
  response: ResponseDto;
}

/** How responses are kept in the requests' history. */
export interface HistorySettingsDto {
  enabled: boolean;
  /** Responses kept per request (1–500). */
  maxEntries: number;
  /** Bodies larger than this are cut off (text) or not kept (binary); at most 50 MB. */
  maxBodyBytes: number;
}

/** What one capture rule did: `value` is set when it was captured and stored, `error` otherwise. */
export interface CaptureResultDto {
  variable: string;
  expression: string;
  value: string | null;
  error?: string | null;
}

/** A value a request captured for an environment, kept on this computer. */
export interface CapturedValueDto {
  name: string;
  value: string;
}

/**
 * The phases of an exchange in milliseconds, summed over redirect hops. Connection phases are
 * `null` when no new connection was opened.
 */
export interface TimingsDto {
  dns: number | null;
  connect: number | null;
  tls: number | null;
  /** From sending each request until its response headers arrived (time to first byte). */
  wait: number;
  /** Reading the final response's body. */
  download: number;
}

export interface RedirectDto {
  method: string;
  /** The URL that answered with the redirect. */
  url: string;
  status: number;
  statusText: string;
  /** Where it redirected to. */
  location: string;
  durationMs: number;
  /**
   * The headers of the request that got the redirect, as sent, with secrets hidden. They can
   * differ from the final request's: `Authorization` is not sent on to the new location.
   */
  sentHeaders?: { key: string; value: string }[] | null;
}

export interface SentRequestDto {
  method: string;
  url: string;
  /** In the order sent, including the ones the host adds (User-Agent, Content-Length, Cookie…). */
  headers: { key: string; value: string }[];
  /** The parts of a multipart body, in order (not their content); missing for other bodies. */
  parts?: SentPartDto[] | null;
}

/** A part of a multipart body as sent. */
export interface SentPartDto {
  name: string;
  /** The file name sent; `null` for text parts. */
  fileName?: string | null;
  contentType?: string | null;
  /** Size of the part's content in bytes. */
  size: number;
}

/** A cookie a response set, as written in its `Set-Cookie` header. */
export interface ResponseCookieDto {
  name: string;
  value: string;
  domain?: string | null;
  path?: string | null;
  /** ISO date; `null` for a session cookie. */
  expires?: string | null;
  secure: boolean;
  httpOnly: boolean;
  sameSite?: string | null;
}

/** A cookie kept in an environment's cookie jar. */
export interface CookieDto {
  name: string;
  value: string;
  domain: string;
  path: string;
  /** ISO date; `null` for a session cookie. */
  expires?: string | null;
  secure: boolean;
  httpOnly: boolean;
}

export interface EnvironmentVariableDto {
  name: string;
  value: string;
  /** Whether the value is kept on this computer only (in `.dynpost/`) instead of in the file. */
  secret: boolean;
}

export interface EnvironmentDto {
  name: string;
  variables: EnvironmentVariableDto[];
  /** Whether requests sent with it keep cookies between them (stored in `.dynpost/`). */
  cookieJar?: boolean;
  /** The color it is marked with (see `models/environment-colors.ts`), or none. */
  color?: string | null;
}

export interface SavedEnvironmentDto {
  /** The environment's file name in the `environments` folder, e.g. `dev.yaml`. */
  id: string;
  environment: EnvironmentDto;
}

export interface EnvironmentSummaryDto {
  id: string;
  /** The environment's name, or its file name when the file can't be read. */
  name: string;
  /** Why the file can't be read, if it can't. */
  error?: string | null;
  /** Whether the file is kept on this computer only, never committed. */
  localOnly?: boolean;
  /** The environment's color, or none. */
  color?: string | null;
}

export interface EnvironmentListDto {
  /** The selected environment's id, or `null` when none is selected. */
  active: string | null;
  /** Sorted by name. */
  environments: EnvironmentSummaryDto[];
}

export interface FolderDto {
  path: string;
}

export interface WorkspaceNodeDto {
  path: string;
  name: string;
  kind: 'folder' | 'request';
  method?: string | null;
  error?: string | null;
  children?: WorkspaceNodeDto[] | null;
  /** For requests: whether the file is kept on this computer only, never committed. */
  localOnly?: boolean;
}

export interface WorkspaceDto {
  name: string;
  root: string;
  nodes: WorkspaceNodeDto[];
  /** Set when opening moved the workspace to the current layout: what was moved. */
  migration?: LayoutMigrationDto | null;
}

/** A request quick open (Ctrl+P) offers, best match first. */
export interface QuickOpenItemDto {
  path: string;
  /** The request's name; the file name when the file could not be read. */
  name: string;
  /** `null` when the file could not be read. */
  method: string | null;
  /** The URL as written, variables unresolved. */
  url: string;
  /** Indexes of the characters of `name` the query matched, to highlight them. */
  nameMatches: number[];
  pathMatches: number[];
  urlMatches: number[];
}

/** Where a match is in a `SearchLineDto.text`. */
export interface SearchRangeDto {
  start: number;
  length: number;
}

/** A line of a request file containing the searched text. */
export interface SearchLineDto {
  /** The line's number, from 1. */
  line: number;
  /** The line without its indentation, cut around the match (with `…`) when it is long. */
  text: string;
  ranges: SearchRangeDto[];
}

/** A request file with matches. */
export interface SearchFileDto {
  path: string;
  name: string;
  method: string | null;
  lines: SearchLineDto[];
}

/** What a workspace search found, grouped by file: in the tree's order, or best first if fuzzy. */
export interface WorkspaceSearchDto {
  files: SearchFileDto[];
  /** How many matches the files listed contain; for a fuzzy search, one per line. */
  matchCount: number;
  /** Whether the search stopped at its limit of matching lines. */
  truncated: boolean;
}

/**
 * What opening a workspace in the old layout did to move its requests into `requests/` and its run
 * plans into `plans/`.
 */
export interface LayoutMigrationDto {
  /** Request files (and folder defaults) moved into `requests/`. */
  requests: number;
  /** Run plans moved into `plans/`. */
  plans: number;
  /** Files left where they were because their new place was taken, each with why. */
  leftInPlace: string[];
  /** Why the migration stopped early, if it did. */
  error?: string | null;
}

/** A format the workspace can be exported to. */
export interface ExportFormatDto {
  /** Passed to `workspace.export`, e.g. `postman`. */
  id: string;
  name: string;
  /** The main file's extension, with its dot. */
  extension: string;
}

export interface ExportResultDto {
  /** The main file written. */
  path: string;
  /** Every file written, the main one first (Postman environments are separate files). */
  files: string[];
  requests: number;
  environments: number;
  /** What was skipped or could not be represented. */
  warnings: string[];
}

export interface ImportResultDto {
  /** The format the file was read as, e.g. `Postman collection v2.1`. */
  format: string;
  /** The folder created for the imported requests; `null` when the file had none. */
  folder: string | null;
  requests: number;
  folders: number;
  /** Ids of the environments created. */
  environments: string[];
  /** Paths of the run plans created (JMeter thread groups). */
  plans: string[];
  /** What was skipped or imported only approximately. */
  warnings: string[];
}

export type GitFileStatus =
  'modified' | 'added' | 'deleted' | 'renamed' | 'untracked' | 'conflicted';

export interface GitChange {
  /** Path relative to the workspace folder, with `/` separators. */
  path: string;
  status: GitFileStatus;
  /** For a rename, the path the file was renamed from. */
  originalPath?: string | null;
  /** Whether any of the change is staged in git's index. */
  staged: boolean;
  /** Whether the working tree holds changes that are not staged. */
  unstaged: boolean;
}

export interface GitStatus {
  /** The checked-out branch; `null` when HEAD is detached. */
  branch?: string | null;
  /** The branch's upstream, e.g. `origin/main`; `null` when none is set. */
  upstream?: string | null;
  ahead: number;
  behind: number;
  /** Whether a merge is in progress. */
  merging: boolean;
  changes: GitChange[];
  /** During a merge, git's proposed commit message. */
  mergeMessage?: string | null;
  /** Whether the branch has no commits yet (a new repository). */
  unborn?: boolean;
  /** Whether the upstream branch was deleted on the remote (as of the last fetch). */
  upstreamGone?: boolean;
}

/** The name and email git records on commits; a part is `null` when it is not configured. */
export interface GitIdentity {
  name: string | null;
  email: string | null;
}

/** Both sides of a conflicted file; a side is `null` when it deleted the file. */
export interface GitConflict {
  path: string;
  /** The common ancestor; `null` when both sides added the file. */
  base: string | null;
  /** The current branch's version. */
  ours: string | null;
  /** The incoming version. */
  theirs: string | null;
  /** The file on disk, usually with conflict markers; `null` if it was deleted. */
  working: string | null;
  hasConflictMarkers: boolean;
}

/** A commit in the workspace's history. */
export interface GitCommitInfo {
  /** The full commit id. */
  id: string;
  /** Parent commit ids: none for the first commit, two or more for a merge. */
  parents: string[];
  authorName: string;
  authorEmail: string;
  /** When it was authored, as an ISO 8601 date-time. */
  date: string;
  /** The first line of the commit message. */
  subject: string;
}

export interface GitHistory {
  /** Newest first. */
  commits: GitCommitInfo[];
  /** Whether older commits follow this page. */
  hasMore: boolean;
}

export interface GitCommitDetails {
  commit: GitCommitInfo;
  /** The commit message after the subject line; empty when there is none. */
  body: string;
  /** Workspace files the commit changed, compared with its first parent. */
  files: GitChange[];
}

/** A file before and after a commit; a version is `null` when the file didn't exist there. */
export interface GitFileRevision {
  commitId: string;
  change: GitChange;
  before: string | null;
  after: string | null;
  /** Whether the file is binary; its versions are then left out. */
  binary: boolean;
  /** Whether the file is a request file, so it can also be compared as a request. */
  isRequest: boolean;
  /** The before and after versions parsed as requests, when they could be. */
  originalRequest?: RequestDto | null;
  modifiedRequest?: RequestDto | null;
  /** Why a version couldn't be read as a request. */
  requestError?: string | null;
}

/** How the user resolves a conflicted file: take one side, or keep their own edit. */
export type ConflictResolution = 'ours' | 'theirs' | 'edited';

export type PullOutcome = 'upToDate' | 'updated' | 'conflicted';

export type MergeOutcome = 'upToDate' | 'merged' | 'conflicted';

/**
 * A changed file as of the last commit (`original`) and in the working tree (`modified`). A text
 * is `null` when the file doesn't exist on that side, or when it is binary.
 */
export interface GitFileDiff {
  path: string;
  status: GitFileStatus;
  /** For a rename, the path the file had in the last commit. */
  originalPath?: string | null;
  binary: boolean;
  original: string | null;
  modified: string | null;
  /** Whether the file is a request file; its sides are then parsed into requests too. */
  isRequest: boolean;
  originalRequest?: RequestDto | null;
  modifiedRequest?: RequestDto | null;
  /** Why a side of a request file could not be read as a request, if it couldn't. */
  requestError?: string | null;
}

/** A local branch, or a remote-tracking branch (a remote's branch as of the last fetch). */
export interface GitBranch {
  /** `main`, or `origin/main` for a remote-tracking branch. */
  name: string;
  /** For a remote-tracking branch, its remote; `null` for a local branch. */
  remote: string | null;
  current: boolean;
  /** For a local branch, the branch it tracks (`origin/main`), if any. */
  upstream: string | null;
  commitId: string;
  /** ISO date of the commit it points to. */
  date: string | null;
  subject: string;
  /** For a remote-tracking branch, the name a local branch checked out from it gets. */
  localName?: string | null;
  /** For a remote-tracking branch, the local branch that tracks it, if any. */
  trackedBy?: string | null;
}

export interface GitBranches {
  status: GitStatus;
  /** Local branches first, then remote-tracking ones, each sorted by name. */
  branches: GitBranch[];
}

/** A stash entry: uncommitted changes set aside, to bring back later. */
export interface GitStash {
  /** The stash commit's id, which names the entry in later messages. */
  id: string;
  /** Its position in the list, newest first (`stash@{0}`). */
  index: number;
  /** The message it was saved with, or git's own (`abc1234 Last commit subject`). */
  message: string;
  /** The branch it was made on; `null` on a detached HEAD. */
  branch: string | null;
  /** ISO date it was made. */
  date: string | null;
}

export interface GitStashes {
  status: GitStatus;
  /** Newest first. */
  stashes: GitStash[];
}

export type StashApplyOutcome = 'applied' | 'conflicted';

/** One of the repository's working trees: the main one, or a linked one in its own folder. */
export interface GitWorktree {
  /** The worktree's folder, which names it in later messages. */
  path: string;
  /** The workspace folder in it, opened to work there. */
  workspaceFolder: string;
  /** The checked-out branch; `null` when HEAD is detached. */
  branch: string | null;
  /** The checked-out commit; empty before the first commit. */
  head: string;
  /** Whether it is the main worktree, which holds the repository itself. */
  main: boolean;
  /** Whether it is the worktree of the open workspace. */
  current: boolean;
  /** Whether it is locked against removal. */
  locked: boolean;
  /** Whether its folder is gone, so removing it only makes git forget it. */
  prunable: boolean;
}

export interface GitRemote {
  name: string;
  fetchUrl: string;
  /** Equal to `fetchUrl` unless the remote has its own push URL. */
  pushUrl: string;
}

/** What the About page shows. */
export interface AboutInfo {
  version: string;
  runtime: string;
  operatingSystem: string;
  /** The Dynpost homepage. */
  homepage: string;
  /** The source code on GitHub. */
  repository: string;
}

/** A link on the About page, opened in the system browser by `about.openLink`. */
export type AboutLink = 'homepage' | 'repository';

/**
 * How the operating system formats dates and times: .NET custom format patterns (such as
 * `dd/MM/yyyy`) plus the names and separators they refer to. Formatted by `models/date-format.ts`.
 */
export interface DateFormat {
  /** The culture the patterns come from, such as `es-ES`. */
  culture: string;
  shortDatePattern: string;
  shortTimePattern: string;
  longTimePattern: string;
  /** What `/` in a pattern stands for. */
  dateSeparator: string;
  /** What `:` in a pattern stands for. */
  timeSeparator: string;
  amDesignator: string;
  pmDesignator: string;
  /** January first; twelve names. */
  monthNames: string[];
  abbreviatedMonthNames: string[];
  /** The month names used next to a day number ("d MMMM"); equal to `monthNames` in most cultures. */
  monthGenitiveNames: string[];
  abbreviatedMonthGenitiveNames: string[];
  /** Sunday first; seven names. */
  dayNames: string[];
  abbreviatedDayNames: string[];
}

export interface UpdateStatus {
  /**
   * `unsupported`: this copy cannot update itself (not installed). `upToDate`: no newer version.
   * `ready`: a newer version is downloaded and installs on restart.
   */
  state: 'unsupported' | 'upToDate' | 'ready';
  currentVersion?: string | null;
  /** The downloaded version, when `state` is `ready`. */
  version?: string | null;
}

/** The color theme; `system` follows the operating system's light or dark appearance. */
export type Theme = 'light' | 'dark' | 'system';

/** The per-user settings the UI can change. */
export interface AppSettingsDto {
  theme: Theme;
  history: HistorySettingsDto;
  /** The order of the activity bar's views (their ids); empty for the default order. */
  activityOrder: string[];
  /** Whether the window keeps the operating system's title bar (from the next start). */
  nativeTitleBar: boolean;
  /** Whether minimizing or closing the window hides it to the system tray. */
  tray: TraySettingsDto;
  /** Whether starting the app again opens another instance instead of showing the running one. */
  multipleInstances: boolean;
}

/**
 * Whether the window hides to the system tray, where the app keeps running (sends, load runs and
 * the MCP server carry on). The tray icon shows while either is on.
 */
export interface TraySettingsDto {
  minimizeToTray: boolean;
  closeToTray: boolean;
}

/** The edge or corner of the window a resize starts from. */
export type WindowEdge =
  'top' | 'bottom' | 'left' | 'right' | 'topLeft' | 'topRight' | 'bottomLeft' | 'bottomRight';

/** The window's title bar and state. */
export interface WindowStateDto {
  /** `custom` when the app's header is the title bar, `native` for the system's. */
  frame: 'native' | 'custom';
  /** The platform the app runs on; `web` in the browser preview. */
  platform: 'windows' | 'linux' | 'macos' | 'web';
  maximized: boolean;
  /** Whether the system can show the app's tray icon, so the tray settings apply. */
  tray: boolean;
}

/** The MCP server AI assistants connect to, as set up and as running. */
export interface McpStatusDto {
  /** Whether the user turned it on. */
  enabled: boolean;
  /** Whether it is listening. */
  running: boolean;
  port: number;
  /** The URL clients connect to. */
  url: string;
  /** The bearer token clients must send; `null` until the server is first turned on. */
  token: string | null;
  /** Why it could not start, if it couldn't (for example, the port is in use). */
  error?: string | null;
}

/** A workspace folder opened recently. */
export interface RecentWorkspaceDto {
  /** The folder's name. */
  name: string;
  /** The folder's full path, passed to `workspace.open`. */
  path: string;
}

/** A load run plan file (`*.run.yaml`) of the workspace. */
export interface RunPlanFileDto {
  path: string;
  /** The plan's name; `null` when the file can't be read. */
  name: string | null;
  /** Why the file can't be read. */
  error: string | null;
  /** Whether the file is kept on this computer only, never committed. */
  localOnly?: boolean;
  /** Whether the plan has a schedule that is on. */
  scheduled?: boolean;
}

/**
 * When a plan runs on its own, in the background. Kept on this computer only. Times of day are
 * `HH:mm` in the computer's time zone; days are `mon`, `tue`, … `sun`.
 * - `interval`: every `everyMinutes`, counted from when it was saved, or, with `from`, `to` and
 *   `days`, lined up on the clock from `from` to `to` on those days;
 * - `times`: at each of `times` on `days`;
 * - `hours`: at `minute` past each of `hours` (0-23) on `days`;
 * - `cron`: when the five-field cron expression `cron` says.
 */
export interface RunScheduleDto {
  enabled: boolean;
  kind: 'interval' | 'times' | 'hours' | 'cron';
  everyMinutes?: number | null;
  from?: string | null;
  to?: string | null;
  times?: string[] | null;
  minute?: number | null;
  hours?: number[] | null;
  days?: string[] | null;
  cron?: string | null;
  /** The next few runs (ISO 8601); empty when the schedule is off. Set by the host. */
  nextRuns?: string[] | null;
}

/** The next runs of a schedule being edited, or why it isn't valid. */
export interface RunSchedulePreviewDto {
  nextRuns: string[];
  error: string | null;
}

/** What happened to a scheduled run (`run.scheduled` event). */
export interface ScheduledRunNotice {
  /** The folder of the plan's workspace, which may not be the open one. */
  root: string;
  /** The name of that folder. */
  workspace: string;
  path: string;
  planName: string;
  /** The run, to show its results; `null` when it didn't start. */
  runId: string | null;
  state: 'started' | 'completed' | 'cancelled' | 'failed' | 'notStarted';
  /** Whether a completed run met its thresholds; `null` otherwise or when it has none. */
  passed: boolean | null;
  message: string;
  /** A short headline, such as "Checkout smoke passed". */
  title: string;
}

/** Whether a request, environment or run plan file is shared through git. */
export interface SharingDto {
  path: string;
  /** Kept on this computer only: git-ignored and no longer tracked. */
  localOnly: boolean;
}

/** The workspace path of an environment file, for `sharing.set`. */
export function environmentPath(id: string): string {
  return `environments/${id}`;
}

/** A run plan open for editing. */
export interface RunPlanDocumentDto {
  path: string;
  yaml: string;
  /** Why the plan can't be run yet, or `null` when it can. */
  error: string | null;
}

/** Aggregate numbers of a set of samples; times are in milliseconds. */
export interface RunStatsDto {
  samples: number;
  errors: number;
  errorPercent: number;
  min: number;
  average: number;
  median: number;
  p90: number;
  p95: number;
  p99: number;
  max: number;
  /** Requests per second. */
  throughput: number;
  bytesSent: number;
  bytesReceived: number;
  statusCodes: Record<string, number>;
  errorReasons: Record<string, number>;
}

export interface RunRequestStatsDto {
  request: string;
  stats: RunStatsDto;
}

/** One second of a run: samples sent, how many failed and their average latency. */
export interface RunTimelinePointDto {
  second: number;
  samples: number;
  errors: number;
  averageMs: number;
}

export interface RunThresholdDto {
  name: string;
  limit: string;
  actual: string;
  passed: boolean;
}

/**
 * A request sent during a run. The run result keeps only failed and slow ones; the request log
 * (`run.samples`) keeps the first 10,000 of them all, with a preview of each response.
 */
export interface RunSampleDto {
  request: string;
  thread: number;
  iteration: number;
  atMs: number;
  latencyMs: number;
  status: number | null;
  error: string | null;
  method: string;
  url: string | null;
  dataRow: Record<string, string> | null;
  /** The start of the response body as text; `null` for PDFs. */
  responsePreview: string | null;
  /** The body folder file the request sent, if its body came from one (absent in older runs). */
  bodyFile?: string | null;
  /** The media type of the response, when it has one. */
  contentType?: string | null;
  /**
   * The file the whole response body was saved to, when the plan has `saveResponses`; read it
   * with `run.response`.
   */
  responseFile?: string | null;
  /** The environment the request was sent with, when the plan lists its environments. */
  environment?: string | null;
}

export type RunState = 'running' | 'completed' | 'cancelled' | 'failed';

/** A run, live or finished. */
export interface RunResultDto {
  runId: string;
  planPath: string;
  planName: string;
  state: RunState;
  startedAt: string;
  elapsedMs: number;
  threads: number;
  activeThreads: number;
  total: RunStatsDto;
  requests: RunRequestStatsDto[];
  timeline: RunTimelinePointDto[];
  thresholds: RunThresholdDto[];
  /** Whether the thresholds held; `null` while running, when cancelled or without a result. */
  passed: boolean | null;
  failedSamples: RunSampleDto[];
  slowestSamples: RunSampleDto[];
  message: string | null;
  /** The statistics by environment when the plan lists environments (absent otherwise). */
  environments?: RunEnvironmentStatsDto[] | null;
}

/** The statistics of the requests a run sent with one of its plan's environments. */
export interface RunEnvironmentStatsDto {
  /** The environment's workspace path, such as `environments/dev.yaml`. */
  environment: string;
  name: string;
  stats: RunStatsDto;
}

/** A page of the request log of a run, in the order the requests finished. */
export interface RunSamplesPageDto {
  /** The position of the first sample of the page among the matching ones. */
  offset: number;
  /** How many logged samples match the filter. */
  matching: number;
  /** How many samples the log keeps (the first 10,000 of a run). */
  logged: number;
  /** How many requests the run sent, logged or not. */
  sent: number;
  samples: RunSampleDto[];
}

/** An earlier run of a plan. */
export interface RunSummaryDto {
  runId: string;
  planPath: string;
  planName: string;
  state: RunState;
  startedAt: string;
  elapsedMs: number;
  passed: boolean | null;
  samples: number;
  errors: number;
  errorPercent: number;
  p95: number;
  throughput: number;
}

/** How a metric moved from the baseline run: `same` is within noise, or a plain count. */
export type DeltaVerdict = 'better' | 'worse' | 'same';

/** A metric compared by `run.compare`. */
export type ComparedMetric =
  'samples' | 'errorPercent' | 'average' | 'median' | 'p90' | 'p95' | 'p99' | 'max' | 'throughput';

/** A metric of the baseline run next to the same metric of the compared run. */
export interface MetricDeltaDto {
  metric: ComparedMetric;
  baseline: number;
  current: number;
  /** The compared value minus the baseline (percentage points for `errorPercent`). */
  change: number;
  /** The change relative to the baseline; `null` when the baseline is 0 and the compared value isn't. */
  changePercent: number | null;
  verdict: DeltaVerdict;
}

/** A row of a run comparison: the whole run, one request, or one environment. */
export interface ComparisonRowDto {
  /** The request's or environment's workspace path; empty for the total. */
  key: string;
  name: string;
  inBaseline: boolean;
  inCurrent: boolean;
  /** Empty unless the row is in both runs. */
  metrics: MetricDeltaDto[];
}

/** How a run compares with a baseline run. */
export interface RunComparisonDto {
  baseline: RunSummaryDto;
  current: RunSummaryDto;
  total: ComparisonRowDto;
  requests: ComparisonRowDto[];
  /** Empty when neither run lists environments. */
  environments: ComparisonRowDto[];
}

/** Every message type with its payload and result. */
export interface BridgeMessages {
  /** The run plans (`*.run.yaml`) of the workspace. */
  'runPlan.list': { payload: void; result: RunPlanFileDto[] };
  /** Opens a run plan for editing; a plan that can't be run still opens. */
  'runPlan.open': { payload: { path: string }; result: RunPlanDocumentDto };
  /**
   * Saves the text of a run plan, creating the file when needed. Renaming the plan renames a file
   * still named after the old name; the result has the path it was saved to.
   */
  'runPlan.save': { payload: { path: string; yaml: string }; result: RunPlanDocumentDto };
  /** Deletes a run plan file and its saved runs; a plan that is being run can't be deleted. */
  'runPlan.delete': { payload: { path: string }; result: null };
  /**
   * Moves a run plan file into `folder` (`plans` or a folder inside it), keeping its file name; its saved runs
   * follow. A plan that is being run can't be moved.
   */
  'runPlan.move': { payload: { path: string; folder: string }; result: { path: string } };
  /**
   * The folders shown in the Load runs view, parents first: every folder inside `plans`. Create one
   * with `folder.create`.
   */
  'runFolder.list': { payload: void; result: string[] };
  /**
   * The folder actions of the Load runs view, on folders inside `plans`. They refuse a folder with
   * a plan that is being run; the plans' saved runs follow a rename or move and are deleted with
   * the folder.
   */
  'runFolder.rename': { payload: { path: string; name: string }; result: FolderDto };
  'runFolder.move': { payload: { path: string; parent: string }; result: FolderDto };
  'runFolder.duplicate': { payload: { path: string }; result: FolderDto };
  'runFolder.delete': { payload: { path: string }; result: null };
  /**
   * Starts a load run in the background. Runs of more than 200 threads fail with
   * `confirmation_required` until `confirmLarge` is set.
   */
  'run.start': { payload: { path: string; confirmLarge?: boolean }; result: { runId: string } };
  /** Stops a run; its partial results are kept. */
  'run.cancel': { payload: { runId: string }; result: null };
  /** The current numbers of a run (polled), or the saved ones of a finished run. */
  'run.progress': { payload: { runId: string }; result: RunResultDto };
  /** A page of the request log of a run (at most 500 samples), optionally only the failed ones. */
  'run.samples': {
    payload: { runId: string; offset: number; limit: number; failedOnly?: boolean };
    result: RunSamplesPageDto;
  };
  /** The whole body of a response a run saved (`responseFile` of a sample), as base64. */
  'run.response': { payload: { runId: string; file: string }; result: { body: string } };
  /** The earlier runs of a plan, newest first. */
  'run.list': { payload: { path: string }; result: RunSummaryDto[] };
  /**
   * Deletes earlier runs and their request logs; nothing is deleted when one of them is still in
   * progress.
   */
  'run.delete': { payload: { runIds: string[] }; result: null };
  /** Deletes all the earlier runs of a plan, keeping the plan; refused while it is being run. */
  'run.clear': { payload: { path: string }; result: null };
  /** Compares a finished run with a baseline run: overall, per-request and per-environment deltas. */
  'run.compare': {
    payload: { baselineRunId: string; runId: string };
    result: RunComparisonDto;
  };
  /** The schedule of a run plan, or `null` when it has none. */
  'runSchedule.get': { payload: { path: string }; result: RunScheduleDto | null };
  /** Sets the schedule of a run plan; `null` removes it. */
  'runSchedule.set': {
    payload: { path: string; schedule: RunScheduleDto | null };
    result: RunScheduleDto | null;
  };
  /** The next runs of a schedule being edited, or why it isn't valid. */
  'runSchedule.preview': { payload: { schedule: RunScheduleDto }; result: RunSchedulePreviewDto };
  /** Shows a folder picker and opens the chosen folder; `null` when cancelled. */
  /** Reads the per-user settings (kept in the host's settings file). */
  'settings.get': { payload: void; result: AppSettingsDto };
  /** Remembers the color theme. */
  'settings.setTheme': { payload: { theme: Theme }; result: AppSettingsDto };
  /** Changes whether and how much of the responses are kept in the requests' history. */
  'settings.setHistory': { payload: HistorySettingsDto; result: AppSettingsDto };
  /** Sets the order of the activity bar's views; an empty list restores the default order. */
  'settings.setActivityOrder': { payload: { order: string[] }; result: AppSettingsDto };
  /** The MCP server's settings and state. */
  'mcp.status': { payload: void; result: McpStatusDto };
  /** Turns the MCP server on or off, or moves it to another port (omitted: kept). */
  'mcp.set': { payload: { enabled: boolean; port?: number }; result: McpStatusDto };
  /** Replaces the MCP server's token; clients given the old one can no longer connect. */
  'mcp.regenerateToken': { payload: void; result: McpStatusDto };
  'workspace.pick': { payload: void; result: WorkspaceDto | null };
  'workspace.open': { payload: { path: string }; result: WorkspaceDto };
  /** Shows a folder picker for the folder a repository is cloned into; `null` when cancelled. */
  'workspace.pickCloneFolder': { payload: void; result: string | null };
  /**
   * Clones a git repository into a new folder of `parentFolder` and opens it. `name` is the new
   * folder's name; omitted, it is the repository's name taken from the URL.
   */
  'workspace.clone': {
    payload: { url: string; parentFolder: string; name?: string | null; signIn?: GitSignIn | null };
    result: WorkspaceDto;
  };
  /** Reopens the workspace from the previous session; `null` when there is none. */
  'workspace.openLast': { payload: void; result: WorkspaceDto | null };
  /**
   * The workspace folders opened recently, the most recent first. Folders that no longer exist are
   * dropped from the list.
   */
  'workspace.recent': { payload: void; result: RecentWorkspaceDto[] };
  /** Removes a folder from recently opened workspaces. */
  'workspace.recent.remove': { payload: { path: string }; result: null };
  /** Re-reads the open workspace from disk. */
  'workspace.tree': { payload: void; result: WorkspaceDto };
  /**
   * Finds requests by a fuzzy query over their names, paths, methods and URLs, best match first
   * (at most 50); an empty query lists the first requests in the tree's order.
   */
  'workspace.quickOpen': { payload: { query: string }; result: QuickOpenItemDto[] };
  /**
   * Searches the text of every request file and groups the matching lines by file. `fuzzy`
   * forgives typos (one for 4–6 characters, two for longer), the closest files first.
   */
  'workspace.search': {
    payload: { query: string; matchCase?: boolean; fuzzy?: boolean };
    result: WorkspaceSearchDto;
  };
  /** Shows the open workspace folder in the system file manager (File Explorer, Finder...). */
  'workspace.reveal': { payload: void; result: null };
  /** The formats `workspace.export` can write. */
  'workspace.exportFormats': { payload: void; result: ExportFormatDto[] };
  /**
   * Asks where to save, then exports the workspace's requests (and environments, without secret
   * values) for other apps; `null` when cancelled.
   */
  'workspace.export': {
    payload: { format: string; includeEnvironments: boolean };
    result: ExportResultDto | null;
  };
  /**
   * Asks for a file exported by another app (Postman, Insomnia, HAR, OpenAPI, JMeter) and imports it into
   * a new folder inside `folder` (`requests` or a folder inside it); `null` when cancelled.
   */
  'workspace.import': { payload: { folder: string }; result: ImportResultDto | null };
  'request.load': { payload: { path: string }; result: RequestDto };
  /**
   * The YAML of a request's file: as on disk when `path` is given, else as saving `request` would
   * write it.
   */
  'request.viewFile': { payload: { request: RequestDto; path?: string | null }; result: string };
  /** Shows the native file picker for a request body; `null` when cancelled. */
  'request.pickFile': { payload: void; result: PickedFileDto | null };
  /** Reads a `curl …` command into a request (not saved), with what it couldn't represent. */
  'request.parseCurl': { payload: { command: string }; result: ParsedCurlDto };
  /** Writes the request in the editor as a cURL command for a shell. */
  'request.copyAsCurl': {
    payload: {
      request: RequestDto;
      path?: string | null;
      folder?: string | null;
      /** Resolve `{{variables}}` with the selected environment (else keep them as written). */
      resolve: boolean;
      /** Write secret values and credentials as they are (else masked). */
      includeSecrets: boolean;
      shell: CurlShell;
    };
    result: string;
  };
  /** Picks files for the file fields of a form body; empty when cancelled. */
  'request.pickFiles': { payload: { multiple: boolean }; result: PickedFileDto[] };
  /** Describes the files a request body sends: size, missing, outside the workspace. */
  'request.inspectFiles': { payload: { paths: string[] }; result: RequestFileInfoDto[] };
  /** Saves a new request in a folder (`requests` or a folder inside it). */
  'request.create': { payload: { folder: string; request: RequestDto }; result: SavedRequestDto };
  /** Saves an existing request file; the result path differs if the file was renamed. */
  'request.save': { payload: { path: string; request: RequestDto }; result: SavedRequestDto };
  /** Copies a request next to it as "… copy", in a new file named after the copy. */
  'request.duplicate': { payload: { path: string }; result: SavedRequestDto };
  /** Moves a request file into `folder` (`requests` or a folder inside it), keeping its file name. */
  'request.move': { payload: { path: string; folder: string }; result: { path: string } };
  /** Deletes a request file. */
  'request.delete': { payload: { path: string }; result: null };
  /**
   * Shares a request, environment (`environments/<id>`) or run plan file through git, or keeps
   * it on this computer only: it is added to `.gitignore` and stops being tracked, so the next
   * commit removes it from the repository while the file stays on disk.
   */
  'sharing.set': { payload: { path: string; localOnly: boolean }; result: SharingDto };
  /**
   * Sends a request (saved or not) from the host and waits for the response. `id` is chosen by
   * the UI and can be passed to `request.cancel`. `path` is the request's file, whose history
   * keeps the response; `null` for an unsaved request.
   */
  'request.send': {
    /**
     * `folder`: for an unsaved request, the folder it will be saved in, whose headers and auth it
     * inherits (a saved request inherits those of its file's folder).
     */
    payload: { id: string; request: RequestDto; path?: string | null; folder?: string | null };
    result: ResponseDto;
  };
  /** The responses kept in a request's history, newest first. */
  'history.list': { payload: { path: string }; result: HistoryEntryDto[] };
  /** One response of a request's history. */
  'history.get': { payload: { path: string; id: string }; result: HistoryEntryDetailsDto };
  /** Deletes one response from a request's history (or all, without `id`); the result is what is left. */
  'history.delete': { payload: { path: string; id?: string | null }; result: HistoryEntryDto[] };
  /** Cancels a request being sent; the result says whether it was still being sent. */
  'request.cancel': { payload: { id: string }; result: boolean };
  /**
   * Asks where to save, then writes the body of the response to the send `id` exactly as it was
   * received; `null` when cancelled.
   */
  'response.saveBody': { payload: { id: string }; result: { path: string } | null };
  /** The cookies kept for an environment (`environment` is its id), without expired ones. */
  'cookie.list': { payload: { environment: string }; result: CookieDto[] };
  /** Reads the workspace-global variables (in `dynpost.yaml`), with this computer's secret values. */
  'globals.load': { payload: void; result: GlobalVariablesDto };
  /** Where secret values are kept and whether `.env` values are used. */
  'secrets.getSettings': { payload: void; result: SecretSettingsDto };
  /** Changes where secret values are kept; the open workspace's move there. */
  'secrets.setSettings': {
    payload: { storage: SecretStorage; useDotEnv: boolean };
    result: SecretSettingsDto;
  };
  /** Saves the workspace-global variables; secret values stay on this computer. */
  'globals.save': { payload: { globals: GlobalVariablesDto }; result: GlobalVariablesDto };
  /** Lists the client certificates set up for an environment (passphrases are never sent back). */
  'certificate.list': { payload: { environment: string }; result: ClientCertificateDto[] };
  /** Replaces the client certificates of an environment; a `null` passphrase keeps the stored one. */
  'certificate.save': {
    payload: { environment: string; certificates: ClientCertificateDto[] };
    result: ClientCertificateDto[];
  };
  /** Deletes one cookie from an environment's jar; the result is what is left. */
  'cookie.delete': {
    payload: { environment: string; name: string; domain: string; path: string };
    result: CookieDto[];
  };
  /** Deletes every cookie kept for an environment. */
  'cookie.clear': { payload: { environment: string }; result: null };
  /** The values requests captured for an environment, sorted by name. */
  'capture.list': { payload: { environment: string }; result: CapturedValueDto[] };
  /** Forgets one captured value (or all, without `name`); the result is what is left. */
  'capture.clear': {
    payload: { environment: string; name?: string };
    result: CapturedValueDto[];
  };
  /**
   * Obtains a new OAuth 2.0 token for the auth in the editor and the selected environment; the
   * authorization code grant opens the system browser and waits for the user to sign in.
   */
  'oauth2.token.get': { payload: { auth: AuthDto }; result: OAuth2TokenDto };
  /** The cached OAuth 2.0 token for the auth in the editor, or `null` (also for incomplete settings). */
  'oauth2.token.status': { payload: { auth: AuthDto }; result: OAuth2TokenDto | null };
  /** Forgets the cached OAuth 2.0 token for the auth in the editor. */
  'oauth2.token.clear': { payload: { auth: AuthDto }; result: null };
  /** Stops waiting for a browser sign-in; `true` when one was in progress. */
  'oauth2.signIn.cancel': { payload: void; result: boolean };
  /** Creates a folder inside `parent`: `requests`, `plans` or a folder inside one of them. */
  'folder.create': { payload: { parent: string; name: string }; result: FolderDto };
  /** Renames a folder within its parent; the result is its new path. */
  'folder.rename': { payload: { path: string; name: string }; result: FolderDto };
  /** Moves a folder into `parent` (`requests` or a folder inside it), keeping its name. */
  'folder.move': { payload: { path: string; parent: string }; result: FolderDto };
  /** Copies a folder with everything in it next to it as "… copy" ("… copy 2", … if taken). */
  'folder.duplicate': { payload: { path: string }; result: FolderDto };
  /** Deletes a folder with its requests; refused if it holds other files. */
  'folder.delete': { payload: { path: string }; result: null };
  /** The headers, auth and variables a folder (`requests` or a folder in it) sets, from its `_folder.yaml`. */
  'folder.settings.load': { payload: { path: string }; result: FolderSettingsDto };
  /** Saves the headers, auth and variables a folder sets; its `_folder.yaml` is removed when it sets nothing. */
  'folder.settings.save': {
    payload: { path: string; settings: FolderSettingsDto };
    result: FolderSettingsDto;
  };
  /** What requests and folders directly inside a folder inherit from it and the folders above. */
  'folder.settings.inherited': { payload: { path: string }; result: InheritedSettingsDto };
  /** The workspace's environments and the selected one. */
  'environment.list': { payload: void; result: EnvironmentListDto };
  /** Reads an environment, with the values of its secrets from this computer. */
  'environment.load': { payload: { id: string }; result: EnvironmentDto };
  /** Saves a new environment as a file named after it. */
  'environment.create': { payload: { environment: EnvironmentDto }; result: SavedEnvironmentDto };
  /** Saves an environment; the result id differs if the file was renamed. */
  'environment.save': {
    payload: { id: string; environment: EnvironmentDto };
    result: SavedEnvironmentDto;
  };
  /**
   * Copies an environment as "… copy" into a new file, with its secret values and client
   * certificates; a copy of a local-only environment is local-only too.
   */
  'environment.clone': { payload: { id: string }; result: SavedEnvironmentDto };
  /** Deletes an environment file and its stored secrets. */
  'environment.delete': { payload: { id: string }; result: null };
  /** Selects the environment requests are sent with; `null` selects none. */
  'environment.select': { payload: { id: string | null }; result: null };
  /** The open workspace's git status. */
  'git.status': { payload: void; result: GitStatus };
  /** Creates a git repository in the open workspace folder (`git init`). */
  'git.init': { payload: void; result: GitStatus };
  /**
   * Commits `paths`; without them, what is staged, or every change when nothing is (always
   * every change during a merge).
   */
  'git.commit': {
    payload: { message: string; paths?: string[] };
    result: { commitId: string; status: GitStatus };
  };
  /** Discards the uncommitted changes of `paths`: edits are reverted and new files deleted. */
  'git.discard': { payload: { paths: string[] }; result: GitStatus };
  /** Stages the changes of `paths` in git's index; without them, every change not fully staged. */
  'git.stage': { payload: { paths?: string[] }; result: GitStatus };
  /** Takes `paths` out of git's index, keeping the files; without them, every staged change. */
  'git.unstage': { payload: { paths?: string[] }; result: GitStatus };
  /** Pulls the current branch with a merge (never a rebase). */
  'git.pull': { payload: GitRemoteCommand; result: { outcome: PullOutcome; status: GitStatus } };
  /** Pushes the current branch, or publishes it when it has no upstream. Never forces. */
  'git.push': { payload: GitRemoteCommand; result: GitStatus };
  /** Downloads the remotes' latest commits without changing files, so `behind` is current. */
  'git.fetch': { payload: GitRemoteCommand; result: GitStatus };
  /** The commit identity git uses in the workspace. */
  'git.identity': { payload: void; result: GitIdentity };
  /** Sets the commit identity, for all of the user's repositories (`global`) or only this one. */
  'git.identity.set': {
    payload: { name: string; email: string; global: boolean };
    result: GitIdentity;
  };
  'git.conflict': { payload: { path: string }; result: GitConflict };
  /** Resolves one conflicted file; `edited` is refused while it still has conflict markers. */
  'git.resolve': { payload: { path: string; resolution: ConflictResolution }; result: GitStatus };
  /** Abandons the merge in progress (`git merge --abort`). */
  'git.abortMerge': { payload: void; result: GitStatus };
  /** A page of the commits that changed the workspace, newest first. */
  'git.log': { payload: { skip: number; limit?: number }; result: GitHistory };
  /** A commit with its full message and the workspace files it changed. */
  'git.show': { payload: { commitId: string }; result: GitCommitDetails };
  /** A file the commit changed, before and after it. */
  'git.commitFile': { payload: { commitId: string; path: string }; result: GitFileRevision };
  /** The committed and working tree versions of a changed file. */
  'git.diff': { payload: { path: string }; result: GitFileDiff };
  /** The local and remote-tracking branches, with the status. */
  'git.branch.list': { payload: void; result: GitBranches };
  /** Checks out a local branch; refused while there are uncommitted changes or a merge. */
  'git.branch.switch': { payload: { name: string }; result: GitBranches };
  /** Creates a branch at the current commit, optionally checking it out. */
  'git.branch.create': { payload: { name: string; switchTo: boolean }; result: GitBranches };
  /** Checks out a remote-tracking branch (`origin/x`) as a new local branch tracking it. */
  'git.branch.checkout': { payload: { name: string }; result: GitBranches };
  /** Deletes a local branch; one with unmerged commits only with `force`. */
  'git.branch.delete': { payload: { name: string; force: boolean }; result: GitBranches };
  /** Deletes a branch on its remote (`origin/x`), never forced; local branches are kept. */
  'git.branch.deleteRemote': {
    payload: { name: string; signIn?: GitSignIn | null };
    result: GitBranches;
  };
  /** Merges a local or remote-tracking branch into the current one; never rebases. */
  'git.branch.merge': {
    /** `remote`: whether `name` is a remote-tracking branch (a local branch can share its name). */
    payload: { name: string; remote: boolean };
    /** `conflictsOutsideWorkspace`: conflicted files outside the workspace folder (repository paths). */
    result: GitBranches & { outcome: MergeOutcome; conflictsOutsideWorkspace: string[] };
  };
  /** The stash entries, newest first, with the status. */
  'git.stash.list': { payload: void; result: GitStashes };
  /** Stashes every uncommitted change in the workspace, new files included. */
  'git.stash.push': { payload: { message?: string | null }; result: GitStashes };
  /** Applies a stash entry, and with `pop` drops it unless it conflicted; refused with changes. */
  'git.stash.apply': {
    payload: { id: string; pop?: boolean };
    /** `conflictsOutsideWorkspace`: conflicted files outside the workspace folder (repository paths). */
    result: GitStashes & { outcome: StashApplyOutcome; conflictsOutsideWorkspace: string[] };
  };
  /** Deletes a stash entry. */
  'git.stash.drop': { payload: { id: string }; result: GitStashes };
  /** The repository's worktrees, the main one first. */
  'git.worktree.list': { payload: void; result: GitWorktree[] };
  /** Asks for the folder a new worktree is created in; `null` when cancelled. */
  'git.worktree.pickFolder': { payload: void; result: string | null };
  /** Checks out a branch in a new worktree, copying secrets, `.env` and client certificates. */
  'git.worktree.add': {
    /** `createBranch`: create `branch` at the current commit instead of checking out an existing one. */
    payload: { parentFolder: string; name: string; branch: string; createBranch?: boolean };
    /** `warning`: what went wrong after the worktree was created, if anything. */
    result: { worktree: GitWorktree; worktrees: GitWorktree[]; warning: string | null };
  };
  /** Removes a worktree and its folder; its branch is kept. One with changes only with `force`. */
  'git.worktree.remove': { payload: { path: string; force?: boolean }; result: GitWorktree[] };
  /** The repository's remotes, sorted by name. */
  'git.remote.list': { payload: void; result: GitRemote[] };
  /** Adds a remote; nothing is fetched or pushed. */
  'git.remote.add': { payload: { name: string; url: string }; result: GitRemote[] };
  /** Renames a remote and/or changes its URL (passing the current values keeps them). */
  'git.remote.update': {
    payload: { name: string; newName: string; url: string };
    result: GitRemote[];
  };
  /** Removes a remote and its remote-tracking branches. */
  'git.remote.remove': { payload: { name: string }; result: GitRemote[] };
  /** Reads the app version and the platform it runs on. */
  'about.get': { payload: void; result: AboutInfo };
  /** Opens one of the About page's links in the system browser. */
  'about.openLink': { payload: { link: AboutLink }; result: null };
  /** Reads how the operating system formats dates and times. */
  'locale.dateFormat': { payload: void; result: DateFormat };
  /** Looks for a newer version of the app and downloads it, without installing it. */
  'update.check': { payload: void; result: UpdateStatus };
  /** Installs the downloaded update and restarts the app; on success no response arrives. */
  'update.restart': { payload: void; result: null };
  /** Closes the app window, which ends the app; the response may not arrive before it closes. */
  'app.quit': { payload: void; result: null };
  /** The window's title bar (the app's or the system's), platform and state. */
  'window.get': { payload: void; result: WindowStateDto };
  /** Minimizes the window. */
  'window.minimize': { payload: void; result: null };
  /** Hides the window to the tray, when closing it does that (the app keeps running). */
  'window.hide': { payload: void; result: null };
  /** Maximizes or restores the window (zooms it on macOS). */
  'window.toggleMaximize': { payload: void; result: null };
  /** Moves the window with the mouse pressed on the app's title bar, until it is released. */
  'window.startDrag': { payload: void; result: null };
  /** Resizes the window with the mouse pressed on one of its edges, until it is released. */
  'window.startResize': { payload: { edge: WindowEdge }; result: null };
  /** Uses the system's title bar (or the app's own) from the next start. */
  'settings.setTitleBar': { payload: { native: boolean }; result: AppSettingsDto };
  /** Lets several instances of the app run at once, or only one, from the next start. */
  'settings.setMultipleInstances': { payload: { allowed: boolean }; result: AppSettingsDto };
  /** Shows or removes the tray icon and what minimizing or closing does, at once. */
  'settings.setTray': { payload: TraySettingsDto; result: AppSettingsDto };
}

export type BridgeMessageType = keyof BridgeMessages;

export interface BridgeRequestEnvelope {
  id: string;
  type: BridgeMessageType;
  payload?: unknown;
}

export interface BridgeErrorShape {
  code: string;
  message: string;
  /**
   * What the error is about, when the UI can act on it: for `git.authentication_failed`, the
   * HTTP(S) URL git couldn't sign in to (`https://host`, maybe with `user@`).
   */
  target?: string | null;
}

/**
 * Credentials the user entered after git couldn't sign in to `url` (the error's `target`). Git
 * gets them for that host only, and the user's credential helpers save them once they work.
 */
export interface GitSignIn {
  url: string;
  username: string;
  password: string;
}

/** The payload of the git commands that contact a remote: credentials when retrying a sign-in. */
export interface GitRemoteCommand {
  signIn?: GitSignIn | null;
}

export type BridgeResponseEnvelope =
  { id: string; ok: true; payload: unknown } | { id: string; ok: false; error: BridgeErrorShape };

/**
 * The events the host sends unprompted (with no id). Keep in sync with `BridgeEventTypes` in
 * `src/Dynpost.Desktop/Bridge/BridgeMessages.cs`.
 */
export interface BridgeEvents {
  /**
   * Something outside the UI (an AI assistant, through the MCP server) changed the open
   * workspace: the files and folders at `paths`, or, with none, other state such as the selected
   * environment.
   */
  'workspace.changed': { paths: string[] };
  /** A load run of the plan at `path` started outside the UI (an AI assistant, through the MCP server). */
  'run.started': { path: string; runId: string };
  /** A scheduled run started, ended or couldn't start. */
  'run.scheduled': ScheduledRunNotice;
  /**
   * The user clicked the system notification of a run: show it in its plan's tab, opening its
   * workspace (`root`) first when another one is open.
   */
  'run.open': { root: string; path: string; runId: string };
  /**
   * Something outside the UI (an AI assistant) asks to open a workspace file in a tab: a request,
   * a run plan or an environment (whose `id` is its file name; for the others it is the path).
   */
  'item.open': { path: string; kind: 'request' | 'runPlan' | 'environment'; id: string };
  /**
   * The open workspace's files or git state changed — saved in the app, edited in another
   * program, or committed, checked out or staged with other git tools — so the git status may have.
   */
  'git.changed': Record<string, never>;
  /**
   * Request, environment, run plan or folder settings files of the open workspace changed on
   * disk — edited in another program, changed by git in a terminal, or saved by the app itself:
   * the files and folders at `paths` (workspace paths), or any of them when `paths` is `null`.
   */
  'workspace.filesChanged': { paths: string[] | null };
  /** The window was maximized or restored. */
  'window.stateChanged': WindowStateDto;
  /** The user chose Quit in the tray icon's menu: the window shows again, and the UI quits as its own Quit does. */
  'app.quitRequested': Record<string, never>;
}

export type BridgeEventType = keyof BridgeEvents;

export type BridgeEventEnvelope = {
  [K in BridgeEventType]: { event: K; payload: BridgeEvents[K] };
}[BridgeEventType];

/** Error codes the host can return. */
export const ERROR_CODES = {
  noWorkspace: 'no_workspace',
  notFound: 'not_found',
  invalidPath: 'invalid_path',
  invalidFile: 'invalid_file',
  invalidRequest: 'invalid_request',
  alreadyExists: 'already_exists',
  folderNotEmpty: 'folder_not_empty',
  io: 'io_error',
  updateFailed: 'update_failed',
  confirmationRequired: 'confirmation_required',
  networkError: 'http.network_error',
  timeout: 'http.timeout',
  cancelled: 'http.cancelled',
  alreadySending: 'http.already_sending',
  unknownMessage: 'unknown_message',
  badPayload: 'bad_payload',
  internal: 'internal_error',
  noHost: 'no_host',
} as const;
