# Windows desktop shell

A native Windows client on **WPF + WebView2**. It consumes `core/` (injected scripts, the compiled
ad-rule table, color tokens) and mirrors the macOS client's desktop behaviour: resident tabs by
default, an opt-in memory saver, profile-partitioned login state, bookmark folders and new-tab
favorites, an offline reading list, a persistent download manager, per-site zoom, a security
centre, and the same script/rules contract as the other shells. It is still not part of the phone
V1 matrix, the HAP signing pipeline, or a store release.

```
windows/
  src/ZhuoBrowser.Core/      policy + persistence, no WPF (unit-tested)
  src/ZhuoBrowser.App/       WPF shell, WebView2 host, chrome, dialogs
  tests/ZhuoBrowser.Core.Tests/
  Scripts/sync-core.ps1      copies core/js, core/rules, core/tokens into assets/
  assets/                    generated; never edit (drift-checked)
  build.ps1                  drift check -> tests -> publish -> smoke -> zip
  dist/                      publish output + zip (gitignored)
```

## Build

```powershell
powershell -ExecutionPolicy Bypass -File windows/build.ps1
# optional switches
powershell -ExecutionPolicy Bypass -File windows/build.ps1 -SkipTests -SkipSmoke
```

The result is `windows/dist/ZhuoBrowser-win-x64/` (self-contained win-x64: `ZhuoBrowser.exe`
plus native WebView2/WPF DLLs and `assets/`) and `windows/dist/ZhuoBrowser-win-x64.zip`.
Per-machine data lives in `%LOCALAPPDATA%\ZhuoBrowser`; downloads go to
`%USERPROFILE%\Downloads\ZhuoBrowser`.

Requirements: .NET 9 SDK to build, Windows 10 1903+ and the WebView2 runtime to run
(Windows 11 ships it). The publish is self-contained, so a test machine does not need .NET.

## Verify

```powershell
cd windows\tests\ZhuoBrowser.Core.Tests; dotnet test          # policies, stores, ranking, sessions
ZhuoBrowser.exe --smoke                                      # drives the real window
# compile the WPF shell from any host (no Windows needed, no runtime behaviour):
dotnet build windows/src/ZhuoBrowser.App -p:EnableWindowsTargeting=true
# optional: run the account sync against a real local Worker (wrangler dev, see docs/extension-sync.md)
$env:ZHUO_LOCAL_WORKER_URL = 'http://127.0.0.1:8787'; ZhuoBrowser.exe --smoke
```

