# Dynpost

Dynpost is a lightweight, cross-platform desktop HTTP client — a simplified take
on Postman. Its difference: your collections are plain YAML files in a folder
you choose, and Dynpost can commit, pull and push that folder with git directly
from the app. No account, no cloud workspace, no proprietary export format.
Homepage: <https://carlescs.github.io/dynpost/>.

With Dynpost you can:

- **Build and send requests** — method, URL, query parameters, headers, auth
  (Basic, Bearer, API key, OAuth 2.0) and bodies (JSON, text, form-data,
  URL-encoded, GraphQL, binary), with `{{variable}}` values from the selected
  environment.
- **Inspect responses** — status, timing breakdown with redirects, headers,
  cookies, and a pretty-printed body with HTML, PDF and image previews.
- **Organize collections** — nested folders, drag and drop, Markdown docs per
  request, values captured from responses into variables, and side-by-side
  comparison of two requests or two run plans.
- **Sync with git** — status, diffs, commit, pull, push, branches, stashes and worktrees, with
  clear reporting of merge conflicts, using your existing git setup.
- **Load test** — `*.run.yaml` plans that send requests from concurrent
  virtual users, with live statistics and pass/fail thresholds, on demand or on a schedule.
- **Bring your collections** — import from Postman, Insomnia, HAR,
  OpenAPI/Swagger, JMeter and cURL; export for Postman, Insomnia, OpenAPI and HAR.
