# Windows shell (preview)

A native Windows client on **WPF + WebView2**, built to test how the browser behaves on a
desktop WebView2 host. It is a preview shell: it consumes `core/` (injected scripts, the
compiled ad-rule table, color tokens) and is not part of the phone V1 matrix, the HAP signing
pipeline, or any store release.

```
windows/
  src/ZhuoBrowser.Core/      policy + persistence, no WPF (unit-tested)
  src/ZhuoBrowser.App/       WPF shell, WebView2 host, chrome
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
cd windows\tests\ZhuoBrowser.Core.Tests; dotnet test          # policy, blocker, session, reader
ZhuoBrowser.exe --smoke                                      # drives a real fixture page
```

`--smoke` loads a local article fixture, asserts that the network blocker fired, enters reader
mode, opens an in-private tab, checks `session.json` never gained the private tab, captures
screenshots, and exits non-zero on failure. Everything lands in
`%LOCALAPPDATA%\ZhuoBrowser\state\smoke\` (`smoke.json`, `01-home.png` … `07-home-restored.png`).

## What this shell does

| Area | Behaviour |
|---|---|
| Tabs | Tab strip, new/close/switch, middle-click close, per-tab blocked counter |
| Private tabs | WebView2 InPrivate profile; history, session and permission writes skipped |
| Start page | Native WPF page (`browser://home`), quick sites from history, bookmarks row |
| Address bar | URL/search resolution from `UrlPolicy`, omnibox suggestions from history + bookmarks |
| Blocking | Same 50k-rule `android-network.json` table as Android, matched host-suffix + path fragment; document requests are never blocked; exact-host allow list |
| Cleanup | Shared `content-cleanup-standard.js` after each load (cookie walls, interstitials) |
| Reader | Shared `reader-extraction-core.js` + reader typography (paper/font size/line height) |
| Find | WebView2 native find with match counter |
| Desktop UA | Per-tab desktop user agent + mobile Weibo rewrite |
| Downloads | `DownloadStarting` into `Downloads\ZhuoBrowser`, progress list |
| Persistence | Settings, session (private excluded), history, bookmarks as JSON in `%LOCALAPPDATA%` |
| Permissions | Camera/microphone/location prompt before WebView2's, remembered per origin, never for private tabs |
| Theme | Light/dark/system from `core/tokens/color.json`; WebView2 `PreferredColorScheme` follows |

Not implemented (deliberately out of scope for the preview): split panes, sidebar, IAP /
article library, cloud sync, extensions, auto-update, default-browser registration, DLNA-style
media controls. The phone V1 feature matrix stays authoritative for those.

## Shortcuts

| Keys | Action |
|---|---|
| `Ctrl+T` / `Ctrl+Shift+N` | New tab / new private tab |
| `Ctrl+W` | Close tab |
| `Ctrl+L` | Focus address bar |
| `Ctrl+R`, `F5` | Reload |
| `Ctrl+F` | Find in page |
| `Ctrl+D` | Bookmark |
| `Ctrl+H` / `Ctrl+J` / `Ctrl+,` | Library / downloads / settings |
| `F9` | Reader mode |
| `Ctrl+Tab`, `Ctrl+Shift+Tab` | Next / previous tab |
| `Alt+←`, `Alt+→` | Back / forward |

## Gotchas worth knowing before editing

- **WebView2 is an `HwndHost`.** WPF content cannot paint above it. Every flyout/panel is a
  `Popup` (its own HWND), and while a home tab is active the WebView2 is `Hidden` rather than
  merely covered, otherwise the native start page would be invisible.
- **Live-tab budget.** Only `Settings.LiveTabBudget` tabs keep a mounted WebView2; the oldest
  inactive one is disposed and reloads on activation (the desktop analogue of the phone shells'
  live-webview budget).
- **Publish regression guard.** Do not add `-p:IncludeNativeLibrariesForSelfExtract=true` to the
  publish: with that flag the SDK silently stops publishing `assets/rules/android-network.json`,
  and the browser blocks nothing. `build.ps1` fails the build if the rule table is missing.
- **Shared assets.** `windows/assets` is generated; edit `core/` and run
  `powershell -File windows/Scripts/sync-core.ps1`, which copies bytes and compares SHA-256
  (Windows PowerShell 5.1 text cmdlets would re-encode the UTF-8 scripts).
- **Blocking responds with an empty 200**, matching Android, so pages do not surface network
  errors for blocked subresources.