`--smoke` loads a local article fixture, asserts that the network blocker fired, installs a real
unpacked extension and proves its content script ran, enters reader mode, opens an in-private tab
and proves it never reached `session.json`, creates a profile and proves the new tab lives in that
WebView2 partition, captures the settings, profile, star-editor, library and reading-list panels,
verifies the docked sidebar, creates a folder + new-tab favorite, saves the article offline and
reopens it, downloads a local attachment through the real download pipeline, opens a scripted
`window.open` as a real popup window, verifies the two-pane split layout (ownership, active pane,
session persistence, exit), turns the memory saver on and proves a background tab freezes and wakes
with its scroll offset restored, validates account login + settings/bookmark sync against a local
auth fixture (including DPAPI token persistence), verifies a local update manifest/download/hash,
checks a real network navigation, and verifies pinned state and zoom reach the session file. It
also asserts the start-page contract — six shipped quick-access tiles, a painted wallpaper layer,
light as the default theme with a working dark switch, a custom wallpaper actually reaching the
page — and that the tab strip's double-click opens a tab. The extension run also proves the manager
surface: manifest metadata and fingerprint recorded, manager rows and the permission detail panel
render (screenshot `02b-extensions.png`), the enable toggle persists, the sync payload carries the
record, an unknown remote record becomes a pending row, a `.zip` package installs/removes with a
tombstone, installing a pending extension locally adopts the synced enable/site choices, a fake
Chrome user-data tree imports its extensions (newest applied version, already-installed ones
skipped), and the
`extensions` scope round-trips over a loopback auth fixture (pull → pending row → CAS 409 → retry
accepted with both the local install and the remote record in the push body). It
exits non-zero on failure. Everything
lands in `%LOCALAPPDATA%\ZhuoBrowser-smoke\state\smoke\` (`smoke.json`, `01-home.png`,
`01c-dark.png`, `01d-wallpaper.png` … `15-home-restored.png`). The smoke root is deleted and
recreated on launch, so it never reads or writes the real `%LOCALAPPDATA%\ZhuoBrowser` profile.

## What this shell does

| Area | Behaviour |
|---|---|
| Tabs | Drag reorder, pin/unpin with pinned-first ordering, mute, duplicate, close others/right, middle-click close, reopen closed (`Ctrl+Shift+T`, persisted across launches), favicon/monogram tiles, frozen/stale/private badges, per-tab WebView2 profile. Double-click the empty tab strip opens a tab; double-click a tab toggles maximize |
| Private tabs | WebView2 InPrivate profile; history, session, permission, bookmark and download decisions are not written for private tabs (a private download stays a session-only row), and only extensions that opt into private browsing are registered there |
| Profiles | Up to 8 named profiles, each a separate WebView2 cookie/cache/login partition; switching affects new tabs, and the selected profile is persisted per tab. Removing a profile closes its tabs and deletes its WebView2 partition. Bookmarks/history stay shared |
| Account & sync | Email/password + email OTP login against the shared auth service, DPAPI-protected token, account status in Settings, manual/startup sync of the cross-client **settings**, **bookmarks** and **extensions** scopes. Bookmarks use the v3 folders/items/tombstones payload with newest-wins merge and UTC-millisecond timestamps, round-tripping every field of the shared record (read state, tags, short title, icon, colour, sort order) even where this shell has no UI for it; settings push overlays this shell's keys onto the document last pulled, so macOS/Harmony-only fields are preserved, and a merged document is applied to the live chrome immediately. A push only happens when there are local edits |
| Extensions | Chrome-parity extension manager (`Ctrl+Shift+E`, or the toolbar puzzle button which dots when another device has records waiting): MV2/MV3 manifest parsing, unpacked folders, `.zip`/`.crx` packages unpacked into a managed folder, Tampermonkey/Greasemonkey `.user.js` import (metadata → MV3 content script, same canonical id as macOS), one-click import of extensions already installed in Chrome/Edge/Chromium (newest applied version per store id, already-installed ones skipped), canonical Chrome-style ids + cross-device fingerprints, WebView2 install, enable/disable, reload, remove (with sync tombstones), permission and site-access disclosure, and “来自其他设备” rows for records synced from macOS. Enabled state and user choices sync through the account (`extensions` scope). WebView2 loads extensions process-wide, so the manager says so instead of claiming per-profile isolation |
| Sidebar | Docked 304 px pane (not an overlay) with bookmarks / reading list / history, search, open-in-current or new tab, and a jump to the full manager. `Ctrl+Shift+B` |
| Split view | Two independent WebView panes, each with its own tab, start page, crash state and toolbar target; draggable divider, active-pane underline, pane badges in the tab strip, `Ctrl+Shift+D`, persisted in the session. Both pane tabs are protected from memory-saver eviction |
| Start page | Native WPF page (`browser://home`) matching the macOS layout: full-bleed wallpaper (solid/accent/custom/Bing) with scrim, centered Z mark + “Zhuo浏览器” brand, large search, a **个人收藏** grid of bookmark **and folder tiles** (folder count badge), add/bookmark-folder/manage action pills, and a bottom residency pill. Quick-site tiles fill the grid only when no favorites exist and stay addable/editable/reorderable in place. A custom wallpaper is copied into the state folder (long edge capped) instead of referencing the original path, a pinned Bing archive date is respected on launch, and “+ 添加书签” can save a typed URL from the start page |
| Reading list | Captures `article-capture.js` output into an offline HTML page (CSP, reader typography; text is offline, images keep their source URLs), lists unread/read articles, opens offline, marks read, deletes files, bounded to 200 entries |
| Address bar | URL/search resolution from `UrlPolicy`, frecency-ranked history/bookmark suggestions, inline ghost completion (`→`/`Tab`), `Shift+Delete` removes a history row, HTTPS-first |
| Blocking | Same 50k-rule `android-network.json` table as Android, host-suffix + path matching; only top-level document navigations are exempt (ad iframes are blocked), blocked subresources answer `403 Forbidden` instead of an empty `200`, the exact-host allow list is keyed on the page host, and per-page blocked counts reset on navigation while the session total keeps counting |
| Security | WebView2 tracking prevention (off/basic/balanced/strict), Do-Not-Track + Sec-GPC request headers, HTTPS-first with a one-shot HTTP fallback that never applies to certificate failures, clear-on-exit (every profile the session knows, including DOM storage/IndexedDB/service workers), WebView2 form autofill/password save, and a confirmation before writing executable/script/disk-image downloads |
| Zoom | Per-site zoom (`Ctrl++` / `Ctrl+-` / `Ctrl+0`), remembered by host, reset per site |
| Reader | Shared `reader-extraction-core.js` + reader typography (paper/font size/line height) |
| Find | WebView2 native find with match counter and case-sensitivity toggle |
| Downloads | Persistent records (never for private tabs), progress, pause/resume/cancel, remove-cancels-the-transfer, open/reveal file, clear finished, toolbar badge, and a `target=_blank` download no longer leaves an empty tab behind |
| Bookmarks | One level of folders, drag-free move via editor, new-tab favorites (`IsFavorite`), star editor popover, library search + folder filter |
| History | Search, date grouping, per-row delete, clear-all |
| Persistence | Settings, session (private excluded; pinned/zoom/scroll/mute/reader included), closed-tab list, history, bookmarks, downloads as JSON in `%LOCALAPPDATA%` |
| Memory | **All tabs resident by default**; opt-in memory saver freezes LRU background tabs to a 1–8 budget and restores scroll on wake; a critical system-memory signal is the only automatic exception |
| Permissions | Camera/microphone/location/notifications/clipboard prompt before WebView2's, remembered per origin, never persisted for private tabs |
| Popups | `window.open` becomes a real popup window that shares the profile and keeps `window.opener`: it is used for explicit geometry, chrome hints, blank targets (`window.open("")`) and authentication destinations (the macOS `OAuthPolicy` rule set), honours `left`/`top`, routes permission prompts through the per-site store, and lets a popup open a nested popup. Non-web schemes (`mailto:`, `ms-settings:`) go to the system; plain `target=_blank` links open as tabs |
| Theme | Light by default, plus dark and follow-system in Settings → 外观 (the section leads the panel); live switching repaints chrome, the start page and the native title bar, and follow-system tracks desktop changes |
| Shell integration | Single instance (a second launch forwards every URL it was given), all command-line targets open without overwriting a restored session, `--private` opens them privately, `zhuo://`/`chrome://` destinations are routed to settings/extensions/downloads/library, fullscreen (`F11`, with Esc leaving an HTML5 fullscreen element first), print (`Ctrl+P`), save page (`Ctrl+S`), custom page context menu (including a working “收藏此页”), Bing wallpaper archive, HKCU default-browser registration that verifies the recorded command and the Windows `UserChoice` value, configurable auto-update with SHA-256 verification, and an explicit WebView2-runtime check with the official download link on machines that lack it |