- **Work with an AI assistant** — an optional, built-in MCP server lets Claude
  and other AI assistants browse, edit and send your requests (see
  [AI assistants (MCP)](#ai-assistants-mcp)).

Secrets, cookies, tokens and other local state stay in a git-ignored
`.dynpost/` folder and never end up in the repository.

> **Status:** early development — usable day to day, but the file format and
> features may still change. See [Planned features](#planned-features) for
> what is done and what is next.

## Install

Download the file for your system from the
[latest release](https://github.com/carlescs/dynpost/releases/latest):

| System | File | How to install |
|---|---|---|
| Windows (x64) | `Dynpost-win-Setup.exe` | Run it. Dynpost installs for your user (no admin rights) and adds Start menu and desktop shortcuts; uninstall it from *Installed apps*. |
| macOS (Apple silicon) | `Dynpost-osx-Setup.pkg` | Open it and follow the installer. |
| Linux (x64) | `Dynpost.AppImage` | Make it executable (`chmod +x Dynpost.AppImage`) and run it; keep it wherever you like. |

Dynpost checks for a new version at startup and downloads it in the background;
when one is ready, a badge appears on the settings button and the settings menu
offers **Restart to update**. To look again without restarting, choose **Check
for updates** in the settings menu. Nothing is installed until you click
**Restart to update**. Builds run from source don't update themselves.

Dates and times (response history, cookies, commits, branches, load runs) are
shown in your operating system's regional format, including formats you
customized in its settings. On Linux the format follows the `LC_ALL`, `LC_TIME`
or `LANG` locale.

Dynpost needs [git](https://git-scm.com/downloads) for workspace sync, plus the
system webview: Windows 10 and 11 normally include the Microsoft Edge WebView2
Runtime, macOS includes WebKit, and Linux needs GTK 3, WebKitGTK 4.1 and
libnotify (on Ubuntu 24.04:
`sudo apt-get install libgtk-3-0t64 libwebkit2gtk-4.1-0 libnotify4`).

The builds are not code-signed yet, so Windows SmartScreen may warn about an
unrecognized app (*More info* → *Run anyway*), and macOS may refuse to open it
until you allow it in *System Settings* → *Privacy & Security*.

## Why Dynpost

- **Files first.** A collection is just a folder. Each request is one readable
  YAML file you can open, grep, review and edit with any tool.
- **Git native.** Share and version collections the same way you share code:
  commit, pull and push from inside Dynpost, using your existing git setup.
- **Local and private.** Secrets and response history stay on your machine and
  never end up in the repository.

## Planned features

- [x] Open a folder as a workspace and browse its requests
- [x] Clone a git repository from its URL and open it as a workspace
- [x] Create, rename, duplicate and delete (nested) collection folders, and move
      requests and folders between them with drag and drop
- [x] Duplicate requests, switch between recently used workspaces, and remove
      them from recents
- [x] Open the workspace folder in File Explorer (Finder on macOS, the default
      file manager on Linux) from the explorer's "More actions" menu
- [x] Quick open (Ctrl+P) and full-text workspace search, both forgiving typos (see
      [Finding requests](#finding-requests))
- [x] Request descriptions in Markdown (a **Docs** tab), imported and exported
- [x] Request editor: method, URL, query parameters, headers, auth and body
      (JSON, raw text, form-data, `x-www-form-urlencoded`, GraphQL; JSON and XML
      bodies can be prettified), saved as YAML files
- [x] Sending requests
- [x] Response viewer: status (hover any status code for its name and a short
      explanation), time, size, headers and a pretty-printed JSON or XML body, with HTML,
      PDF and image previews; copy or save the body, cookies set, a timing
      breakdown with redirects, and the request as sent
- [x] Optional cookie jar per environment (kept out of git)
- [x] Capture values from responses into variables (JSONPath or header, kept
      out of git)
- [x] Keep chosen requests, environments and run plans on this computer only,
      out of git (see [Local-only files](#local-only-files))
- [x] Collections as folders, with folder-level headers, auth and variables that apply to
      everything inside (see [Folder settings](#folder-settings))
- [x] Environments with `{{variable}}` substitution, workspace-global
      variables (see [Global variables](#global-variables)), and built-in variables
      such as `{{$uuid}}` and `{{$timestamp}}` (see [Built-in variables](#built-in-variables))
- [x] Auth helpers: Basic, Digest, Bearer token, API key and OAuth 2.0 (client
      credentials, and authorization code with PKCE in the system browser), and
      client certificates (mutual TLS) per environment
- [x] Local response history per request, compared with the latest response
      in a diff view (kept out of git, see [Response history](#response-history))
- [x] Compare two requests or two run plans, laid out like their editors or as
      text (see [Comparing requests and run plans](#comparing-requests-and-run-plans))
- [x] Watch the workspace folder, so edits made in other programs show up
      (see [Changes made outside Dynpost](#changes-made-outside-dynpost))
- [ ] Git sync: changed-file status and diffs, commit, pull, push, branches
      (switch, create, check out, delete), stashes, worktrees, remotes, and clear reporting of
      merge conflicts
- [x] Load runner: `*.run.yaml` plans that send requests from concurrent
      virtual users, with live statistics, pass/fail thresholds and comparison
      of two runs, and schedules that run plans in the background with a notification
      linking to the results (see [Load runs](#load-runs) and
      [Scheduled runs](#scheduled-runs))
- [x] Import from cURL, and copy requests as cURL (see [cURL](#curl))
- [x] Import from Postman, Insomnia, HAR, OpenAPI/Swagger and JMeter test
      plans; export for Postman, Insomnia, OpenAPI 3.0 and HAR
- [x] A built-in MCP server, off by default, so AI assistants can control the
      app (see [AI assistants (MCP)](#ai-assistants-mcp))
- [x] Minimize or close to the system tray and keep running in the background
      (see [Running in the system tray](#running-in-the-system-tray))

### Non-goals

Dynpost deliberately stays small. Out of scope for now: pre-request/test
scripting, functional collection runners, mock servers, cloud accounts and hosted team
workspaces (git is the collaboration layer).

## Workspace format

A workspace is a folder, usually a git repository:

```text
my-api/
├── dynpost.yaml            # workspace metadata: the layout version (`layout: 2`) and global variables
├── environments/
│   ├── dev.yaml
│   └── prod.yaml
├── requests/               # every request; a folder in it is a collection
│   ├── health.yaml
│   └── users/
│       ├── _folder.yaml    # optional folder-level defaults (headers, auth, variables)
│       ├── get-user.yaml
│       └── create-user.yaml
├── plans/                  # load run plans, organized in folders
│   └── perf/
│       └── checkout-smoke.run.yaml
├── uploads/                # anything else is yours: body files, data files, notes
│   └── report.pdf
└── .dynpost/               # local only, git-ignored: secrets, cookies, captured values, OAuth 2.0 tokens, history, run schedules, UI state
```

Requests and their collection folders live in `requests/`, run plans in
`plans/` and environments in `environments/`. Paths in files and in the app are
always relative to the workspace folder (`requests/users/get-user.yaml`), so a
run plan refers to a request as `requests/users/get-user.yaml` and a body file as
`uploads/report.pdf`. Dynpost leaves every other file and folder alone.

The request editor's **YAML** button shows the request's file, read-only, with a
**Copy** button: the file as it is on disk, or — while the request has unsaved
changes or was never saved — the YAML that saving it would write.

### Changes made outside Dynpost

Dynpost watches the workspace folder, so edits made elsewhere — in another
editor, or by `git checkout`/`git pull` in a terminal — show up without
reopening the workspace. The explorer tree, the environments, the run plans and
the git status follow them, and open tabs (requests, environments, folder
settings and run plans) reload on their own when they have no unsaved changes;
a tab whose file is deleted closes. When a tab has unsaved changes and its file
changes on disk, Dynpost asks whether to **Reload** it from disk or **Keep
mine** (saving then replaces the file). A file written with the content the tab
already has — such as Dynpost's own saves — changes nothing. Changes in
`.dynpost/` and git's own folder, and files outside `requests/`, `plans/`,
`environments/`, `dynpost.yaml` and `.gitignore`, are not followed.

### Moving from the old layout

Workspaces made by earlier versions kept requests, collection folders and run
plans anywhere in the workspace folder. The first time Dynpost opens such a
workspace it reorganizes it, and says what it did:

- Request files and `_folder.yaml` files move into `requests/`, keeping their
  folders (`users/get-user.yaml` → `requests/users/get-user.yaml`), and run plans
  move into `plans/` (`perf/smoke.run.yaml` → `plans/perf/smoke.run.yaml`).
  Empty collection folders move too (with their `.gitkeep`), and folders left
  empty are removed.
- A YAML file only counts as a request when it has a `method` or only request
  keys (`name`, `url`, `headers`, …), so other YAML files (CI or compose files,
  OpenAPI documents) stay where they are, as do all other files, such as body
  and data files, so the paths that point at them keep working.
- Run plans are updated to refer to the requests' new paths; only those paths
  change in the file, comments and formatting stay. Response history, saved
  runs and local-only settings follow the moved files.
- Nothing is overwritten: a file whose new place is already taken stays where
  it is and is listed.
- `dynpost.yaml` gets `layout: 2`, so it happens only once, and Dynpost also
  records it there for a workspace that had nothing to move. Nothing is
  committed: the moves show up in **Source control**, ready to review and
  commit. Teammates on an older version of Dynpost should update before they
  pull that commit.

### Folder names in lower case

The folders Dynpost reads by name, `requests/`, `plans/`, `environments/` and
`.dynpost/`, are always spelled in lower case, so a workspace works the same on
Linux, where file names are case-sensitive, as on Windows and macOS. A folder
spelled otherwise, such as `Requests/`, is renamed to `requests/` (unless a
`requests/` folder also exists) when the workspace is opened, and also while it
is open, when a pull, a branch switch or another app brings one in. When git
tracks the folder, Dynpost renames it with `git mv`, so the rename shows up in
**Source control**, ready to commit, even on file systems that ignore case; if git
can't rename it right then (during a merge, say), it is tried again later.

### Moving from Missive

Dynpost was called Missive before. Opening a workspace made under that name
renames its files: `missive.yaml` becomes `dynpost.yaml`, the local
`.missive/` folder becomes `.dynpost/` (secrets, cookies, history and other
local state come along), and the `.gitignore` line for `.missive/` is changed to
`.dynpost/`. A file or folder is left alone when its new name already exists. The
rename of `missive.yaml` and the `.gitignore` change show up in **Source
control**, ready to commit. Until Dynpost first saves its own settings, it
reads the ones Missive kept, such as recent workspaces and the MCP server's
settings.

Dynpost is packaged as a new app, so an installed Missive isn't replaced by an
update: install Dynpost from the
[latest release](https://github.com/carlescs/dynpost/releases/latest), then
uninstall Missive.

A request file:

```yaml
name: Create user
method: POST
url: "{{baseUrl}}/users"
headers:
  Content-Type: application/json
auth:
  type: bearer
  token: "{{apiToken}}"
body:
  type: json
  content: |
    {
      "name": "Ada Lovelace"
    }
```

Keys are always written in this order — `name`, `method`, `url`, `pathParams`,
`params`, `headers`, `auth`, `body`, `settings`, `capture`, `description` — and empty sections are
left out. Query parameters
use the same `name: value` form as headers. A parameter or header that is
disabled in the editor is kept in the file with a `~` prefix (so names cannot
start with `~`):

```yaml
params:
  page: "1"
  ~debug: "true"     # disabled
```

A `:name` segment in the URL's path is a path variable, and `pathParams` holds
its value in the same `name: value` form:

```yaml
url: "{{baseUrl}}/orgs/:org/users/:id"
pathParams:
  org: acme
  id: "{{userId}}"
```

The request editor's **Params** tab lists a row for each path variable of the
URL (rows come and go as you edit the URL). Values can use `{{variables}}`, and
are percent-encoded when sent, so `a/b` is sent as `a%2Fb` and can't add path
segments. A path variable without a value is left out of the file and sent as
written (`:id`). Only whole segments count — a name starts with a letter or `_`
and holds letters, digits, `_` and `-`, and may be followed by an extension
(`/:file.json`) — so ports (`localhost:8080`) and colons inside a segment are
not path variables. Postman imports and exports keep path variables, and OpenAPI
imports turn `/pets/{petId}` into `/pets/:petId`, with the parameter's example
as its value.

A request without `auth` inherits the auth of its folders (see
[Folder settings](#folder-settings)); `auth: { type: none }` sends no auth even
when a folder sets one. The other auth types are `basic` (`username`, `password`), `digest` (`username`, `password`), `bearer` (`token`),
`apiKey` (`key`, `value`, and `in: query` to send it as a query parameter
instead of a header) and `oauth2` (see [OAuth 2.0](#oauth-20)). Body types are `json`, `text`, `form`, `urlencoded`, `graphql` and `binary`.
`graphql` bodies store a GraphQL `query` and JSON `variables` separately and are sent as JSON POSTs.
`form` (multipart) and `urlencoded` bodies hold a list of `fields`, sent in
order. Each field has a `name` and either a `value` (text) or a `file` (a path);
then, when set, `fileName` (the file name sent for a file part, instead of the
file's own), `contentType` (a part's content type; for files it otherwise comes
from the extension), `encode: true` (`urlencoded` only: percent-encode the name
and value; without it they are sent as written) and `disabled: true` (kept but
not sent). A name may repeat, for example to send several files under one field.
A `binary` body stores a file path in `content` and sends that file as the whole
body. Relative paths are resolved from the workspace root and must stay inside
it; absolute paths are accepted but make requests non-portable. Use the request
editor's file pickers to insert workspace-relative paths where possible.

```yaml
body:
  type: graphql
  query: |
    query User($id: ID!) {
      user(id: $id) { name }
    }
  variables: |
    { "id": "{{userId}}" }
```

```yaml
body:
  type: form
  fields:
    - name: metadata
      value: '{"title": "Report"}'
      contentType: application/json
    - name: file
      file: uploads/report.pdf
      fileName: q3-report.pdf
    - name: debug
      value: "true"
      disabled: true
```

```yaml
body:
  type: urlencoded
  fields:
    - name: email
      value: ada@example.com
      encode: true          # sent as email=ada%40example.com
    - name: remember
      value: "1"
```

Older files kept these bodies as text in `content`, one `name=value` per line
(`name=@path;type=image/png` for a file). They still load and send the same
way, and are only rewritten as `fields` when you edit the body.

In the editor, `form` and `urlencoded` bodies are a table: one row per field
with a checkbox to send it or not, its name, its kind (text or file) and value,
and for multipart parts a content type and file name. Drag rows to reorder them;
**Choose…** and **Add files…** pick one or several files (several files become
rows under the same name) and each file row shows the file's name and size, or a
warning when it is missing, outside the workspace or an absolute path. **Bulk
edit** switches to the text form (`name=value` per line, `~` before a disabled
field, `name=@path;type=…;filename=…` for files) and back. The editor also shows
the `Content-Type` the body is sent with: Dynpost generates
`multipart/form-data; boundary=…` for `form` bodies and replaces a
`Content-Type` header you set, which it points out.

`settings` changes how the request is sent; only the values you set are
written, and the others are inherited from the request's folders (see
[Folder settings](#folder-settings)) or take the default:

```yaml
settings:
  timeout: "5s"          # default 60s; 0 waits for ever (up to 24h)
  followRedirects: false # default true
  maxRedirects: 5        # default 20 (at most 100)
  verifyTls: false       # default true; false accepts self-signed and invalid certificates
  httpVersion: "2"       # default 1.1; 2 asks for HTTP/2 and falls back to 1.1
```

They are edited in the request editor's **Settings** tab, which shows the
inherited value or the default next to each one; an emptied field goes back to
inheriting. With `httpVersion: "2"`, HTTP/2 is negotiated during the TLS
handshake, so plain `http://` requests still use HTTP/1.1. Load runs use the
same settings. Postman imports and exports keep whether redirects are followed
(and how many) and whether certificates are verified; timeouts and HTTP
versions are app-wide settings in Postman. A proxy can't be set yet: Dynpost
uses the operating system's proxy settings.

`capture` stores values from a successful response in variables, so a login
request can hand its token to the requests after it — declaratively, without
scripts:

```yaml
capture:
  token: $.access_token    # a JSONPath into the JSON body
  etag: header:ETag        # a response header
```

See [Capturing response values](#capturing-response-values).

`description` holds notes about the request in Markdown, edited in the request
editor's **Docs** tab (with an **Edit** and a **Preview** mode). It is written
last, as a block, so the docs live next to the request in git:

```yaml
description: |
  Creates a user. Needs the `admin` role.

  Returns `409` when the email is taken.
```

The preview renders GitHub-flavored Markdown but shows raw HTML as text and
images as their alt text, and links are not followed, so nothing is loaded from
the network.

New requests are saved as a file named after the request (`Create user` →
`create-user.yaml`, or `create-user-2.yaml` if that name is taken). Renaming a
request renames its file too, unless the file name was chosen by hand. The
explorer lists every `.yaml`/`.yml` file in `requests/` except `_folder.yaml`,
`*.run.yaml` plans and hidden files and folders; files that can't be read are
shown with an error instead of being hidden. Saving a request whose
content didn't change leaves its file untouched. Comments and keys Dynpost
doesn't know are not preserved when a request is saved with changes.

Folders are collections and can be nested. From the explorer you can create,
rename (F2) and delete them. Hovering a folder shows buttons for a new request
and a new sub-folder in it; its "…" button (or a right-click) opens a menu with
everything else: import into it, its settings, rename, duplicate and delete. Drag a request or a folder onto another folder
(or onto the "Drop here to move to the top level" zone that appears at the
bottom of the explorer, or its empty space) to move it there. While dragging, the
destination folder is outlined and marked "Move here", the dragged chip says where
the entry would go (or why it can't), and a collapsed folder opens when you hold
the entry over it for a moment; moved files keep their names, and nothing is moved if the destination already
has an entry with that name. To move several entries at once, select them with Ctrl+click
(Cmd+click on macOS) or Shift+click (a range) and drag any of them: the chip counts the others, and
Escape clears the selection. Open requests follow renamed and moved folders. Folder
names are kept as typed, but must work on Windows, macOS and Linux (no
`/ \ < > : " | ? *`, no leading dot or trailing dot, no reserved names such as
`CON`). Deleting a folder
removes the requests in it and only goes ahead when the folder holds nothing
else — request files, `_folder.yaml`, `.gitkeep` and OS files such as
`.DS_Store` — so other files you keep there are never deleted. Links, and
names Dynpost can't handle as workspace paths (such as `notes:2026.txt` or a
name with a backslash on Linux and macOS), also block the delete. Git doesn't
track empty folders, so a new folder appears in commits once it contains a
request.

Right-click a request or a folder in the explorer to duplicate it. A copied
request is named `… copy` (`Get user` → `Get user copy`) and saved next to the
original as `get-user-copy.yaml` (or `get-user-copy-2.yaml` if that is taken).
A copied folder is named `… copy` (then `… copy 2`, `… copy 3`, …) and holds a
byte-for-byte copy of everything in the original. A folder holding symbolic
links, or names that can't be used on every system (such as `a:b.txt` on
Linux), is not copied, so a copy is never silently incomplete. Duplicating only
writes new files and never changes existing ones.

### Folder settings

A collection folder can set headers, auth and variables for every request and
folder inside it, in an optional `_folder.yaml` (and `requests/_folder.yaml` sets
them for the whole workspace). It uses the same `headers` and `auth` keys as a
request file, in that order, followed by `variables`, written like `headers`,
and `settings`, written like a request's; a folder that sets nothing has no file:

```yaml
# requests/users/_folder.yaml
headers:
  Accept: application/json
  X-Team: core
auth:
  type: bearer
  token: "{{apiToken}}"
variables:
  usersUrl: "{{baseUrl}}/users"
  pageSize: "20"
```

The more specific level always wins:

- **Headers** add up from `requests/` down to the request's folder. A sub-folder's
  header replaces a parent's header of the same name (ignoring case), and a
  request's own header replaces both. Inherited headers are sent before the
  request's own. Disabled headers (`~Name`) are not sent, so they don't replace
  anything either.
- **Auth** comes from the closest level that sets one: the request's own auth,
  else its folder's, else that folder's parent's, and so on. A folder or request
  with `auth: { type: none }` stops it there: it and everything below that
  inherits it is sent without auth. When no level sets auth, the request is sent
  without.
- **Settings** (timeout, redirects, TLS, HTTP version) come one by one from the
  closest level that sets them: the request's own, else its folder's, and so on.
- **Variables** add up like headers (names are case-sensitive): a sub-folder's
  variable replaces a parent's of the same name. They are defaults: the selected
  environment's variables (and the values captured for it) win over them, and in
  load runs the CSV row wins over both. A folder variable's value can use
  environment variables and other folder variables (`{{baseUrl}}` above);
  variables that refer to each other in a loop are refused when sending.
  Disabled variables (`~name`) are not used, and folder variables can't be
  secret: `_folder.yaml` is shared through git.

Folder settings apply wherever a request is sent: from the editor (an unsaved
request uses the folder it will be saved in), by load runs, and through the MCP
server. Exports write each request with the headers and auth it inherits, since
other tools' formats don't have folder headers; folder variables are not
exported (the export says so), so their requests keep their `{{references}}`.

Open a folder's settings with **Folder settings** in its menu (the "…" button on
its row, or a right-click), or **Settings for all requests** in the explorer's
"More actions" menu (for `requests/` itself). They open in a tab with a
**Headers**, an **Auth**, a **Variables** and a **Settings** tab, which also list what the folder
itself inherits from the folders above. In the request editor, `{{references}}`
to its folders' variables are highlighted as defined, and their hover says which
folder sets them. The **Headers** tab lists the
headers inherited from folders below the request's own, struck through when the
request replaces them, and **Inherit from folder** (the default for new requests)
on the **Auth** tab shows which auth applies and which folder sets it.

An environment file (`environments/dev.yaml`):

```yaml
name: Development
color: green
cookieJar: true
variables:
  host: localhost:5000
  baseUrl: http://{{host}}
secrets:
  - apiToken
```

Keys are written in the order `name`, `color`, `cookieJar`, `variables`, `secrets`, and
empty sections and defaults (no color, `cookieJar: false`) are left out. `color` is one of `red`,
`orange`, `yellow`, `green`, `teal`, `blue`, `purple`, `pink` or `gray`. Variable names can't contain spaces or braces, and a
value can use other variables (`{{host}}` above); variables that refer to each
other in a loop are refused. `secrets` lists only the *names* of secret
variables: their values stay on each computer, in `.dynpost/secrets.yaml`, so
they are never committed. After cloning or pulling, each person enters their own
secret values in Dynpost:

```yaml
# .dynpost/secrets.yaml — local only
dev.yaml:
  apiToken: s3cr3t
```

The **Secrets** section of the settings page chooses where secret values are kept, for
every workspace (a per-user setting):

- **In the workspace** (the default), in the git-ignored `.dynpost/secrets.yaml`
  shown above.
- **In the system keychain**: Windows Credential Manager, the macOS Keychain, or
  the Secret Service on Linux (GNOME Keyring, KWallet; it needs libsecret's
  `secret-tool`). Each value is one item named `Dynpost:<workspace>/<environment
  file>/<variable>` (service `Dynpost` on macOS and Linux), and
  `.dynpost/keychain.json` lists their names, never their values. The option is
  greyed out when no keychain can be used.

After a change, each workspace's secret values move to the new place the first
time they are read (right away for the open workspace), and are removed from
the old one.

**Use values from the workspace's `.env` file** (off by default) gives a secret
that has no value on this computer the value of the `.env` variable with the
same name, for environments and globals alike. The file uses the usual
`NAME=value` lines (`export`, `#` comments and single or double quotes work);
Dynpost only reads it, and you should keep it out of git:

```sh
# .env — git-ignored
apiToken=s3cr3t
```

`cookieJar: true` makes requests sent with the environment keep cookies between
them (see [Sending requests](#sending-requests)); the cookies themselves are
local too, in `.dynpost/cookies.json`:

```json
{
  "dev.yaml": [
    { "name": "session", "value": "abc123", "domain": "localhost", "path": "/", "httpOnly": true }
  ]
}
```

Values that requests capture from responses are local as well, in
`.dynpost/captures.yaml`, with the same layout as `secrets.yaml`.

A `domain` with a leading dot (`.example.com`) is a cookie set with a `Domain`
attribute, sent to that domain and its subdomains; one without (`localhost`
above) was set without one and is sent to that host only.

The selected environment is remembered per workspace in `.dynpost/state.yaml`.
Whenever Dynpost writes to `.dynpost/`, it makes sure the workspace's
`.gitignore` contains `.dynpost/` (creating the file if needed), and git
operations skip `.dynpost/` regardless. Files are written with stable key order
and minimal noise so diffs stay small and merges stay easy. The format is still
evolving.

## Environments

Pick the environment requests are sent with from the header, or from the
**Environments** view in the activity bar, which also lists every file in
`environments/` and creates new ones. Clicking an environment there selects it;
its pen icon opens it in an editor tab, next to the open requests: its name, and a table of variables, each
of which can be marked **Secret**. New environments are saved as a file named after them
(`Staging` → `staging.yaml`); renaming one renames its file too, unless the file
name was chosen by hand, and its secret values, cookies, captured values and
selection follow. Deleting an environment also removes its stored secret values,
cookies, captured values and OAuth 2.0 tokens.

To start a new environment from an existing one (say, `Staging` from `Production`),
use its **Clone** button, in the **Environments** view or its editor. The copy,
`Staging copy` in `staging-copy.yaml`, opens in a tab with the same variables,
color and cookie-jar switch, and gets the original's secret values and client
certificates on this computer; a copy of a local-only environment is local-only
too. Cookies, captured values and OAuth 2.0 tokens are not copied, and unsaved
changes in the original's tab are left out.

To tell environments apart at a glance, give each one a **Color** in its editor
(say, red for production). The selected environment's color runs along the bottom
of the header and outlines the picker there, and each environment shows it next
to its name in the **Environments** view and on its editor tab. The color is
saved in the environment file, so the whole team sees the same one.

### Global variables

**Globals**, at the top of the **Environments** view, holds variables for every
request: they apply with any environment, and when none is selected. They are
kept in the workspace's `dynpost.yaml`, written like an environment's
`variables` and `secrets` (Dynpost keeps the file's other keys, such as
`layout`, as they are), and secret values stay on each computer, in
`.dynpost/secrets.yaml`:

```yaml
# dynpost.yaml
layout: 2
variables:
  apiVersion: v2
  baseUrl: https://{{host}}/{{apiVersion}}
secrets:
  - licenseKey
```

When several places set the same variable, the most specific one wins:

1. a value captured from a response (for the selected environment),
2. the selected environment's variable,
3. the closest folder's variable (see [Folder settings](#folder-settings)),
4. the global variable.

A global's value can use the selected environment's variables (`{{host}}`
above) and other globals; an environment's can use globals. In load runs, a CSV
column wins over all of these. The request editor's hover says when a value
comes from the globals.

**Keep cookies between requests** turns on the environment's cookie jar (off by
default). Cookies that responses set, including redirects on the way, are then
kept and sent with later requests using the environment, following the usual
domain, path, expiry and `Secure` rules, so APIs that log in with a session
cookie work as in a browser. A `Cookie` header you set yourself is still sent,
with the jar's cookies added after it. The editor lists the kept cookies, where
each can be deleted, or all cleared at once; turning the jar off and saving
forgets them.

**Client certificates** (mutual TLS): an environment can present a TLS client
certificate to `https` servers that ask for one. Add one in the environment
editor with the host it is for (`api.example.com`, `*.example.com` for any
sub-domain, `host:8443` for one port, or empty for every host), the certificate
file — PKCS#12 (`.pfx`, `.p12`) or PEM — the PEM private key file when the key
is in its own file, and the passphrase of the PKCS#12 file or encrypted key.
Requests (and load runs) sent with the environment use the first certificate
whose host matches. Paths can be workspace-relative or absolute. Certificates
are saved with their own **Save certificates** button, apart from the
environment file, and are kept on this computer only, in
`.dynpost/certificates.json`; passphrases are never shown again (type a new one
to replace it). They follow a renamed environment and are deleted with it.

```json
{
  "dev.yaml": [
    { "host": "api.example.com", "certificate": "certs/client.pfx", "passphrase": "s3cr3t" },
    { "certificate": "/home/ada/certs/client.pem", "key": "/home/ada/certs/client.key" }
  ]
}
```

In the request editor, `{{variable}}` references are highlighted in the URL and
body: in violet when the selected environment defines them, in red when it
doesn't. Hover over one to see its value (secret values are not shown).

### Built-in variables

Names starting with `$` are built-in variables, generated when the request is
sent, without any scripting:

| Variable | Value |
| --- | --- |
| `{{$uuid}}` | a random UUID (version 4) |
| `{{$timestamp}}` | the current time in Unix seconds |
| `{{$isoTimestamp}}` | the current time in ISO 8601, UTC (`2026-11-15T09:30:00.000Z`) |
| `{{$randomInt}}` | a random whole number from 0 to 1000 |
| `{{$randomInt 1 100}}` | a random whole number from 1 to 100 (both included) |

Each reference gets one value per send: a request that uses `{{$uuid}}` in its
URL and in a header sends the same id in both, and the next send (or the next
request of a load run) gets a new one. They work wherever variables do,
including environment and folder variable values (`requestId: "{{$uuid}}"`) and
load-run body files. The editor highlights them in teal, and their hover says
what they hold; an unknown `$` name is shown in red and stops the request from
being sent. A variable an environment defines with the same name wins over the
built-in one. Postman's `{{$guid}}`, `{{$randomUUID}}`, `{{$timestamp}}`,
`{{$isoTimestamp}}` and `{{$randomInt}}`, and Insomnia's `{% uuid %}` and
`{% now 'unix' %}`/`{% now 'iso-8601' %}` tags, become these on import, and
exports write them back the way each tool names them.

## Keyboard shortcuts

On macOS, use Cmd wherever Ctrl is listed. **F1**, or *Keyboard shortcuts* in
the settings menu, lists them in the app.

| Shortcut | Action |
| --- | --- |
| Ctrl+Enter | Send the request |
| Ctrl+S | Save the active request, environment or run plan |
| Ctrl+N | New request |
| Ctrl+O | Open a workspace folder |
| Ctrl+W, Ctrl+F4 | Close the open settings, conflict, commit, diff or comparison, or else the active tab (asking first if it has unsaved changes) |
| Ctrl+Tab, Ctrl+PageDown | Next tab |
| Ctrl+Shift+Tab, Ctrl+PageUp | Previous tab |
| Ctrl+B | Show or hide the sidebar |
| Ctrl+P | Quick open: find a request by name, path, method or URL |
| Ctrl+Shift+F | Search the text of every request |
| Ctrl+1 … Ctrl+4 | Explorer, Environments, Load runs, Source control |
| Ctrl+, | Settings |
| F1 | Keyboard shortcuts |
| Ctrl+Q | Quit Dynpost (asking first if tabs have unsaved changes or load runs are running; desktop app only) |

Shortcuts don't apply while a dialog is open.

Right-click an editor tab for **Close**, **Close others**, **Close to the
right**, **Close saved** and **Close all**; closing several tabs asks once
before discarding unsaved changes. A middle click closes a tab, and when the
tabs don't fit, the mouse wheel scrolls them sideways.

The views in the activity bar (the icons on the left) can be put in any order:
drag an icon to its new place, or focus it and press Alt+Up or Alt+Down. The
order is remembered in your user settings, and the small reset icon at the
bottom of the activity bar puts the views back in their default order. Ctrl+1 … Ctrl+4 keep opening the
same views whatever their order.

## Window

The header is the window's title bar: drag it to move the window (snapping and
the system's move gestures still apply) and double-click it to maximize or
restore the window. On Windows and Linux it ends with **Minimize**,
**Maximize**/**Restore** and **Close** buttons (**Close** asks first, like
Ctrl+Q, when tabs have unsaved changes or load runs are running), and the window
is resized from its edges as usual. On macOS the window keeps its traffic-light
buttons, shown in the header's top-left corner.

To use the operating system's title bar instead, turn on **System title bar**
on the settings page (**General**); the change applies the next time Dynpost starts. It is
kept in your user settings.

### One instance at a time

Starting Dynpost while it is already running shows the window that is open (also
from the system tray) instead of opening a second one. To run several at once, for
example with a different workspace in each, turn on **Allow multiple instances**
on the settings page (**General**); it applies from the next time you start
Dynpost and is kept in your user settings. If the running Dynpost doesn't answer
within a few seconds, a new window opens anyway.

### Running in the system tray

Dynpost can keep running in the background with its window hidden, so requests
already sent, load runs and the [MCP server](#ai-assistants-mcp) carry on. Turn
on **Minimize to tray** and/or **Close to tray** on the settings page (**General**; they apply
at once and are kept in your user settings). While either is on, Dynpost has an
icon in the system tray — the notification area on Windows, the menu bar on
macOS — and minimizing or closing the window, as you chose, hides it there
instead (on macOS the Dock icon goes too). Click the icon (or choose **Show
Dynpost** in its menu) to bring the window back; **Quit Dynpost** in its menu
quits, asking first like Ctrl+Q when tabs have unsaved changes or load runs
are running. Ctrl+Q always quits.

On Linux the icon is an AppIndicator when `libayatana-appindicator3` (or
`libappindicator3`) is installed; GNOME shows these with its AppIndicator
extension. Without it, Dynpost falls back to GTK's tray icon, which only
desktops with a legacy (XEmbed) tray show; when no tray shows the icon, the
window is minimized rather than hidden, so it is never lost.

## Finding requests

**Quick open** (Ctrl+P, or *Open request…* in the header) finds a request as you
type by its name, file path, method or URL, forgiving typos: none in words of up
to 3 characters, one in words of 4 to 6, two in longer ones (`helth` finds
*Health check*). The best matches come first: exact ones before ones with typos,
and names before URLs and methods, then paths. Words separated by spaces can
match different things: `post users` finds a POST request whose name or URL
mentions users. Use the arrow keys and Enter, or click, to open the request.

The **Search** view (the magnifier in the activity bar, or Ctrl+Shift+F) finds
text in every request file — URLs, parameters, headers, auth, bodies and
descriptions — and lists the matching lines grouped by request. *Fuzzy* (the
wand button, on by default) forgives typos as quick open does, so `autorization`
finds `Authorization`, and lists the requests with the closest matches first;
turn it off to find only the exact text, in the explorer's order. *Match case*
(the **A** button) makes letter case count. Click a request or a line to open
it. The search reads the files on disk, so it doesn't see unsaved edits, and it
stops after the first 1000 matching lines (refine the search to see the rest).

## Comparing requests and run plans

To compare two requests, select both in the explorer with Ctrl+click (Cmd+click
on macOS) or Shift+click, then right-click one of them and choose **Compare
selected**. The option only appears when exactly two requests are selected. Run plans are compared the same way from the **Load runs** view.

The comparison replaces the editor area until you close it (✕ or Ctrl+W) or
open a tab. It can be shown two ways:

- **Visual** — laid out like the editor, read-only, with what differs marked.
  For requests: the name, method and URL, and each tab (params, headers, auth,
  body, settings, captures, docs), with the number of differences on each tab.
  For run plans: the name and each section of the plan form (requests with
  their weights and whether they are sent, environments, load, data, bodies,
  assertions and thresholds), with added, removed and changed rows marked.
- **Text** — the two YAML files side by side (or inline, with **Side by side**
  off), with the differences highlighted.

The swap button (⇄) exchanges the sides. A request or plan open in a tab with
unsaved edits is compared as edited (marked *unsaved edits*); otherwise the
files on disk are compared, and the comparison follows changes made to them.
A plan whose text can't be read as a plan is compared as text only.

## cURL

**Paste a cURL command** into a request's URL field and Dynpost fills in the
request from it (its name, docs and captures stay), or use **New request from
cURL…** in the explorer's "More actions" menu to open it as a new request. It
reads bash/zsh quoting (single and double quotes, `$'…'`, `\` line breaks),
Windows cmd (`^` line breaks and escapes) and PowerShell (`curl.exe`, backtick
line breaks), and the options that describe a request: `-X`, `-H`, `-d` /
`--data` / `--data-raw` / `--data-binary` / `--data-urlencode`, `--json`, `-F` /
`--form-string`, `-u` (with `--digest` for Digest auth), `-G`, `-I`, `-A`, `-e`,
`-b`, `-k`, `--max-time`, `--max-redirs` and `--http2`. A JSON `-d` becomes a
JSON body, `name=value&…` data a `urlencoded` body, `-F` fields a `form` body
(`@file` parts as file fields), and an `Authorization: Bearer`/`Basic` header the
matching auth. Options that only change what curl prints (`-s`, `-v`, `-o`, …)
are ignored; anything else is listed in a note.

The request editor's **cURL** button copies the request as a command, with the
headers and auth of its folders:

- **Copy as cURL** resolves `{{variables}}` with the selected environment (and
  the folders' and globals'), with secret values and credentials masked
  (`••••••`), so it is safe to share.
- **Copy as cURL with secrets…** writes them as they are, after asking.
- **Copy as cURL with variables as written** keeps `{{variables}}`, like the
  request file.

Pick the shell it is quoted for at the bottom of the menu: bash/zsh, cmd
(`^` line breaks; cmd can't break a quoted value over lines, so line breaks in
bodies become spaces) or PowerShell (`curl.exe`, backtick line breaks); it is
PowerShell on Windows and bash/zsh elsewhere until you change it. File bodies
and parts point at the file's full path, and OAuth 2.0 requests get an
`<access token>` placeholder.

## Sending requests

**Send** (or Ctrl+Enter) sends the request as it is in the editor, saved or
not; **Cancel** stops it. Requests are sent by the .NET backend, so browser
rules such as CORS don't apply. When sending:

- Enabled query parameters are appended to the URL, which gets `http://` if it
  has no scheme. Disabled parameters and headers are left out.
- `{{variable}}` references in the URL, parameters, headers, auth and body are
  resolved first with the selected environment. A request that uses a variable
  the environment doesn't define (or a secret with no value on this computer)
  is not sent; the undefined names are listed with a hint on where to set them.
- The headers and auth of the request's folders are applied (see
  [Folder settings](#folder-settings)).
- Auth adds an `Authorization` header (Basic or Bearer) or the API key header or
  query parameter. Digest auth sends the request without credentials first and,
  when the server answers 401 with a `Digest` challenge, sends it again with the
  answer (MD5 or SHA-256, and their `-sess` variants; `qop=auth` or `auth-int`);
  the 401 itself isn't shown (Postman and Insomnia imports and exports, and
  OpenAPI imports, keep Digest auth). A header you set yourself (or a folder
  sets) takes precedence. OAuth 2.0 first
  gets a token if it needs one (see [OAuth 2.0](#oauth-20)). JSON, text and
  `urlencoded` bodies get a matching `Content-Type` unless you set one;
  multipart `form` bodies always get `multipart/form-data` with the boundary. A
  `form` body whose file field has no file, or whose file is outside the
  workspace, is not sent.
- A `User-Agent: Dynpost` header is added unless you set one. Compressed
  responses (gzip, deflate, Brotli and Zstandard) are decompressed. No cookies are kept between requests unless the
  environment's cookie jar is on. A request times out after 60 seconds, unless
  its settings say otherwise.
- Up to 20 redirects are followed (the request's settings can change that or
  turn redirects off), never from `https` to `http`. A 303, or a
  301/302 answering a POST, continues as a GET without a body; 307 and 308 keep
  the method and body. The `Authorization` header is not sent on to the new
  location.

The response pane shows the status, the time until the whole body was read, the
body size and these tabs:

- **Body**, described below. **Copy** copies a text body as shown, and **Save**
  writes the body to a file exactly as it was received (the bytes, not the
  decoded text), suggesting a name from `Content-Disposition`, or from the URL
  and `Content-Type` (`/users` answered with JSON → `users.json`).
- **Headers**, in the order received.
- **Cookies**: the cookies the response (and any redirect before it) set, with
  their domain, path, expiry and flags.
- **Timing**: where the time went — DNS lookup, TCP connect, TLS handshake,
  waiting for the first byte, and download — and the redirects followed, each
  with its status, URL and `Location`. Connection phases are left out when no
  new connection was needed.
- **Request**: the request as it went on the wire after redirects: the resolved
  URL and the final headers, with `{{variables}}` substituted and including
  those Dynpost and the connection add (`Host`, `User-Agent`,
  `Accept-Encoding`, `Content-Type`, `Content-Length`, `Cookie`, auth), one
  line per header as sent. The tab shows how many headers were sent. When the
  request was redirected, every request is listed in order: `Authorization`
  is not sent on to a redirected location, so only the first one carries it.
  Credentials (`Authorization`, the API key) and the values of secret variables
  are masked. A multipart body is summarised part by part (name, file name,
  content type and size) rather than shown.

Request and response bodies are shown in the Monaco
editor with syntax highlighting (JSON, XML, HTML, JavaScript, CSS, YAML,
GraphQL and Markdown, chosen from the body type or the response's
`Content-Type`); JSON request bodies are also validated as you type. A raw text
request body is highlighted as XML when it starts with `<`, as JSON when it
starts with `{` or `[`, and otherwise by the request's (or its folders')
`Content-Type` header. **Prettify** (next to the body types, above GraphQL
variables, in the editor's right-click menu, or Shift+Alt+F) re-indents a JSON
or XML request body as one edit that Ctrl+Z undoes; it leaves the body alone and
says so when it isn't valid. The right-click menu offers only what applies to
the editor: **Prettify**, **Copy JSONPath** in a JSON response, and cut, copy
and paste. JSON and XML responses are pretty-printed (switch
to **Raw** for the original text), and their objects, arrays and elements can be
folded with the arrows in the gutter. Prettifying only changes whitespace:
`{{variables}}` stay where they are (also as bare JSON values, as in
`"id": {{userId}}`), and numbers, string escapes, duplicate keys, entities,
comments and CDATA are kept as written — an id too large for JavaScript is
shown exactly as received.
**Find** (or Ctrl+F in the body) searches the body, with Monaco's options for
case, whole words and regular expressions. A pretty JSON body can be narrowed
with a JSONPath in the filter box above it — `$.items[*].id`, `$..name`,
`$.items[0:5]`, `$.items[?(@.price < 10)].name` (filters compare a child with a
number, a quoted string, `true`, `false` or `null`, or test that it exists) —
which shows the value it names, or the list of matches with their count. While
you type, it suggests the keys that can follow the path so far (after `.`, `..`,
`[` or `['`) and `[*]` for arrays: arrows pick one, Enter or Tab takes it,
Ctrl+Space shows the list again; Esc closes the list, then clears the filter,
and **Raw** still shows the whole body. Right-click a key or value
and pick **Copy JSONPath** to copy its path (`$.items[2].id`). HTML
responses are previewed rendered in a sandboxed frame that runs no scripts and
loads nothing from the network
(switch to **Source** for the markup), PDFs are rendered with pdf.js (at 100% by default,
fit to page or width, or zoomed, also with Ctrl+wheel, with selectable text;
a signed PDF gets a button listing its digital signatures as the file describes them, which are
**not verified**), images (SVG too, with **Source** for its
markup) are shown in an image viewer with the same zoom and fit controls over a checkerboard that
shows transparency, and other binary bodies
are not shown (use **Save** to get them). Bodies over 20 MB are cut off. Responses are kept in memory per open
request only; nothing is written to the workspace. The bodies of the latest
responses (up to 64 MB in all) are kept by the backend so they can be saved.

## OAuth 2.0

Pick **OAuth 2.0** on a request's **Auth** tab to have Dynpost get the access
token for you and send it as a Bearer token — the "get a token first" step
other clients need a script for. Two grants are supported:

- **Client credentials**: the app signs in as itself with its client id and
  secret. Dynpost asks the token endpoint for a token the first time you send,
  and again whenever it has expired.
- **Authorization code (PKCE)**: a user signs in. **Get new token** opens the
  sign-in page in your system browser and waits (up to 5 minutes, or until you
  click **Cancel**) for the authorization server to redirect back to Dynpost on
  a loopback address — `http://127.0.0.1:<free port>/callback`, or the
  **Redirect URL** you set if the client only allows a registered one (it must
  be an `http` URL on `127.0.0.1`, `localhost` or `[::1]`). PKCE (`S256`) and a
  random `state` are always used. Sending without a token asks you to sign in;
  an expired token is renewed with its refresh token when there is one.

```yaml
auth:
  type: oauth2
  grant: authorizationCode     # or clientCredentials
  authUrl: https://auth.example.com/authorize
  tokenUrl: https://auth.example.com/oauth/token
  redirectUri: http://127.0.0.1:8765/callback   # optional
  clientId: dynpost
  clientSecret: "{{clientSecret}}"
  scope: openid profile
  audience: https://api.example.com             # optional, for Auth0 and similar
  credentials: body            # optional: send the id and secret as form fields
```

Keys are written in that order, and empty ones and `credentials: header` (the
default, a Basic `Authorization` header to the token endpoint) are left out;
`authUrl` and `redirectUri` only apply to the authorization code grant. Every
value can use `{{variables}}`: keep the client secret in a **secret** variable
of the environment so it never reaches the request file or git.

Tokens are kept on this computer only, per environment, in
`.dynpost/oauth2-tokens.json` (with their refresh tokens and expiry), and are
shared by every request with the same token URL, authorization URL, client id,
scope and audience. They follow a renamed environment and are deleted with it.
The Auth tab shows whether there is a token and when it expires; **Clear**
forgets it. Like other credentials, the token is masked in the response's
**Request** tab.

## Capturing response values

A request's **Capture** tab lists variables to fill from its response: each
row names a variable and where its value comes from, either a JSONPath into the
JSON body or a header:

| From | Captures |
| --- | --- |
| `$.access_token` | the `access_token` property of the body |
| `$.data.items[0].id`, `$['odd key']` | nested properties and array items |
| `$` | the whole body |
| `header:ETag` | the first `ETag` header (names are case-insensitive) |

Only that subset of JSONPath is supported — no wildcards, filters or recursive
descent — so a capture always names a single value. Strings are captured as
they are, numbers and booleans as written, and objects and arrays as compact
JSON; a `null` or missing value captures nothing.

After a successful (2xx) response, the captured values are stored for the
selected environment, on this computer only (`.dynpost/captures.yaml`), never in
tracked files. They take precedence over the environment's own values of the
same variables, so the next requests use `{{token}}` straight away; hovering a
reference says when its value was captured, and a captured value of a secret
variable is masked like any secret. Responses with another status capture
nothing, so an error never overwrites a good token, and without a selected
environment nothing is stored. The response's **Captures** tab shows what each
rule captured, or why it captured nothing. The environment editor lists the
captured values, where each can be forgotten (bringing back the environment's
value), or all at once.

Captures are not imported or exported: other tools express them as scripts.

## Response history

Every response to a saved request is kept on this computer, in the workspace's
git-ignored `.dynpost/history/` folder. The **History** button in the response
panel lists the responses kept for the request, newest first, with their
status, time, duration and size. Select one to see its body (pretty-printed
when it is JSON or XML) or its status line and headers, and tick **Compare with
current response** to see the differences from the response in the viewer in a
diff editor. Responses can be deleted one by one, or all at once with **Clear**.
Requests that have never been saved have no history.

The history follows its request when the request is renamed (with its file),
moved, or its folder is renamed or moved, and is deleted with the request or the
folder. It is kept per request file, so a file renamed or moved outside Dynpost
starts a new history.

What is written to disk is the response as shown, with the request as sent
(credentials already hidden). Cookie values (in `Set-Cookie` headers and the
cookies list) and the values of the environment's secret variables are hidden
too. The **Response history** section of the settings page turns the history off, and sets
how many responses are kept per request (20 by default) and the largest body
kept (1 MB by default): longer text bodies are cut off and larger binary bodies
are left out. When a workspace's history passes 256 MB, its oldest responses
are dropped. These settings are per user, in Dynpost's own settings file.

`.dynpost/history/index.json` lists the entries of each request file; each
response is a JSON file next to it, named after its entry id:

```json
{
  "requests/users/get-user.yaml": [
    {
      "id": "20261107T120000000-1a2b3c4d",
      "sentAt": "2026-11-07T12:00:00+00:00",
      "method": "GET",
      "url": "https://api.example.com/users/1",
      "status": 200,
      "statusText": "OK",
      "durationMs": 120,
      "size": 85,
      "contentType": "application/json",
      "bytes": 1460,
      "bodyOmitted": false
    }
  ]
}
```

## Load runs

A load run sends a chosen set of requests repeatedly from several concurrent
virtual users and reports latency percentiles, throughput and errors. The plan
is a git-tracked `*.run.yaml` file (open it from the **Load runs** view in an
editor tab, next to the open requests and environments, and edit it with a
visual form or as YAML text; the form keeps comments and unknown keys). Each open
plan follows its own run, so several plans can run at once; a running plan's tab
can't be closed until it stops. Results
are saved locally under `.dynpost/runs/` and never committed. Runs use the
environment selected in the app, or the plan's own `environments` when it lists
some, and send no cookies. Like requests, a plan whose file is
named after it (`checkout-smoke.run.yaml` for "Checkout smoke") is renamed
along with it, and its earlier runs follow; files with hand-picked names keep
them. Deleting a plan (the trash button next to it in the list or in its
editor) removes its file and its saved runs, after asking; a plan can't be
deleted while it is running.

Plans live in the workspace's `plans/` folder and are organized in folders inside it, like
requests in `requests/`. The **Load runs** view shows them as a tree. Its header makes a new plan or
folder at the top; hover a folder to make a plan or a sub-folder in it, rename it (F2) or delete
it (Delete), and right-click it to duplicate it as "… copy". Drag a plan or a folder onto
another folder, or onto the drop zone at the bottom (or empty space) for the top level, to move
it; as in the explorer, Ctrl+click and Shift+click select several to drag together, and the drag
shows the destination. A plan keeps its earlier
runs when it or its folder is renamed or moved; deleting a folder deletes its plans and their
runs, after asking. A folder with a running plan can't be renamed, moved or deleted.

The visual form lists the requests as steps you can drag into order (and picks
their order, with each request's weight and share for a random pick), sums up the
load (users × iterations × requests) and sketches the users over time with the
ramp-up. Next to it, the results dashboard follows the run live: headline
numbers, requests per second and average latency over time (hover a second for
its numbers), each threshold with its verdict, latency statistics (a switch
shows them per request, per environment when the plan lists environments, or
only for the whole run), status codes, error reasons, the failed and slowest requests (expand
one for its data row, body file and response) and the earlier runs of the plan.
Hover an earlier run and press its trash button to delete it with its request
log and saved responses, or press **Clear** above the list to delete them all. To delete several,
tick their checkboxes (shift-click ticks a range, the box above the list ticks every run) and press
**Delete** above the list. Deleting always asks first, keeps the plan itself, and waits until a
running plan stops.

To compare two runs, tick both and press **Compare** above the list. The older
run is the baseline. The dashboard then shows, for the whole run, the request
count, error rate, average, median, p90, p95, p99 and maximum latency and the
throughput of both runs with the change. The error rate changes in percentage
points; the other metrics change as a percentage of the baseline. Below that, a
table per request (and per environment when the plans list environments) shows
the error rate, median, p95, p99 and throughput of the compared run with their
changes. A request that only one of the runs sent is marked as such. Better
changes are green and worse ones red. Small changes count as noise and stay
grey: latencies within 5% or half a millisecond, throughput within 5%, and error
rates within a tenth of a point. Close the comparison, or show a run, to get
back to the dashboard.

The **Requests** tab next to **Dashboard** (or the **All requests** link on the
dashboard) shows a table of every request the run sent, in the order they
finished: time into the run, virtual user, iteration, method and URL, status,
latency and result. Click a row for its data row, body file, failure and a preview of the
response, and filter to the failed requests. The table scrolls through the whole
log: only the rows in view are rendered, and the log is read 100 requests at a
time as you scroll to them. It follows a live run too. The first 10,000 requests of a run are kept, in
`.dynpost/runs/samples/<run id>.json`.

The response preview keeps only the start of each body. To keep whole responses,
turn on **Save whole responses** in the plan (`saveResponses: true`): the body
of each logged request is written to
`.dynpost/runs/responses/<run id>/<n>.<ext>` (named by its number in the run,
with an extension for its media type, such as `12.json`), and its row shows
where. A saved PDF or image response opens in the PDF or image previewer from its row; the
previewers, here and in the response viewer, has a maximize button that makes it
fill the window (press it again or Esc to restore). Saved responses are
deleted with the plan's runs. Each zone of the editor, the plan and
the results, has a maximize button that gives it the full width; press it
again to restore the side-by-side layout.

```yaml
name: Checkout smoke
requests:
  - requests/shop/list-products.yaml
  - requests/shop/create-order.yaml
  - requests/shop/cancel-order.yaml
disabled:            # listed requests that are not sent (kept for later)
  - requests/shop/cancel-order.yaml
order: random        # sequential (default), shuffle, random or roundRobin
weights:             # with random: relative chance of each request (default 1)
  requests/shop/list-products.yaml: 4
environments:        # optional: run with these, not the environment selected in the app
  - environments/staging.yaml
  - environments/load.yaml
disabledEnvironments:  # listed environments that are not used (kept for later)
  - environments/staging.yaml
environmentOrder: random  # like order: sequential (default), shuffle, random or roundRobin
environmentWeights:  # with random: relative chance of each environment (default 1)
  environments/load.yaml: 3
load:
  threads: 10        # concurrent virtual users
  iterations: 50     # per thread; or `duration: 2m`
  rampUp: 10s
  thinkTime: 100ms   # or { min: 50ms, max: 300ms }
  maxRps: 200
data:
  file: users.csv    # each row's columns become {{variables}}
  mode: perThread    # sequential (default), random or perThread
  onEof: stop        # recycle (default) or stop
bodies:              # per request: send a file of a folder as its body
  requests/shop/create-order.yaml:
    folder: perf/orders
    pattern: "*.json"  # optional: only files whose names match
    mode: random       # sequential (default), random or perThread
    onEof: recycle     # recycle (default) or stop
  mode: perThread    # or shared
  onEof: wrap        # or stop
saveResponses: true  # keep each logged response body in .dynpost/runs/responses/
assert:
  "*":
    status: 200-299
    maxTime: 800ms
thresholds:
  p95: 500ms
  errorRate: 1%
  throughput: 50
```

`order` sets how each virtual user takes the requests in an iteration:
`sequential` sends them all in the listed order, `shuffle` sends them all in a
new random order, `random` sends one request picked at random (more often the
higher its `weight`; a weight of 0 never picks it), and `roundRobin` sends the
next request in the list, with each user starting at a different one so the
requests are spread evenly. With `random` and `roundRobin` an iteration is one
request, so `iterations` counts requests per user.

`environments` lists the environments the plan runs with, whichever one is
selected in the app; leave it out to use the selected one. `environmentOrder`
takes them the way `order` takes requests, once per iteration of each virtual
user, and each environment taken sends the iteration's requests (picked by
`order`, with the same data row): `sequential` sends them with every environment
in the listed order, `shuffle` with every environment in a new random order,
`random` with one environment picked by its `environmentWeights` weight (0
never picks it), and `roundRobin` with the next environment, each user starting
at a different one. So with `sequential` or `shuffle`, an iteration sends its
requests once per environment, and the load summary counts them. In the visual
form, the **Environments** card lists them like the request steps (add one from
the workspace, drag to reorder, pick the order, set weights for a random pick).
`disabledEnvironments` switches environments off like `disabled` does requests:
they keep their place and weight, but runs don't use them (their files don't
even need to exist), and at least one must stay enabled (remove them all to use
the selected environment instead). In the visual form, each environment has a
switch to turn it on or off. Each request in the run's log shows the
environment it was sent with, and the dashboard shows the statistics of each
environment (requests, requests per second, failures and latency spread) above
those of each request, which combine every environment. A plan that lists an
enabled environment which no longer exists can't start (the form flags it);
like request paths, the references aren't updated when an environment file is
renamed.

`disabled` turns requests off without taking them out of the plan: they keep
their place, assertions and weight, but runs skip them (their files don't even
need to exist), and at least one request must stay enabled. In the visual form,
each step has a switch to turn it on or off.

`data` and `bodies` share their selection modes: `sequential` hands out the
entries in order from one cursor shared by every user, `random` picks one each
time, and `perThread` deals them out in turns so each user gets its own. When a
`sequential` or `perThread` source runs out, `recycle` starts again from the top
and `stop` ends that user. A CSV row is picked once per iteration and its columns
override the environment's variables.

With `bodies`, each time a request is sent its body is replaced by one file of
the folder (files directly in it, hidden ones skipped, in ordinal order of their
names, so `sequential` picks the same order on every machine; `pattern` filters
them with `*` and `?`). The request keeps its body type and so its
`Content-Type`: `json`, `text`, `graphql` (the file is the query) and
`urlencoded` requests use the file's UTF-8 text, with `{{variables}}` resolved
(CSV columns included), and `binary` requests send the file as is. Requests
with no body or a multipart `form` body can't take one from a folder. The files
are read once when the run starts (at most 10 MB each); an empty or missing
folder stops the run from starting. Each request of the run records the body
file it sent.

Without a `status` assertion, a response whose status isn't 2xx (a 3xx left
unfollowed, a 4xx or a 5xx) counts as an error. A plan can use up to 5000 threads (each keeps at most one connection busy
at a time); a run over 200 threads needs confirmation. Not yet supported:
CSV/JSON/HTML export, per-thread cookie jars and folder bodies for multipart
`form` requests.

### Scheduled runs

A plan can run on its own, in the background. Press **Schedule** in the plan's tab and choose when
(times of day are the computer's):

- **Every** so many minutes or hours, counted from when you save the schedule; or, with **Only
  between**, lined up on the clock between two times on some days of the week (every 15 minutes
  between 09:00 and 18:00 on weekdays runs at 09:00, 09:15, … 18:00);
- **At times**: at one or more times of day (08:30, 12:00, 17:45) on some days;
- **Hourly**: at a minute past some hours of the day (at :05 past 9, 13 and 17) on some days;
- **Cron**: a five-field cron expression (minute, hour, day of the month, month, day of the week),
  such as `*/10 9-17 * * 1-5`, with `*`, lists, ranges, steps, month and day names and `@hourly`,
  `@daily`, `@weekly`, `@monthly` and `@yearly`. When both day fields are set, either one matching
  is enough, as in cron.

The dialog shows the next three runs as you edit, or what is wrong. Untick **Run this plan on a
schedule** to pause it without losing it, or press **Remove schedule**. A scheduled plan has a
clock next to it in the **Load runs** view.

The plan doesn't need to be open: scheduled plans run whenever Dynpost is running, whichever
workspace is open (or none), also when its window is hidden in the
[system tray](#running-in-the-system-tray). Dynpost remembers which workspaces have schedules in
your user settings, and each run uses its own workspace's files and selected environment (or the
plan's `environments`). They run like the **Run** button runs them (a run over 200 threads needs
no confirmation: scheduling it was the go-ahead). Times missed while Dynpost is closed are skipped
rather than caught up, and a plan still running when it is due again isn't started twice. Each
run is saved with the plan's other runs, and an open tab of the plan follows it live.

When a scheduled run starts, ends, or can't start, Dynpost shows a notification in the corner of
the window with the outcome (requests, error rate, p95 and how the thresholds went) and a **View
results** link that opens the plan's tab on that run. A run of another workspace names it, and
its link opens that workspace first (asking about unsaved changes). Failures stay until you
dismiss them. While
the window isn't in front, the system shows the outcome too: a notification from the tray icon on
Windows (the icon appears while it shows, even if the tray is off), and a desktop notification
through `notify-send` on Linux (from `libnotify-bin`; clicking it needs libnotify 0.7.10 or later).
Clicking it brings the window back with the results. macOS gets the in-app notification only, for
now.

Schedules are a choice of this computer, not of everyone who shares the plan: they are kept in the
git-ignored `.dynpost/schedules.json`, by plan path, and follow a plan when it is renamed or moved
(and go when it is deleted).

## Import and export

Dynpost doesn't need its own exchange format — the workspace *is* plain files —
but you can bring requests in from other tools and take them out again.

**Import** (the import button in the explorer header, or **Import into this folder…** in a
folder's menu) reads a file and recognizes its format from the
content, in JSON or YAML (or XML, for JMeter):

| Format | What is imported |
| --- | --- |
| Postman collection v2.0 / v2.1 | Folders, requests, auth (inherited from folders and the collection, OAuth 2.0 included), bodies; collection variables become an environment. Path variables (`/users/:id`) stay path variables, with their values. Dynamic variables such as `{{$guid}}` become Dynpost's built-in ones. |
| Postman environment | An environment; `secret` variables stay secret (their values go to `.dynpost/secrets.yaml`). |
| Insomnia export v4 | Folders, requests (with their auth, OAuth 2.0 included) and environments: each sub-environment becomes an environment that includes the base environment's variables. `{{ _.name }}` references become `{{name}}`. |
| HAR 1.2 (browser dev tools) | One request per entry, in a folder per host, without connection headers such as `Host`. |
| OpenAPI 3.x / Swagger 2.0 | One request per operation, in a folder per tag, with example values for parameters and an example JSON body built from the schema. Each server becomes an environment defining `{{baseUrl}}`; security schemes become Basic, Bearer, API key or OAuth 2.0 auth using secret `{{username}}`/`{{password}}`, `{{token}}`, `{{apiKey}}` or `{{clientId}}`/`{{clientSecret}}` variables, which you fill in (OAuth 2.0 schemes use their client credentials or authorization code flow and the scopes the operation requires; others get a Bearer `{{token}}`). Path parameters that are whole segments become path variables (`/pets/:petId`); others without an example become `{{variables}}`. |
| JMeter test plan (`.jmx`) | Thread groups and controllers become folders, HTTP samplers requests (query parameters, urlencoded, raw, multipart and file bodies, timeouts and redirects, comments as descriptions). Header managers and Basic/Digest authorization managers that apply to a whole thread group or controller become its folder's headers and auth; User Defined Variables become variables of the imported folder, and HTTP Request Defaults a `{{baseUrl}}` folder variable the requests' URLs start with. JSON Extractors with a simple path (`$.data.id`) become captures. `${name}` becomes `{{name}}`; `${__UUID()}`, `${__Random(a,b)}`, `${__time()}` and `${__P(name,default)}` become `{{$uuid}}`, `{{$randomInt a b}}`, `{{$timestamp}}000` and `{{name}}` (the default becomes a folder variable). Each thread group also becomes a load run plan in `plans/<collection>/` (see below). Scripts, logic (If, While, Loop… controllers become plain folders), other extractors, non-HTTP samplers, listeners and what a run plan can't express are listed after the import. |

OAuth 2.0 settings whose redirect URL is a web page (such as Postman's own
callback) get Dynpost's automatic loopback redirect instead, which the OAuth
client may need to allow; this is listed after the import.

A JMeter thread group becomes a run plan with its requests, in the plan's order:

| JMeter | Run plan |
| --- | --- |
| Number of threads, ramp-up, loop count or scheduler duration | `load.threads`, `rampUp`, `iterations` or `duration` (a group that loops forever without a duration runs for 10 minutes; a loop count wins over a duration) |
| Constant, Uniform Random and Gaussian Random Timers of the thread group or the test plan | `thinkTime` (added up; a Gaussian timer becomes the delay ± the deviation) |
| Constant Throughput Timer (per minute) / Precise Throughput Timer | `maxRps` (a per-thread target is multiplied by the threads) |
| CSV Data Set Config | `data`: the file is copied into `data/<collection>/` as comma-separated values with a header line (from *Variable Names* when set); *Sharing mode* "current thread" is `perThread`, others `sequential`; *Recycle on EOF* off is `onEof: stop` |
| A single Random Order Controller / Random Controller, or Throughput Controllers in percent mode | `order: shuffle` / `random` / `random` with `weights` (each controller's percentage shared by its requests) |
| Response Assertion on the response code (`200`, `2..`, `2\d\d`) or on the response text (a plain substring, or *Not*) | `assert` `status` / `bodyContains` / `bodyNotContains`: for every request when the assertion is on the thread group or the test plan, else for the requests in its scope |
| Duration Assertion | `assert` `maxTime` |
| Disabled HTTP samplers | Imported, and listed in `disabled` |

setUp, tearDown and arrival-based thread groups keep their requests but get no plan; the
Concurrency and Ultimate Thread Group plugins get one with their threads, ramp-up and total
duration, approximately.

Request descriptions are imported from Postman and Insomnia, and from an
OpenAPI operation's `description` (its `summary` names the request).

Form-data and urlencoded bodies are imported as fields, keeping disabled fields
(disabled), file fields with their path and content type, and several files
under one Postman field as one row each. Urlencoded values are stored decoded
with `encode: true` when they need percent-encoding. Exports write the same
fields back, file fields as files.

Imported requests are saved as ordinary request files in a new folder named
after the collection (`Shop`, or `Shop 2` if that name is taken), and
environments as new environment files; nothing that already exists is changed.
What Dynpost can't represent is skipped and listed after the import: other auth
types (OAuth 1, Hawk, the OAuth 2 implicit and password grants, …), file uploads, scripts, and HTTP methods other than
`GET`, `POST`, `PUT`, `PATCH`, `DELETE`, `HEAD` and `OPTIONS`. Repeated query
parameters or headers keep their first value. GraphQL bodies are kept as a
separate query and variables object and can be sent and edited without embedding
the query in JSON.

**Export** (the export button in the explorer header) writes the whole
workspace to a file you choose:

- **Postman collection v2.1** (`.postman_collection.json`), which Postman,
  Insomnia, Bruno, Hoppscotch and most other clients import. Each environment
  is written next to it as a Postman environment file
  (`dev.postman_environment.json`; a name that is taken gets a number).
- **Insomnia v4** (`.insomnia.json`), a single file with the requests and the
  environments, using Insomnia's `{{ _.name }}` references.
- **OpenAPI 3.0** (`.openapi.json`): one operation per request (its name is the
  summary, its description the description, and `operationId` a slug of the
  name), tagged with its folders (`users / admin`). `{{baseUrl}}` is the
  server, taken from the first environment that defines it (other leading
  `{{variables}}` become server variables, and absolute URLs their own
  server); `:id` path variables and `{{variables}}` in the path become `{id}`
  parameters, with the path variable's value as example. Query parameters and
  headers (except `Accept`, `Content-Type` and `Authorization`) become
  parameters with their values as examples, JSON bodies examples, form and
  urlencoded bodies object schemas (file fields as binary), and auth security
  schemes (Basic, Digest, Bearer, API key, OAuth 2.0); a request without auth
  has an empty `security`. A second request with the same method and path is
  skipped, and settings, captures and file bodies are reported.
- **HAR 1.2** (`.har`): each request as it is sent with the selected
  environment (and its folders' variables and the globals), with secret values
  and credentials masked, and the latest response kept in its history (requests
  without one get an empty response). Requests that can't be resolved, such as
  ones using undefined variables, are skipped and reported.

Each request is exported with the headers and auth it inherits from its folders
(see [Folder settings](#folder-settings)); folder variables are not exported. Request descriptions are exported too. Untick **Include environments** to
export only the requests. Secret values are
never exported: secret variables are exported with empty values (as `secret`
variables in Postman). Request files that can't be read are skipped and
reported. Exporting the same workspace again produces the same file, so
exports diff cleanly.

## Git sync

When the workspace folder is a git repository, Dynpost shows which request and
environment files changed, lets you commit them with a message, pulls and
pushes the current branch, switches, creates, merges and deletes branches (local or on the remote), stashes
uncommitted changes, and checks branches out in worktrees of their own. It uses your existing git credentials. Dynpost never
force-pushes and never resolves conflicts automatically: conflicting files are
reported so you can resolve them (in Dynpost's editor or your own tools).

Dynpost runs your installed `git` command-line client, so your git
configuration, hooks and credential helpers apply as usual. In detail:

- **Clone**: **Clone repository** (the branch button next to the open-folder
  button in the header, or on the start page, the Explorer and the Source
  control view when no folder is open) asks for a repository URL
  (`https://…`, `ssh://…`, `git@host:team/repo.git` or a local path) and the
  folder to clone into, runs `git clone` into a new subfolder named after the
  repository (you can rename it; the folder must not exist or be empty) and
  opens it as the workspace. Private repositories sign in as described under
  **Signing in** below.
- **Signing in**: clone, pull, push, fetch and deleting a branch on the remote
  first use your git setup as is
  (a credential manager such as Git Credential Manager, a saved login, or your
  SSH keys). When git can't sign in to an HTTP(S) remote by itself, Dynpost
  asks for a user name and a password or personal access token (GitHub,
  GitLab, Bitbucket and Azure DevOps need a token) and tries again, asking
  again if they are refused. The credentials go to git for that command and
  that host only, through environment variables read by a one-off credential
  helper: never on the command line, in the remote's URL or in any file
  Dynpost writes. Once they work, Dynpost hands them to your own credential
  helpers (`git credential approve`), so the login is saved where git saves it
  for a terminal (Windows Credential Manager, the macOS Keychain, libsecret,
  `~/.git-credentials` with the `store` helper...) and later commands, in
  Dynpost or a terminal, sign in by themselves. Without a credential helper
  configured, nothing is saved and you are asked again next time. SSH remotes
  are left to your SSH setup: load passphrase-protected keys into `ssh-agent`
  and connect once from a terminal so the host is trusted.
- **Initialize**: if the workspace folder is not inside a git repository, the
  Source control view offers to create one there (`git init`, using your
  default branch name) and adds `.dynpost/` to the folder's `.gitignore`,
  creating the file if needed. Add a remote (see **Remotes** below) to push it.
- **Status** lists changed files inside the workspace folder only (the
  workspace can be a subfolder of a larger repository), plus the branch, its
  upstream and how many commits it is ahead of or behind it. It updates by
  itself as files change — saved in Dynpost, edited in another program, or
  committed, staged or checked out with other git tools (including a workspace
  inside a larger repository or a linked worktree) — and again when you come
  back to the window; changes under `.dynpost/` don't count. An open diff
  follows the file as it changes. An upstream branch that was deleted on the
  remote is shown as such.
- **Fetch** (the cloud button) checks the remotes for new commits without
  changing your files (`git fetch --all --prune`), so the number of commits to
  pull is current.
- **Diff**: click a changed file to see what changed since the last commit.
  A request file can be shown as a **Request** — laid out like the request
  editor, read-only, with the changed name, method, URL, params, headers, auth
  fields, body and description marked — or as **Text**, its YAML side by side (or inline).
  Other files, and request files that can't be read as requests, are shown as
  text; binary files are not shown. Viewing a diff never stages anything.
- **Staging**: the changes are listed in two parts, **Staged changes** (what the
  next commit records, git's index) and **Changes** (the rest). The + button on a
  file stages it and the − button unstages it, keeping the file as it is; the
  buttons on each list's heading stage or unstage everything. A file you edit
  again after staging it shows in both lists: the staged version, and the edits
  since. Files staged with other git tools show up here too. Conflicted files are
  marked resolved from their conflict view instead. During a merge the changes
  are one list, since the merge commit records them all.
- **Commit** commits what is staged, or every change in the workspace when
  nothing is (and always during a merge), and never touches files outside the
  workspace, even ones staged there.
  Files in `.dynpost/` are never committed, even if they are not git-ignored.
  Git only sees saved files, so the view warns when open tabs have unsaved
  changes and offers **Save all**.
- **Local-only files** are left out of git; see below.
- **Identity**: if git has no name and email to record on commits
  (`user.name`, `user.email`), the view asks for them and saves them for all
  your repositories (`git config --global`) or, if you untick that, for this
  repository only.
- **Changes view**: the changes list can be shown as a flat list or as a
  folder tree.
- **Discard** (the undo button on a file in **Changes**, or the one on its
  heading for all of them) throws away uncommitted changes after a confirmation:
  edits and deletions go back to the last commit, and new files are deleted. A
  file that is partly staged only loses the edits made since it was staged. It
  cannot be undone and is unavailable during a merge.
- **Pull** merges the upstream branch into yours; it never rebases. If the merge
  conflicts, nothing is resolved for you: the conflicted files are listed and
  Dynpost walks you through them (see below). A branch with no upstream yet
  pulls from the branch of the same name on `origin` (or the only remote) and
  tracks it from then on — so a repository you initialized in Dynpost can be
  joined with an existing remote one, even though their histories are
  unrelated. A pull that would overwrite uncommitted changes is refused and
  names the files to commit or discard first.
- **Push** pushes the current branch without force, to its upstream branch
  (even if it is named differently, or was deleted on the remote) unless you
  configured a separate push remote. A branch with no upstream yet is published
  to `origin` (or the only remote) and tracks it from then on; it needs at
  least one commit. If the remote has commits you don't have, the push is
  rejected, Dynpost fetches them so you can see what to pull, and asks you to
  pull first.
- **Errors** are explained in plain terms: failed sign-ins (with a hint to set
  up a credential helper or SSH key), an unreachable remote, a repository locked
  by another git program (Dynpost waits briefly and tries again first), or a
  repository git refuses to trust. Dynpost never shows a git prompt: git runs
  with terminal prompts disabled, though GUI credential helpers still work.
- **History**: the **History** tab lists the commits on the current branch that
  changed files in the workspace, newest first, 50 at a time (**Load more** for
  older ones). Choosing a commit opens it for review: its message, author and
  date, the workspace files it changed, and a diff of each file against the
  commit before it (the first parent, for a merge). A request file can be shown
  as a **Request** or as **Text**, just like in the diff view, and the same
  fallback to text applies. Reviewing history is
  read-only; it never checks out or changes anything.
- **Branches** lists the local branches (the current one marked, each with its
  upstream and last commit) and the remote branches as of the last fetch.
  - **Switch** checks out another local branch (`git switch`, never forced).
    It is refused while there are uncommitted changes in the workspace — the
    files are named, as for a pull — or a merge is in progress, so a switch
    never carries changes over or loses them. If open tabs have unsaved edits,
    Dynpost asks first: they stay in their tabs. After a switch the explorer,
    open tabs and environments are reloaded from disk.
  - **Create** (the + button) makes a branch at the current commit, without an
    upstream (**Publish** pushes it), and switches to it unless you untick
    that; uncommitted changes come along, since both branches start from the
    same commit.
  - **Check out** a remote branch (`origin/feature`) to create a local branch
    of the same name (`feature`) that tracks it, refused like a switch when
    there are uncommitted changes. A remote branch that a local branch
    already tracks offers to switch to that branch instead.
  - **Merge** (the merge button on a local or remote branch) merges that
    branch into the current one after a confirmation (`git merge --no-edit`,
    with git's usual message such as `Merge branch 'feature'`). It
    fast-forwards when it can, unless your git configuration says otherwise,
    and never rebases or squashes. It is refused while there are uncommitted
    changes — in the workspace, or to tracked files anywhere in the
    repository, so aborting the merge always puts your branch back exactly —
    or a merge is in progress. If it conflicts, the conflicted files are listed
    and resolved as after a pull (see below); conflicted files outside the
    workspace folder are named, to resolve with your own git tools. Merging a
    remote branch uses its commits as of the last fetch.
  - **Delete** removes a local branch after a confirmation; the current branch
    can't be deleted. If the branch has commits that aren't merged into its
    upstream or the current branch, git keeps it and Dynpost asks a second
    time, saying the commits will be lost, before deleting it anyway
    (`git branch -D`). Nothing is deleted on the remote.
  - **Delete on the remote** (the trash button on a remote branch) deletes that
    branch on its remote after a confirmation (`git push --delete`, never
    forced), for everyone who uses the remote. Local branches are kept; one
    that tracked it shows its upstream as deleted. A branch someone else
    already deleted is simply dropped from the list. The branch to delete is worked out from
    the remote's fetch settings, so a renamed mapping deletes the right branch;
    if they don't map it to exactly one branch, nothing is deleted.
  - **Stash and switch**: when a switch is refused over uncommitted changes,
    Dynpost offers to stash them first (see **Stashes**), then switches.
- **Stashes** sets uncommitted changes aside and brings them back later
  (`git stash`), say to switch branches in the middle of something. The list
  shows every stash entry of the repository, newest first, with its message,
  the branch it was made on and when.
  - **Stash** (the + button) stashes every change in the workspace folder,
    new files included, with an optional message (git describes it by the last
    commit otherwise), and puts the workspace back to the last commit. Files
    outside the workspace folder, git-ignored files (such as local-only ones) and
    `.dynpost/` are left alone. Open tabs with unsaved edits keep them: only
    saved files are stashed. It is refused before the first commit, during a
    merge and while files are conflicted.
  - **Pop** brings an entry's changes back and drops it; **Apply** brings them
    back and keeps it. Both are refused while the workspace has uncommitted
    changes (they are named), so a stash never mixes with your edits or is
    left half applied. If the changes conflict with the current commit, the
    conflicted files are resolved as after a pull (see below), and the entry
    is kept even when popping; drop it once you are done.
  - **Drop** deletes an entry after a confirmation; its changes are lost.
  - Entries are acted on by their commit, so if another git tool changed the
    stash list meanwhile, Dynpost refuses rather than act on the wrong entry.
- **Worktrees** lists the repository's worktrees (`git worktree`): other
  folders, linked to the same repository, each with its own branch checked out,
  so you can work on two branches side by side without stashing or switching.
  Each shows its folder and branch, and whether it is the open one, the main
  one, locked, or gone from disk.
  - **Create** (the + button) checks out an existing local branch that no
    worktree has yet, or a new branch at the current commit, in a new folder.
    The folder is suggested next to the main worktree and named after the
    branch (`api-feature-login`); you can change both. Dynpost copies what git
    doesn't carry to the new worktree's workspace folder: your secret values
    (into `.dynpost/` or the system credential store, wherever you keep them),
    the `.env` file (unless the branch has one) and the client certificate
    settings, whose workspace-relative files that aren't in the new worktree are
    named by their full path in the original. Cookies and response history start
    empty. Dynpost then offers to open it.
  - **Open** opens a worktree's workspace folder in place of the current one
    (the workspace's place in the repository, when it is a subfolder), asking
    first about unsaved tabs.
  - **Remove** deletes a worktree's folder after a confirmation
    (`git worktree remove`); its branch and commits stay. Its secret values are
    deleted too, so none are left behind in the credential store. If it has
    uncommitted changes or new files, git keeps it and Dynpost asks a second
    time before removing it anyway. The main worktree, the open one and locked
    ones can't be removed; a worktree whose folder was deleted is just
    forgotten (`git worktree prune`).
  - A branch can be checked out in only one worktree: switching to, checking
    out or deleting a branch another worktree has is refused, naming that
    worktree.
- **Remotes** lists the repository's remotes with their URLs. You can add one,
  rename it or change its URL (`git remote add`, `rename`, `set-url`), or
  remove it after confirming (`git remote remove`, which also drops its
  remote-tracking branches; nothing is deleted on the remote). Nothing is
  fetched or pushed when you change remotes.

### Local-only files

Every request, environment and run plan is shared through git by default. To
keep one on your computer only — say a `local` environment pointing at your own
machine, or a scratch request — right-click the request in the explorer and
choose **Keep on this computer only**, or click the laptop button next to an
environment or run plan (it shows when you hover the row). Local-only items are
marked with an amber laptop icon; choose **Share through git** or click the
icon again to share them.

Dynpost records the choice where git itself sees it: one anchored line per file
in the workspace's `.gitignore`, so any git tool leaves the file out too:

```gitignore
.dynpost/
/environments/local.yaml
/requests/users/scratch.yaml
```

If the file was already committed, Dynpost also stops tracking it
(`git rm --cached`; the file stays on disk), so the Source control view lists it
as deleted. Your next commit removes it from the repository; teammates who pull
that commit lose their copy, so tell them first if they still need it. Sharing
the file again before committing simply undoes this; after committing, the file
shows up as a new file to commit.

Renaming, moving, duplicating or deleting a local-only request (or the folder
that holds it), or renaming or deleting a local-only environment, or renaming a local-only run plan, updates its
`.gitignore` line, so it never becomes shared by accident; copies of local-only
requests are local-only too. Only lines of this exact form count: a file that a
broader pattern (such as `*.local.yaml`) ignores is not shown as local-only.

### Resolving merge conflicts

When a pull or a branch merge stops on conflicts, the Source control view shows a merge banner
and marks each conflicted file. **Resolve** opens it side by side, your
version (the current branch) next to the incoming one, and for each file you
choose:

- **Keep this version** — take your side or the incoming side as-is (or keep a
  deletion, if that side deleted the file);
- **Mark as resolved** — after editing the file yourself in any editor to
  combine both sides. Dynpost refuses while the file still has
  `<<<<<<<` / `=======` / `>>>>>>>` conflict markers.

Once every file is resolved, **Commit all** completes the merge; the commit
message is pre-filled with git's merge message. **Abort merge** abandons the
merge instead (`git merge --abort`) and puts your branch back as it was before
the pull or merge, after asking you to confirm.

A stash that conflicts leaves no merge in progress: its conflicted files are
marked and resolved the same way, and once they are resolved they are ordinary
uncommitted changes, with nothing to complete or abort.

Dynpost reopens the last workspace at the next launch, if its folder still
exists. It also keeps the ten most recently opened workspaces, listed on the
welcome screen and in the header next to **Open folder**; folders that no longer
exist are dropped from the list. Both are stored per user, outside any
workspace, in `settings.json` in the app data folder (`%APPDATA%\Dynpost` on
Windows, `~/.config/Dynpost` on Linux and macOS).

## AI assistants (MCP)

Dynpost has a built-in [Model Context Protocol](https://modelcontextprotocol.io)
server, so an AI assistant such as Claude Code or Claude Desktop can work with
the workspace open in the app. It is **off by default**: turn it on in
the settings page (the gear → *Settings*, or Ctrl+,) → *AI assistants (MCP)*.

While it is on, the server listens on `http://localhost:47823/mcp` (the port
can be changed) using the Streamable HTTP transport. Only apps on this computer
can reach it, and they must send the token shown on that page as
`Authorization: Bearer <token>`; requests from web pages are refused. *Replace…*
makes a new token, disconnecting clients that have the old one. The setting,
port and token are kept in your user settings, never in a workspace.

The dialog shows the command that adds Dynpost to Claude Code:

```sh
claude mcp add --transport http dynpost http://localhost:47823/mcp --header "Authorization: Bearer <token>"
```

and the JSON entry for other clients:

```json
{
  "mcpServers": {
    "dynpost": {
      "type": "http",
      "url": "http://localhost:47823/mcp",
      "headers": { "Authorization": "Bearer <token>" }
    }
  }
}
```

The assistant can use these tools, always on the workspace open in the app:

| Tool | What it does |
| --- | --- |
| `get_workspace` | Lists the requests and collection folders. |
| `search_workspace` | Finds text in request files (URLs, headers, bodies…), exactly or forgiving typos, and returns the matching lines grouped by file. |
| `read_request`, `create_request`, `save_request`, `move_request`, `delete_request` | Read and change request files. |
| `create_folder` | Creates a folder in `requests/` or `plans/`. |
| `get_folder_settings` | Reads the headers, auth and variables a folder of `requests/` (or `requests/` itself) sets for everything in it. |
| `save_folder_settings` | Replaces the headers, auth and variables a folder of `requests/` sets (its `_folder.yaml`, removed when it sets nothing). |
| `list_history`, `get_history_entry` | Read the responses kept in a saved request's [history](#response-history) (cookie and secret values are hidden there already), to compare responses or find when something changed. |
| `open_in_app` | Opens a request, run plan or environment in a tab, so the assistant can show you what it made or changed. |
| `send_request` | Sends a saved request (keeping the response in its history) or an unsaved one, with the selected environment, and returns the response. Long bodies are cut off at 64 KB of text and binary bodies are left out. |
| `list_environments`, `read_environment`, `create_environment`, `select_environment` | Work with environments. Secret values are never shown to the assistant. |
| `list_run_plans`, `read_run_plan`, `create_run_plan`, `save_run_plan`, `move_run_plan`, `delete_run_plan` | Read, create, change and organize [load run](#load-runs) plans. New plans, like new requests, are named after themselves and never replace an existing file. |
| `start_run`, `get_run`, `cancel_run` | Start a load run of a saved plan (a run of more than 200 threads needs confirming), follow it — `get_run` can wait up to 50 seconds for it to finish — and stop it. A run the assistant starts opens in the plan's tab, where you can follow and cancel it. Only the last 120 seconds of a run's timeline are shown to the assistant. |
| `list_runs`, `get_run_samples`, `delete_runs` | A plan's earlier runs, a run's request log (up to 100 requests at a time), and deleting saved runs. |
| `compare_runs` | Compares a finished run with a baseline run: the change in error rate, latency percentiles and throughput, overall, per request and per environment. |
| `git_status`, `git_diff`, `git_log`, `git_show` | Show the branch and changed files, how a changed file differs from the last commit, the commits of the branch, and one commit's message and files — so the assistant can review its changes before you commit them. |

Changes the assistant makes appear in the app right away: the explorer, open
requests and run plans without unsaved edits, environments, earlier runs and the
git status are re-read.
Committing, pulling and pushing stay with you — the assistant can't do them.

## Architecture

```text
Angular UI (webview)  ⇄  Photino message bridge  ⇄  .NET backend
```

Requests are sent from the .NET backend rather than the webview, so they are not
subject to browser CORS rules and can use any headers.

The backend follows **clean architecture**. Dependencies point inward only:

```text
Dynpost.Desktop ──► Dynpost.Infrastructure ──► Dynpost.Application ──► Dynpost.Domain
```

(`Dynpost.Desktop` also references `Dynpost.Application` directly to invoke use
cases.)

| Project | Responsibility | May reference |
| --- | --- | --- |
| `Dynpost.Domain` | Entities and value objects (`Workspace`, `Collection`, `HttpRequestDefinition`, `Environment`, `Auth`), variable resolution and other pure rules. No I/O, no framework dependencies. | — |
| `Dynpost.Application` | Use cases (open workspace, save request, send request, resolve environment, commit/pull/push) and the ports they need, e.g. `IWorkspaceRepository`, `IHttpSender`, `IGitService`, `ISecretStore`, `IHistoryStore`. | Domain |
| `Dynpost.Infrastructure` | Adapters implementing the ports: YAML file storage, `HttpClient` sender, git, `.dynpost/` secrets, cookies and history. | Application, Domain |
| `Dynpost.Desktop` | Composition root and presentation adapters: Photino window, bridge message dispatch to use cases, the MCP server's tools, dependency injection wiring. | All of the above |

The Angular client is a separate presentation layer that only talks to
`Dynpost.Desktop` through bridge messages.

## Prerequisites

- .NET 11 SDK
- Node.js 22.22.3+ (22.x) or 24.15.0+ (24.x), with npm
- git, for workspace synchronization
- Windows: Microsoft Edge WebView2 Runtime
- macOS: the system WebKit runtime (no additional install)
- Linux: GTK 3, WebKitGTK 4.1, and libnotify. On Ubuntu 24.04:
  `sudo apt-get install libgtk-3-0t64 libwebkit2gtk-4.1-0 libnotify4`

Linux needs a graphical desktop session. Build and publish for the operating
system/architecture on which the app will run.

## Run

From the repository root:

```sh
dotnet run --project src/Dynpost.Desktop
```

The .NET build runs `npm ci` and the Angular production build, then copies the
frontend into `wwwroot` beside the desktop executable. The host resolves assets
relative to its executable, not the current working directory, and serves them
to the webview through a custom scheme handler (`app://localhost/`, or an
intercepted `http://localhost/` on Windows) rather than `file://`, because
WebView2 won't run the Angular build's module scripts from `file://`.

## Frontend development

```sh
cd src/Dynpost.Client
npm ci
npm start
```

Open `http://localhost:4200` for Angular live reload in a browser. Outside the
desktop host there is no .NET backend, so the client talks to an in-memory
sample workspace instead (nothing is written to disk). The desktop host always
loads the bundled frontend; rebuild/restart it to see frontend changes. Routing uses hash URLs and assets use a relative base URL.

## Build and publish

```sh
dotnet build Dynpost.sln
dotnet publish src/Dynpost.Desktop -c Release -o artifacts/publish
```

Run the `Dynpost` executable (`Dynpost.exe` on Windows) in
`artifacts/publish`. Keep its `wwwroot` and `Assets` directories and native
libraries alongside it. This is a framework-dependent publish: the target machine needs the .NET 11
runtime and the platform webview prerequisites above, but not Node.js.

## Repository layout

- `src/Dynpost.Desktop`: Photino window, bridge, composition root, and
  build/publish integration.
- `src/Dynpost.Client`: standalone Angular app with SCSS styles, Tailwind
  CSS, Font Awesome icons, Angular CDK drag and drop and the Monaco editor.
- `src/Dynpost.Domain`, `src/Dynpost.Application`, `src/Dynpost.Infrastructure`:
  backend layers (see [Architecture](#architecture)).
- `tests/Dynpost.Domain.Tests`, `tests/Dynpost.Application.Tests`: fast unit
  tests with no I/O.
- `tests/Dynpost.Infrastructure.Tests`: integration tests against temporary
  folders and git repositories.
- `site/`: the static homepage (`index.html` plus `assets/`), published to
  GitHub Pages by `.github/workflows/pages.yml` on every push to `main` that
  changes it. Its screenshot is the client's browser preview (`npm start`).

Run the backend tests (xUnit, with NSubstitute for mocking) with:

```sh
dotnet test Dynpost.sln
```

Run the client unit tests (Vitest, through `ng test`) from `src/Dynpost.Client`;
`npm test` watches for changes, and this runs them once:

```sh
npm test -- --watch=false
```

Format the client with Prettier (`npm run format`, or `npm run format:check`
to verify) from `src/Dynpost.Client`. No other linter is configured yet.

## CI and releases

GitHub Actions runs on every pull request and push to `main`
(`.github/workflows/ci.yml`): it checks client formatting, runs the client unit tests
and builds the Angular app, then builds the solution and runs the tests on Windows, Linux and macOS.

Commit messages follow [Conventional Commits](https://www.conventionalcommits.org)
(`feat:`, `fix:`, `feat!:` / `BREAKING CHANGE:`, ...). After `npm install` at the
repo root, a [Lefthook](https://github.com/evilmartians/lefthook) `commit-msg`
hook runs commitlint (`commitlint.config.mjs`), and CI lints pull request
commits too. On every push to `main`, `.github/workflows/tag.yml` runs
[semantic-release](https://semantic-release.gitbook.io) (`.releaserc.json`),
which picks the next `vMAJOR.MINOR.PATCH` from the commits since the last tag
(`fix` → patch, `feat` → minor, breaking → major), pushes the tag and starts the
release build for it. Merge pull requests with a merge commit or by rebasing, not
by squashing: semantic-release reads every commit, and a squash would fold a
branch's `fix:` commits into one `feat:` and drop them from the release notes.

To release when the commits wouldn't produce one (or to choose the bump yourself),
run the **Create tag** workflow by hand on `main` (Actions → Create tag → Run
workflow) and pick `patch`, `minor` or `major`, or type an exact `version` such
as `1.4.0` or `1.4.0-beta.1`. Left on `auto`, it runs semantic-release as on a
push. A manual version must be newer than the last release tag; the workflow
pushes it as an ordinary `vX.Y.Z` tag and starts the release build, and
semantic-release counts the next automatic release from that tag. Pre-release
tags are ignored by semantic-release, so the next automatic release still
counts from the last stable one.

Pushing a version tag publishes desktop builds (`.github/workflows/release.yml`).
semantic-release does this automatically; to do it by hand:

```sh
git tag v0.1.0
git push origin v0.1.0
```

Each OS builds a self-contained publish (no .NET runtime needed on the target
machine) and packages it with [Velopack](https://velopack.io) (`vpk pack`) into
an installer, a portable copy and an update feed: `Dynpost-win-Setup.exe` and
`Dynpost-win-Portable.zip` for `win-x64`, `Dynpost.AppImage` for `linux-x64`,
and `Dynpost-osx-Setup.pkg` and `Dynpost-osx-Portable.zip` for `osx-arm64`.
The GitHub release for the tag gets only the installers (`Dynpost-win-Setup.exe`,
`Dynpost.AppImage`, `Dynpost-osx-Setup.pkg`), together with the `.nupkg`
packages and `releases.<channel>.json` feeds (channels `win`, `linux`, `osx`)
that installed copies read to update themselves; the portable copies are kept
in the workflow artifacts only. Tags with a suffix such as
`v0.2.0-beta.1` are marked as pre-releases; only pre-release builds update to
pre-releases. Running the workflow manually produces the same files as workflow
artifacts without creating a release. Keep the `vpk` version in the workflow
equal to the `Velopack` package version in `Dynpost.Infrastructure`. The builds
are not code-signed or notarized yet.