Not implemented yet (known limits, not a claimed full macOS port): the five curated built-in
extensions and the pinned-extension toolbar strip with live `default_popup` flyouts, the `GM_*`
UserScript runtime, Google/Apple OAuth and the dedicated account centre, the credential vault with
Windows Hello AutoFill, `TrySuspendAsync` tab freezing, the dual-pane bookmark manager, the real
installer/deep-link associations, telemetry, `win-arm64`, and a CI job for this project. Chromium
Web Store/PWA install, the per-extension “only on specific sites / on click” runtime grant
(WebView2 runs extensions process-wide), the Pro article-bundle cloud sync, and a hosted Windows
update feed (the updater itself is complete, but its manifest URL must be configured) remain out of
scope as before. `docs/windows-macos-parity-review.md` tracks the gap list item by item. Harmony's
phone V1 matrix stays authoritative for phone features.

### Extension sync

Extension records ride the account's `extensions` sync scope: identity plus the user's choices,
never the code. The payload, identity/fingerprint rules, merge order and per-client status are
specified in [docs/extension-sync.md](../docs/extension-sync.md); `ExtensionSyncPolicy` is the C#
mirror of the shared `mergeExtensionSync`. A record synced from macOS appears as a “来自其他设备”
row, and installing the same extension here adopts its synced state. Removing an extension writes a
60-day tombstone so another device stops re-adding it. Edits push automatically ~3 s after the last
click (debounced), the scope is pulled when the window is activated and every five minutes
(throttled), and the startup/manual syncs include it.

### Publishing a build to the landing page

Public downloads live on `browser.youdroid.top` (Worker `zhuoyue-browser-site`, config in
`wrangler.jsonc`). Files under `web/` must stay below the Workers **25 MiB per-asset** limit, so
desktop artifacts are streamed from the `zhuobrowser-desktop-artifacts` R2 bucket by
`worker/site.js` under the same `/downloads/<file>` URL:

```bash
# 1. publish (self-contained win-x64; a Windows host can use build.ps1 instead)
dotnet publish windows/src/ZhuoBrowser.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:DebugType=none -p:GenerateDocumentationFile=false \
  -p:EnableWindowsTargeting=true -o windows/dist/ZhuoBrowser-win-x64
(cd windows/dist && zip -r -X -q ZhuoBrowser-win-x64.zip ZhuoBrowser-win-x64)

# 2. upload the package (the key is the public path, minus the leading slash)
npx wrangler r2 object put \
  "zhuobrowser-desktop-artifacts/downloads/ZhuoBrowser-1.0.0-win-x64.zip" \
  --file windows/dist/ZhuoBrowser-win-x64.zip --content-type application/zip --remote

# 3. deploy the page (update its size + SHA-256 rows first)
npx wrangler deploy
```

`web/index.html` carries the package size, build number and SHA-256 in the disclosure block, so a
new package means updating those values together with the artifact. The Windows build is not
Authenticode-signed yet and the page says so (SmartScreen step); the macOS DMG is Developer ID
signed and notarized.

### Auto-update feed

The updater never trusts a URL alone: the manifest must carry a SHA-256 and the download is verified
before it can be launched. There is no hard-coded public feed. Point it at one of:

- `ZHUOBROWSER_UPDATE_URL` (HTTPS URL or `file://` path)
- `update.json` beside `ZhuoBrowser.exe`
- `%LOCALAPPDATA%\ZhuoBrowser\state\update.json`

```json
{
  "version": "1.2.0",
  "url": "https://example.com/ZhuoBrowser-setup.exe",
  "sha256": "…",
  "notes": "本次更新…",
  "mandatory": false
}
```

## Shortcuts

| Keys | Action |
|---|---|
| `Ctrl+T` / `Ctrl+Shift+N` | New tab / new private tab |
| `Ctrl+Shift+T` | Reopen the most recently closed tab |
| `Ctrl+W` | Close tab |
| `Ctrl+L` | Focus address bar |
| `Ctrl+R`, `F5` | Reload |
| `Ctrl+F` | Find in page |
| `Ctrl+D` | Bookmark / edit bookmark |
| `Ctrl+H` / `Ctrl+J` / `Ctrl+,` | Library / downloads / settings |
| `Ctrl+P` / `Ctrl+S` | Print / save page |
| `Ctrl+Shift+S` | Save the current article to the reading list |
| `Ctrl+Shift+B` | Toggle the docked sidebar |
| `Ctrl+Shift+E` | Extension manager |
| `Ctrl+Shift+D` | Toggle the two-pane split view |
| `Ctrl++`, `Ctrl+-`, `Ctrl+0` | Zoom in / out / reset this site |
| `Ctrl+1` … `Ctrl+8`, `Ctrl+9` | Switch to tab N / last tab |
| `F9` | Reader mode |
| `F11` | Fullscreen |
| `Ctrl+Tab`, `Ctrl+Shift+Tab` | Next / previous tab |
| Double-click tab strip | New tab (on a tab: toggle maximize) |
| `Alt+←`, `Alt+→` | Back / forward |

## Gotchas worth knowing before editing

- **WebView2 is an `HwndHost`.** WPF content cannot paint above it. Every flyout/panel is a
  `Popup` (its own HWND), and while a home tab is active the WebView2 is `Hidden` rather than
  merely covered, otherwise the native start page would be invisible.
- **Resident tabs are the contract.** `TabResidencyPolicy` keeps every page live unless the user
  enables the memory saver; do not "optimise" by freezing background tabs by default. A frozen tab
  must capture `window.scrollY` before the WebView is disposed and restore it after the rebuild.
- **The new-tab page is native, not a web page.** Its wallpaper is a WPF layer and its tiles come
  from `QuickSitePolicy` (custom shortcuts in `Settings.QuickSites`, then the shipped defaults,
  minus `Settings.HiddenQuickHosts`) — never scrape the page through WebView2. A photo always gets
  the translucent content card; when the Bing fetch is still running or offline the accent wash is
  the fallback, so the page must never render blank. Adding a quick-site field means editing
  `BrowserSettings`, its `Normalize` and the shell's add/update/remove methods together.
- **Theme is a persisted enum with light in slot 0.** `ThemeMode` order is Light/Dark/System and
  `ThemeBox.SelectedIndex` maps straight onto it; keep the combo in that order. Chrome colours come
  from `ThemeService` (palette → resources), the start page rebuilds itself on
  `ThemeService.Changed`, and the native caption is repainted through DWM.
- **The extension registry is versioned, not a folder list.** `state/extensions.json` is
  `{version, extensions, pending, tombstones, syncedVersion}`; `ExtensionStore.Load` still reads the
  old bare array of folders (WebView2 id kept as `webViewId`, canonical id rebuilt from the path).
  `ExtensionPolicy` owns Chrome-style 32-character ids and the cross-device fingerprint — it must
  stay byte-compatible with `extensionFingerprint` in `core/src/sync-policy.mjs` (a shared unit test
  pins the values). Removing an extension writes a tombstone and never reloads the page; installing
  or reloading one reloads the active tab so its content script takes effect.
- **Extension code never syncs.** The `extensions` scope carries identity plus user choices only;
  a record whose extension is not installed here shows up as a “来自其他设备” row and is adopted
  (enabled state, hosts) if the same fingerprint is installed later. The deployed Worker must list
  `extensions` in `VALID_SCOPES` — the client reports “服务端尚未启用” instead of pretending.
- **Publish regression guard.** Do not add `-p:IncludeNativeLibrariesForSelfExtract=true` to the
  publish: with that flag the SDK silently stops publishing `assets/rules/android-network.json`,
  and the browser blocks nothing. `build.ps1` fails the build if the rule table is missing.
- **Shared assets.** `windows/assets` is generated; edit `core/` and run
  `powershell -File windows/Scripts/sync-core.ps1`, which copies bytes and compares SHA-256
  (Windows PowerShell 5.1 text cmdlets would re-encode the UTF-8 scripts).
- **Blocking responds with an empty 200**, matching Android, so pages do not surface network
  errors for blocked subresources.
- **Bookmarks upgrade in place.** `bookmarks.json` used to be a bare array; `BookmarkStore.Load`
  still reads that shape and rewrites it as the versioned folder document on the next save.
- **Clear-on-exit runs before the window closes** and needs a live WebView2 profile. It is skipped
  when the session never opened a page; Clear Site Data from settings shows a toast in that case.
