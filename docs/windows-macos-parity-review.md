# Windows to macOS Parity Review & Remediation Handoff

Date: `2026-11-29`. Source baseline: `main` at `dc1fb51` (`feat(windows): complete the desktop shell and the extension system`).
Target audience: Engineering agents tasked with bringing `windows/` (`WPF + WebView2`) up to real functional, security, sync, and distribution parity with `macos/` (`SwiftUI + WKWebView`).

> [!IMPORTANT]
> All findings below are derived from direct source inspection across `macos/`, `windows/`, `core/`, `cloudflare/auth-service/`, `web/`, and `.github/workflows/`, not from `README.md` summaries.
> Where `windows/README.md` or `dc1fb51` overstates parity (or contradicts actual code), the source code truth is documented below.

---

## Executive Assessment

- **Codebase Scale**:
  - `macos/`: `34,666` lines across `68` Swift files (`App/`, `Core/`, `UI/`), plus `24` XCTest suites (`222` tests in `macos/ZhuoBrowserMacTests/`).
  - `windows/`: `22,608` lines across `55` C#/XAML source files (including `1,512` lines in `SmokeRunner.cs` and `195` lines in `build.ps1`), plus `6` xUnit files (`135` test methods / `187` cases in `windows/tests/ZhuoBrowser.Core.Tests/`, testing `ZhuoBrowser.Core` only — zero unit tests against `ZhuoBrowser.App`).
- **Real Parity Verdict (~55%–60% complete; ~40%–45% remaining gap)**:
  - Happy-path desktop browsing chrome exists and passes `ZhuoBrowser.exe --smoke`, and Windows is **genuinely ahead of macOS in 7 concrete areas** (Section 1 — preserve all of them).
  - However, **18 concrete P0/P1 bugs, cross-device sync data-clobbering risks, privacy/isolation leaks, broken UI routes, and unwired dead policies** exist in the current Windows codebase (Section 2).
  - **8 major macOS capability groups** (`M01`–`M07` in Section 3) are either completely missing or reduced to minimal placeholders:
    1. Built-in extensions (5 curated MV3 tools), toolbar pinned extension buttons + live `default_popup` flyouts, and `GM_*` UserScript runtime (`M01`).
    2. Dedicated Account Center, region-gated Google & Apple OAuth, avatar upload, identity linking, permanent account deletion, Pro entitlement display, and `site_controls` / `device_tabs` sync (`M02`).
    3. Encrypted Credential Vault, `autofill-agent.js` + Windows Hello AutoFill, password manager UI + CSV import/export, leaked-password checks, Safe Browsing (`blocked-link-guard.js`), DoH, and Hardened No-JIT mode (`M03`).
    4. Non-destructive tab suspend / `read-form-draft.js` / `TabRestorePolicy` wiring + toolbar `MemorySaverBadge`, `CookieSessionStore` / `sessionStorage` restart continuity, and EasyListChina CSS cosmetic blocking (`M04`).
    5. Start-page desktop seed library & icons, 5 Pexels preset wallpapers + thumbnail picker, folder popover ("Open All"), tile drag reorder, live search suggestions, and active site-owned favicon discovery (`M05`).
    6. Omnibox Tier-1 host aggregation & clean `displayAddress`, dual-pane Bookmark Manager (`Ctrl+Shift+O`) with Netscape HTML import/export, offline Reading List image caching, Download retry/Save-As, `Ctrl+F5` force reload, and Multi-Window (`Ctrl+N`) per-profile isolation (`M06`).
    7. `ShuYiShuAnalytics` telemetry, real Windows installer + working self-update, `win-arm64` builds, `DefaultBrowserService` `UserChoice` detection, `web/` & `run_release.sh` integration, and `.github/workflows/ci.yml` gating (`M07`).

---

## 0. Remediation Status (`2026-11-29`, after `ce44ee1..c584dd4`)

**Batches A and B are closed** (18/18 confirmed defects). The feature batches (C–G) are untouched.

| Item | Status | Where |
|---|---|---|
| `B01` bookmark sync data loss | **Fixed** — UTC-millisecond records with a legacy-key migration, every `SyncBookmarkItem`/`SyncBookmarkFolder` field round-trips, tombstone-vs-newer-item semantics match `mergeBookmarkSync`, and a persisted dirty flag suppresses pushes with no local diff | `windows/src/ZhuoBrowser.Core/Storage/BookmarkStore.cs`, `Policy/BookmarkSyncPolicy.cs` |
| `B02` settings sync wipe + stale chrome | **Fixed** — pushes overlay the canonical keys onto the last pulled document (persisted at `state/settings-sync-base.json`), `appearance`/`reader*`/`searchSuggestionsEnabled` are mapped both ways, and a merge re-applies theme, tracking prevention and color scheme immediately | `Policy/SettingsSyncPolicy.cs`, `Policy/SettingsSyncBaseDocument.cs` |
| `B03` allowlist keyed on the ad host | **Fixed** — the decision uses the tab's top-level host (popup: its own document URL) for both interception and cosmetic cleanup | `Blocking/BlockingPolicy.cs` |
| `B04` document exemption / `200 OK` / counters | **Fixed** — only a main-frame document (`Sec-Fetch-Dest`) is exempt, blocked subresources answer `403`, per-page counts reset on main-frame navigation with a separate session total | `Blocking/BlockingPolicy.cs`, `Blocking/BlockedTally` |
| `B05` private-tab leaks | **Fixed** — private downloads never reach `downloads.json`, InPrivate extensions use their own profile key and require `AllowInPrivate`, `ActiveIndex` is computed on the filtered list | `App/BrowserShell.cs`, `App/BrowserTab.cs` |
| `B06` popup topmost / DPI | **Fixed** — popups reposition on move/resize/DPI, suspend on deactivate/minimize and restore on activate; the suggestion surface follows the address capsule | `App/MainWindow.xaml(.cs)` |
| `B07` shortcuts swallowed by WebView2 | **Fixed** — one `HandleBrowserShortcut` table shared by the window and the wrapper-forwarded view `PreviewKeyDown` | `App/MainWindow.xaml.cs`, `App/BrowserShell.cs` |
| `B08` updater / missing runtime | **Partially fixed** — the runtime precheck (with the official Evergreen link) and guarded view creation are in; the installer, version unification, `Mandatory` and non-modal badge remain in Batch G | `App/App.xaml.cs`, `App/MainWindow.xaml.cs`, `App/BrowserShell.cs` |
| `B09` context-menu “收藏此页” | **Fixed** — saves the page and opens the star popover | `App/BrowserShell.cs`, `App/MainWindow.xaml.cs` |
| `B10` start page bugs | **Fixed** — manual add-bookmark dialog, real solid background, reachable history fallback, pinned Bing date, custom wallpaper copied into the state folder | `App/StartPage.xaml.cs`, `App/BookmarkEditDialog.xaml(.cs)`, `App/MainWindow.xaml.cs` |
| `B11` split-view dispose leak | **Fixed** — detaches from whichever host owns the view | `App/BrowserShell.cs` |
| `B12` dead policies | **Fixed** — restore/stale/refresh wired with no duplicate history on wake, `back` wakes instead of resetting, tile reorder exposed in the tile context menus, default-browser report checks the recorded command and `UserChoice` | `App/BrowserShell.cs`, `App/StartPage.xaml.cs`, `Core/Policy/DefaultBrowserPolicy.cs`, `App/DefaultBrowserService.cs` |
| `B13` profile deletion / clear-data | **Fixed** — tabs close and the partition is deleted, every known profile is cleared (temporary controller when none is live), DOM storage/IndexedDB/service workers included, honest copy | `App/BrowserShell.cs`, `App/MainWindow.xaml` |
| `B14` download lifecycle | **Fixed** — remove cancels the transfer, dangerous types confirm before writing, aborted-download tabs close | `App/BrowserShell.cs`, `Core/Models/DownloadModels.cs` |
| `B15` HTTPS-first cert downgrade | **Fixed** — fallback limited to `SecureConnectionFault` connection/protocol faults | `Core/Policy/SecurityPolicy.cs`, `App/BrowserShell.cs` |
| `B16` popup / OAuth handling | **Fixed** — blank targets, `OAuthPolicy` port (geometry, chrome hints, identity hosts, OIDC paths), `left`/`top`, popup permissions through the per-site store, nested popups, system-scheme hand-off | `Core/Policy/OAuthPolicy.cs`, `App/BrowserShell.cs`, `App/WebPopupWindow.cs` |
| `B17` omnibox UX / Baidu host | **Partially fixed** — Baidu uses the desktop host; the ghost-completion/IME/Enter work remains (Batch F) | `Core/Policy/UrlPolicy.cs` |
| `B18` CLI / HTML5 fullscreen | **Fixed** — every target opens, restored sessions are preserved, `--private`, `zhuo://` routing, Esc leaves page fullscreen first | `App/App.xaml.cs`, `App/MainWindow.xaml.cs`, `Core/Policy/InternalRoutePolicy.cs` |

**Verification performed here**: `dotnet test windows/tests/ZhuoBrowser.Core.Tests` — 235 tests pass
(the suite now runs deterministically on a non-Windows host, so it can gate CI), and
`dotnet build windows/src/ZhuoBrowser.App -p:EnableWindowsTargeting=true` compiles the whole WPF
project (XAML included) with 0 warnings / 0 errors on macOS. What that still cannot prove is runtime
behaviour: **the `ZhuoBrowser.App` changes need `windows/build.ps1` + `ZhuoBrowser.exe --smoke` on a
Windows machine before they are called verified** — in particular the popup/DPI tracking, the
accelerator-key forwarding, the nested-popup hand-off, the start-page wallpaper re-encode and the
WebView2 runtime precheck.

**Not started**: Batches C–G (`M01`–`M07`), i.e. built-in extensions and the pinned toolbar strip,
the `GM_*` runtime, the account centre and OAuth, the credential vault, `TrySuspendAsync` freezing,
the dual-pane bookmark manager, the installer/deep links, telemetry, `win-arm64` and the CI job.
Two smaller `B` leftovers are folded into those batches: the rest of `B17` (ghost completion, IME
guard) and the installer half of `B08`.

---

## 1. Windows Parity & Windows-Ahead Capabilities (Preserve — Do Not Regress)

Do **not** rewrite or remove these working Windows features while closing gaps; fix only the specific defects noted in Section 2.

| Area | Windows Implementation | macOS Status | Notes for Implementing Agent |
|---|---|---|---|
| **Dual-Pane Split View (`Ctrl+Shift+D`)** | `BrowserShell.cs:450-605`, `MainWindow.xaml:327-409`, `MainWindow.xaml.cs:467-587` | Missing on macOS | Protects both pane tabs from hibernation (`BrowserShell.cs:3645-3648`) and persists pane layout (`SessionSnapshot.cs:25, 70-72`). Fix `B11` leak in `DisposeView`. |
| **Docked Sidebar (`Ctrl+Shift+B`)** | `MainWindow.xaml:411-476`, `MainWindow.xaml.cs:660-840` | Popovers/sheets only | 304 px docked bookmarks / reading-list / history rail with search and open-in-new-tab. |
| **Reader Mode (`F9`) & Offline Reading List (`Ctrl+Shift+S`)** | `BrowserShell.cs:947-1021, 2107-2245`, `ScriptBundle.cs:46-55, 99-220`, `ReadingModels.cs:1-299`, `ReadingListStore.cs:1-111` | **Unwired on macOS** (`BrowserTab.swift:19` is dead) | Reuses `reader-extraction-core.js`, `reader-exit.js`, and `article-capture.js` with CSP-sandboxed offline HTML. Add local image caching in `M06`. |
| **Renderer Crash Recovery UI** | `BrowserShell.cs:2912, 3362-3374`, `MainWindow.xaml:355-364, 397-406` | Missing (`webViewWebContentProcessDidTerminate` absent) | `ProcessFailed` renders per-pane `CrashOverlay` with `ReloadTabForCrash`. |
| **Tab Strip Desktop Actions** | `BrowserShell.cs:361-375, 693-707, 751-795`, `MainWindow.xaml.cs:929-991, 1060-1067` | Missing on macOS `CompactTabBarView.swift` | Pin/unpin group clamping, `core.IsMuted` mute + icon, duplicate tab, close-to-right, middle-click close, drag reorder, double-click new tab/maximize. |
| **Per-Site Zoom & 5-Kind Site Permission Store** | `SiteZoomPolicy.cs:1-63`, `BrowserShell.cs:1039-1133`, `SitePermissionPolicy.cs:1-44`, `BrowserShell.cs:3449-3510` | macOS zoom is transient; only session Camera/Mic | Origin-keyed remember/deny for Camera, Microphone, Location, Notifications, ClipboardRead (bypassed for `IsPrivate`). |
| **Omnibox Engine Bangs, `Shift+Delete` & Date-Grouped History** | `UrlPolicy.cs:97-128`, `MainWindow.xaml.cs:1407-1417, 3326-3382`, `HistoryStore.cs:23, 66-78` | Missing bangs & `Shift+Delete`; macOS history is flat 500 | Supports `g `, `b `, `ddg `, `bing ` prefixes, `Shift+Delete` on history suggestions, 2,000-entry frecency history, and date grouping. |
| **Live Download Pause/Resume, Tracking Prevention, DNT/GPC, Asset Hash Sync & `--smoke`** | `BrowserShell.cs:2667-2697, 2384-2398, 2967-2978`, `windows/Scripts/sync-core.ps1:1-91`, `SmokeRunner.cs:1-1512` | No live pause; `tracker-block.js` is a no-op stub; no `--smoke` | Keep `sync-core.ps1 -Check` SHA-256 verification and extend `SmokeRunner.cs` per batch. |

---

## 2. Confirmed Bugs, Data-Loss Risks & Dead Code (`B01`–`B18`)

All items below exist in shipped Windows code today and **must be fixed before or alongside feature parity work**.

| ID / Priority | Windows Location | Defect & Runtime Impact | macOS / Core Reference | Required Fix |
|---|---|---|---|---|
| **B01 / P0** | `BookmarkSyncPolicy.cs:22-55`, `BookmarkStore.cs:5-52`, `MainWindow.xaml.cs:2458-2513` | **Cross-device bookmark sync data loss**: Truncates UTC ms to seconds (`Seconds()`/`* 1000`), hardcodes `"isRead": true` (destroying Harmony/iOS Read-Later unread items), `"tags": []`, `"iconName": "bookmark.fill"`, `"colorHex": ""`, and `"isPinnedToStartPage": true` on folders, drops `shortTitle`, and pushes unconditionally on every sync. | `core/spec/sync-models.ts:27-59`, `core/src/sync-policy.mjs:113-287` | Persist UTC ms (`Int64`), preserve all `SyncBookmarkFolder` / `SyncBookmarkItem` fields (even those unused by Windows UI), align merge/tombstone behavior with `mergeBookmarkSync`, and skip push when no local diff exists. |
| **B02 / P0** | `SettingsSyncPolicy.cs:13-24`, `BrowserShell.cs:2514-2529`, `MainWindow.xaml.cs:2663-2720` | **Cross-device settings sync field wipe & stale live UI**: Pushes a 9-key dictionary that overwrites the entire `settings` scope document, wiping macOS/Harmony fields (`safeBrowsingLevel`, `leakedPasswordDetectionEnabled`, `secureDNSEnabled`, `secureDNSProvider`, `customSecureDNSURL`, `javascriptJITOptimizationEnabled`, `appearance`, `webDarkMode`, `webDarkModeExcludedHosts`, `minimumFontSize`, `readerFontSize`, `readerLineHeight`, `readerPaper`, `ruleStrength`, `customSearchTemplate`, `searchSuggestionsEnabled`). Also `ApplyRemoteSettingsPayload` never calls `SetTheme` / `ApplyRuntimeSettings()`, leaving live tabs/chrome stale. | `AccountManager.swift:697-793`, `core/src/sync-policy.mjs:12-27` | Round-trip unknown JSON keys from the last pulled `settings` scope on push, align canonical keys (`appearance`, `readerFontSize`, `readerLineHeight`, `readerPaper`, etc.), and apply theme/runtime settings immediately on remote merge. |
| **B03 / P0** | `BrowserShell.cs:2998, 3079-3083` | **Per-site adblock allowlist broken**: `ApplyRequestPolicy` checks `Settings.IsHostAllowed(parsed.Host.ToLowerInvariant())` on `e.Request.Uri` (the ad/CDN host, e.g. `doubleclick.net`) instead of the page host (`UrlPolicy.RawHost(tab.Url)`), so allowlisting `example.com` does not unblock third-party resources on `example.com`. `OnNavigationCompleted` (`:3079`) also runs `ContentCleanupStandard` without checking `IsHostAllowed`. | `TabController.swift:287-288, 332` | Check allowlist against the tab's top-level host `UrlPolicy.RawHost(tab.Url)` (and popup source host) in both `ApplyRequestPolicy` and `OnNavigationCompleted`. |
| **B04 / P0** | `BrowserShell.cs:2987, 3003-3010, 3013-3038` | **Blocker skips all ad `<iframe>`s, breaks subresources with `200 OK`, and miscounts per-page stats**: `e.ResourceContext == Document` skips third-party `<iframe>` navigations; returning `200 OK` (`Content-Type: text/plain`, empty body) triggers `<script onload>` instead of `onerror` and causes `fetch().json()` / ES-module / CORS errors; `tab.BlockedCount` never resets on main-frame `OnNavigationStarting`. | `NetworkBlockRules.cs`, `BrowserShell.cs:3003-3010` | Exempt only main-frame document navigations (check `Sec-Fetch-Dest: document` / main-frame URL match, not subframes), return `403 Forbidden` (not `200 OK`) for blocked subresources, and reset per-page `BlockedCount` on main-frame navigation start while keeping a separate session cumulative tally. |
| **B05 / P0** | `BrowserShell.cs:1507-1528, 2866, 2910, 3376-3407, 3531, 3544` | **Private-tab leaks & session index bug**: (1) `HandleDownloadStarting` writes `IsPrivate` tab downloads to persistent `downloads.json` (contradicting `windows/README.md:78`); (2) `EnsureViewAsync` passes `tab.ProfileName` to `ApplyRegisteredExtensionsAsync` even when `tab.IsPrivate == true`, poisoning `_profiles`/`_extensionsApplied` and ignoring `AllowInPrivate`; (3) `PersistSession` computes `ActiveIndex` before filtering out `IsPrivate` tabs. | `CLAUDE.md`, `ExtensionModels.swift`, `BrowserSession.swift` | Track `IsPrivate` on `DownloadStarting` and keep private downloads in memory only; key InPrivate extension registration as `__inprivate__` and load only extensions with `AllowInPrivate == true`; compute `ActiveIndex` on the filtered non-private list. |
| **B06 / P0** | `MainWindow.xaml:481, 1164, 1206, 1251`, `MainWindow.xaml.cs:131, 1794-1809` | **WPF `Popup` topmost bleed over other apps & drag/DPI detachment**: `OverlayPopup`, `SuggestionPopup`, `FindPopup`, and `ToastPopup` use `StaysOpen="True"` (`WS_EX_TOPMOST`) without `LocationChanged`, `StateChanged`, `DpiChanged`, or `Deactivated` handlers — floating over other apps on `Alt+Tab` and staying stranded when the window moves or changes monitor DPI. `SuggestionPopup` also hardcodes `Width="560"` in XAML (`:1166`). | WPF `Popup` + `HwndHost` rules (`windows/README.md:166`) | Hook `LocationChanged`, `StateChanged`, `DpiChanged` to reposition open popups (bump `HorizontalOffset` and call `PositionOverlays()`), and close/suspend popups on `Deactivated` / `Minimized` (restoring `OverlayPopup`/`FindPopup` on `Activated`). |
| **B07 / P0** | `MainWindow.xaml.cs:3680-3924`, `BrowserShell.cs:2883-2936` | **Browser shortcuts swallowed when `WebView2` has focus**: Shortcuts only bind `Window.OnPreviewKeyDown`. When focus is inside `WebView2` (`HwndHost`), Chromium intercepts `Ctrl+F`, `Ctrl+H`, `Ctrl+J`, `Ctrl+P`, `Ctrl+S`, `Ctrl+T`, `Ctrl+W`, `Ctrl+R`, `F5`, `F11`, `Ctrl+Tab`. | `ZhuoBrowserMacApp.swift:544-900` | Subscribe to `CoreWebView2Controller.AcceleratorKeyPressed` (and/or `WebView2.PreviewKeyDown`), forward app shortcuts to `MainWindow` while preserving text editing (`Ctrl+C/V/X/A/Z`) and DevTools (`F12`, `Ctrl+Shift+I`). |
| **B08 / P0** | `UpdateService.cs:47-63, 170-192`, `MainWindow.xaml.cs:234, 2736-2834`, `windows/build.ps1:169-190`, `BrowserShell.cs:867`, `ZhuoBrowser.App.csproj:19`, `app.manifest:3` | **Broken self-update & Win10 missing-WebView2 crash**: `build.ps1` only builds `.zip`, but `LaunchInstaller` runs `.zip` via `UseShellExecute = true` (opens Explorer) and shuts down the app; `CurrentVersion` (`0.1.0`) disagrees with `app.manifest` (`1.0.0.0`); `Mandatory` is ignored; background check (`manual: false`) pops a modal `MessageBox`; and `BrowserShell.cs:867` calls `EnsureViewAsync` outside `try/catch`, crashing on Win10 without WebView2 Runtime. | `UpdateModels.cs:1-104`, `App.xaml.cs:16-25` | Guard `CoreWebView2Environment.GetAvailableBrowserVersionString()` + offer Evergreen Bootstrapper download/install on missing runtime; build a real installer (`setup.exe`) or an out-of-process zip updater; unify version metadata; honor `Mandatory` & non-modal startup badge. |
| **B09 / P1** | `BrowserShell.cs:3208, 3257-3259` | **WebView2 context menu `"收藏此页"` is a no-op**: `PageCommand.AddToFavorites` only fires `LibraryChanged` without saving a bookmark or opening `StarPopup`. | `MainWindow.xaml.cs:1488-1508` | Wire `PageCommand.AddToFavorites` to add/edit the active tab's bookmark and open `StarPopup` on `MainWindow`. |
| **B10 / P1** | `StartPage.xaml.cs:100-103, 289-350, 630-640`, `MainWindow.xaml.cs:218-232, 1967, 2202` | **Start page bugs**: (1) `OnAddBookmarkClick` checks `IsHome == false`, which is impossible on `StartPage`, leaving `"+ 添加书签"` unable to add a bookmark; (2) `WallpaperMode.None` ("无背景（纯色）") falls through `:100` to `AddAccentWash()`, never showing solid paper color; (3) `:324` adds `BuildAddQuickSiteTile()` before `:327`, making `History.TopSites` & `FavoritesHint` unreachable dead code; (4) startup Bing refresh (`MainWindow.xaml.cs:218-232`) overwrites a user-locked historical Bing date with today's image; (5) custom wallpaper stores raw external path instead of copying/downsampling locally. | `HomeBackgroundManager.swift:134, 211-237, 544-558`, `FavoritesSectionView.swift:212-264` | Support manual URL+title bookmark dialog from Start Page; respect `WallpaperMode.None` with `Brush_page_background`; fix tile fallback order; track `BingManualDateLocked` vs auto-daily; copy & downsample custom wallpapers into `AppPaths.StateFolder`. |
| **B11 / P1** | `BrowserShell.cs:3704` | **Split-view `DisposeView` leaks disposed `WebView2`**: Only calls `_contentHost?.Children.Remove(view)`, leaving disposed Pane 1 controls attached to `WebHost2` (`_secondaryContentHost`). | `BrowserShell.cs:560-579` | Remove from `(view.Parent as Panel)?.Children.Remove(view)` and clear both hosts as needed. |
| **B12 / P1** | `TabResidencyPolicy.cs:146-185`, `BrowserShell.cs:394-403, 907-910, 1266, 1377, 3071-3075, 3660`, `DefaultBrowserPolicy.cs:29-45`, `DefaultBrowserService.cs:26-38` | **Unwired dead policies**: (1) `TabRestorePolicy.Evaluate` & `IsStale` (`MainWindow.xaml:141`) are never called, wake-ups re-record duplicate `History.Record` visits, and `GoBack` on a hibernated tab calls `ShowHome` instead of waking; (2) `MoveFavorite` & `MoveQuickSite` have zero UI callers; (3) `DefaultBrowserPolicy.ExecutableFromCommand` is never called, so moved portable folders falsely report `IsRegistered() == true`, and `IsRegistered()` never checks Windows `UserChoice` (`ProgId`). | `TabController.swift:616-673, 914`, `DefaultBrowserManager.swift:164-206` | Wire `TabRestorePolicy.Evaluate` on wake (marking `IsStale`, skipping duplicate history on restore, waking on `GoBack`), add tile reorder UI, and check both `ExecutableFromCommand` existence and HKCU `UserChoice` in `DefaultBrowserService`. |
| **B13 / P1** | `BrowserShell.cs:2301-2324, 3717-3817`, `MainWindow.xaml:705` | **Profile deletion & data-wipe gaps + misleading copy**: `RemoveProfile` does not close tabs of the removed profile or delete its `WebView2` directory (`CoreWebView2Profile.Delete()`), so recreating the name resurrects old cookies; `ClearBrowsingDataAsync` aborts if `_profile` is null (e.g. on `browser://home`), clears only one profile, and omits `AllDomStorage`/`IndexedDb`/`ServiceWorkers`; `MainWindow.xaml:705` falsely states extensions are isolated per profile. | `ProfileManager.swift:233-273`, `BrowserSession.swift:1232-1246` | Close/reassign tabs and delete WebView2 profile data on `RemoveProfile`; ensure `ClearBrowsingDataAsync` initializes a temporary profile if needed, wipes `AllDomStorage`, and iterates profiles or documents scope honestly; fix misleading extension copy. |
| **B14 / P1** | `BrowserShell.cs:2716-2723, 3301-3302, 3376-3395` | **Download lifecycle bugs**: `RemoveDownload` does not cancel active `row.Operation`; `HandleDownloadStarting` unconditionally sets `e.Handled = true`, suppressing Save-As and `.exe`/`.msi` SmartScreen/danger prompts; `target="_blank"` download links leave an orphan blank tab open. | `TabController.swift:744-751, 1149-1164`, `DownloadManager.swift:800-802` | Call `row.Operation?.Cancel()` in `RemoveDownload`; auto-close transient blank tabs that only initiated a download; surface dangerous-file confirmation and optional Save-As picker. |
| **B15 / P1** | `BrowserShell.cs:3054-3060`, `BrowserSettings.cs:71` | **HTTPS-First downgrades TLS cert errors to HTTP**: When `AlwaysUseSecureConnections` upgrades `http://` -> `https://` and fails on an invalid/MITM certificate, `OnNavigationCompleted` blindly falls back to cleartext `http://`. | `MainWindowView.swift:187-242` | Only fall back to HTTP on connection/TLS-protocol-unsupported errors when auto-upgraded — never bypass certificate validation errors silently. |
| **B16 / P1** | `BrowserShell.cs:3287-3291, 3359`, `WebPopupWindow.cs:30-38, 93-100` | **Popup & OAuth handling defects**: `window.open("", ...)` (`IsNullOrWhiteSpace(e.Uri)`) returns `null` to JS; popup `Left`/`Top` features are ignored; all popup permissions are hard-denied (`:3359`); nested `NewWindowRequested` forces single-window navigation (`WebPopupWindow.cs:93-100`); OAuth URLs without window dimensions are not detected. | `OAuthPolicy.swift:26-109`, `WebPopupWindow.swift:260-352`, `TabController.swift:1050-1079` | Allow empty/`about:blank` `window.open` popups (assign `e.NewWindow` before navigation), honor `features.HasPosition`, route popup permission prompts through `OnPermissionRequested`, and port `OAuthPolicy` URL detection. |
| **B17 / P1** | `MainWindow.xaml.cs:1339-1406`, `OmniSuggestions.cs:143-160`, `UrlPolicy.cs:25` | **Omnibox UX & Baidu desktop URL**: `AddressGhost` desyncs when `AddressBox` scrolls horizontally, completes full deep paths instead of stopping at host `/` boundaries, is ignored when pressing `Enter` without `Tab`/`→`, lacks IME composition guards, and `UrlPolicy.cs:25` sends desktop users to `https://m.baidu.com/s?word=`. | `OmniboxSuggestionPolicy.swift:360-400`, `OmniboxAutocompleteView.swift:78-95, 274-295`, `BrowserSettings.swift:28` | Switch Baidu URL to `https://www.baidu.com/s?wd=`; use native `TextBox` selection for host-boundary completion, guard against active IME composition (`InputMethodManager`), and commit active completion on `Enter` when appropriate. |
| **B18 / P1** | `App.xaml.cs:62-85`, `MainWindow.xaml.cs:245-248, 3710-3715` | **CLI launch & HTML5 fullscreen defects**: Cold-start `_initialUrl` overwrites the restored `ActiveTab` (`:247`) instead of opening a new tab (or reusing only `IsHome`); `App.xaml.cs:84` drops multi-URL CLI arguments via `.FirstOrDefault()`; `zhuo://` and `--private` CLI flags are rejected; pressing `Esc` in HTML5 fullscreen exits window fullscreen (`:3710`) without calling `document.exitFullscreen()`. | `SingleInstanceGuard.swift:86-98`, `BrowserSession.swift:512-541` | Open all CLI URLs/files (reusing `ActiveTab` only if `IsHome`), support `zhuo://` & `--private`, and exit DOM fullscreen cleanly on `Esc`. |

---

## 3. Feature-by-Feature Gap Matrix (`M01`–`M07`)

### M01 — Extension System: Built-Ins, Toolbar Action Popups & UserScript Runtime

- **macOS Baseline**:
  - `BuiltInExtensions.swift:1-1481`: Ships **5 curated MV3 extensions** (`ext-dark-reader` Dark Mode Pro, `ext-page-translator`, `ext-media-sniffer`, `ext-super-copy`, `ext-userscript-studio`).
  - `ExtensionToolbarViews.swift:1-644`: Renders pinned extension buttons in the toolbar (`ExtensionToolbarBarView`), live badge text/color, green active-host dot, context menu (pause on host, host access mode, options, unpin, reload, disable), and `ExtensionPopupPopoverView` hosting a live `default_popup` WebView (`340×390`).
  - `ExtensionRuntimeBridge.swift:1-833`: Full `chrome.*` + UserScript `GM_*` polyfill (`GM_getValue`, `GM_setValue`, `GM_deleteValue`, `GM_listValues`, `GM_addStyle`, `GM_xmlhttpRequest`, `GM_setClipboard`, `GM_registerMenuCommand`, `GM_info`, `unsafeWindow`) + `@require` support.
  - `ExtensionManagerView.swift:1-936`: Search, category tabs (`全部扩展` / `已启用` / `内置精选` / `第三方与脚本`), Developer Mode toggle, UserScript Creator sheet, and `zhuo://extensions` / `chrome://extensions` URL routing (`URLPolicy.swift:47-49`, `BrowserSession.swift:554-557`).
- **Windows Current State**:
  - Manifest parsing, Chrome/Edge import, `.zip`/`.crx` unpack, `.user.js` header parse -> MV3 `manifest.json`, and `extensions` cloud sync (`ExtensionSyncPolicy.cs`) are implemented.
  - **Missing on Windows**:
    1. Zero built-in extensions (explains why macOS built-ins show as `"来自其他设备"` pending rows on Windows).
    2. **Zero toolbar integration for `PinnedToToolbar`**: `MainWindow.xaml:284-300` only has one static `扩展` button opening `Overlay.Extensions`. Users cannot click extension icons, see badges, or open `ActionPopup` (`default_popup`) or `OptionsPage`!
    3. **No `GM_*` runtime for `.user.js`**: `UserScriptModels.cs:145-147` parses `@grant` into `ParsedUserScript.Grants` and then discards it; `userscript.js` is written raw (`:223-226`) with no `GM_*` polyfill, no `@require` fetching, and no `unsafeWindow` bridge, breaking most real-world Tampermonkey scripts.
    4. **No UserScript Creator/Editor UI**, no search/filter tabs in the manager, no `zhuo://extensions` address-bar route, and no explicit MV2 deprecation warning when Chromium WebView2 rejects MV2 extensions.
- **How to Implement on Windows**:
  - Materialize the 5 built-in MV3 extensions into `%LOCALAPPDATA%\ZhuoBrowser\BuiltIn\<id>` and seed them in `ExtensionStore` (idempotent by id/version).
  - Add a `PinnedExtensionsItems` strip before `ExtensionsButton` in `MainWindow.xaml` bound to enabled + `PinnedToToolbar` extensions; clicking an extension with `ActionPopup` opens a lightweight profile-sharing `WebView2` flyout/popup (`chrome-extension://<WebViewId>/<ActionPopup>`); clicking one with `OptionsPage` or no popup opens options or triggers action. Add a toolbar context menu to pin/unpin, open options, reload, or disable.
  - In `UserScriptParser.BuildManifest` / `Install`, emit a generated `gm-shim.js` before `userscript.js` (or background service worker for `GM_xmlhttpRequest` + `chrome.storage.local` cache sync for synchronous `GM_getValue`/`GM_setValue`), support `@require` download on install, and add a UserScript Editor dialog.
  - Note WebView2 limitation honestly in UI: WebView2 applies loaded extensions profile-wide and does not expose Chrome's runtime `on_click`/`on_specific_sites` host withholding for arbitrary unpacked MV3 extensions (still preserve synced values untouched in `ExtensionStore`).

---

### M02 — Account Center, OAuth (Google / Apple), Avatar & Full v3 Sync

- **macOS Baseline**: `AccountManager.swift:1-1248`, `AccountView.swift:1-599`, `MacOAuthCoordinator.swift:1-135`, `RegionAuthPolicy.swift:1-123`.
  - Dedicated Account Center sheet (`380 pt`) with segmented OTP (60s resend cooldown) & Password tabs.
  - Region-gated Google OAuth (`RegionAuthPolicy.isGoogleSignInAvailable()`, hidden in `CN`) + Apple Sign-In via `ASAuthorization` / web PKCE (`MacOAuthCoordinator` -> `/api/auth/oauth/exchange`).
  - Avatar upload with 160 px square JPEG compression (`POST /api/user/avatar`) and local cache.
  - Linked identities list & unlink (`DELETE /api/auth/identities/:provider`), permanent self-service account deletion (`DELETE /api/auth/account`), 401/403 token invalidation, and Pro entitlement status (`GET /api/pro/entitlement`).
  - Syncs **5** scopes on macOS: `bookmarks`, `settings`, `site_controls`, `extensions`, and `device_tabs` (with "来自其他设备的标签页" clickable list in `AccountView.swift:219-252`).
- **Windows Current State**: `AccountService.cs:1-545`, `MainWindow.xaml:554-640`, `MainWindow.xaml.cs:2319-2730`.
  - Only Email/Password + Email OTP + `bookmarks`/`settings`/`extensions` scopes exist inside the Settings scroll panel.
  - **Missing on Windows**:
    1. Google Sign-In & Apple Sign-In (Web PKCE via system browser + loopback HTTP or `zhuo://auth/callback` single-instance hand-off). *(Check `cloudflare/auth-service/src/auth-providers.ts:19, 46-52`: `normalizePlatform` currently maps `"windows"` to `'web'` — verify/extend `auth-providers.ts` & `sync-models.ts` if `'windows'` needs explicit platform recognition).*
    2. Dedicated Account Center popover/dialog, OTP 60s cooldown, avatar display/upload, linked identities, self-service account deletion (`DELETE /api/auth/account`), Pro entitlement badge, and 401/403 auto-logout during sync (`SyncScope` currently treats 401 as a generic error string).
    3. `site_controls` scope sync and `device_tabs` push + Remote Device Tabs UI.
    4. Fix `B01` and `B02` data-loss bugs in `BookmarkSyncPolicy` and `SettingsSyncPolicy`.

---

### M03 — Credential Vault, Biometric AutoFill & Security Suite

- **macOS Baseline**:
  - `CredentialStore.swift:1-492`: Keychain-backed `SavedCredential`, root-domain matching (`candidateHosts`), RFC 4180 Safari/Chrome CSV password importer (`CredentialCSVImporter`).
  - `TabController.swift:325-342, 1458-1707`, `AutoFillPopoverController.swift`, `AutoFillSuggestionView.swift`, `SavePasswordBannerView.swift`: Injects `autofill-agent.js`, gates fill with Touch ID (`LAContext`), offers native suggestion popover and Save/Update password banner, and warns on weak/leaked passwords (`SecurityRuntimeService.swift:73-103`).
  - `SecuritySettingsView.swift:1-717`: Safe Browsing level (`blocked-link-guard.js`), DoH provider picker (`SecurityRuntimeService.swift:35-52`), JS JIT hardening toggle (`makeHardenedNoJITScript()`), full Password Manager (search, biometric reveal, copy, delete, CSV import), and Passkey entitlement status (`PasskeyManager.swift`).
- **Windows Current State**:
  - Delegates entirely to WebView2's black-box `IsGeneralAutofillEnabled` / `IsPasswordAutosaveEnabled` (`BrowserShell.cs:2894-2895`) with **no** in-app password manager UI, **no** CSV import/export, **no** Windows Hello gate, **no** leaked-password warning, **no** `blocked-link-guard.js` Safe Browsing, **no** DoH configuration, and **no** No-JIT hardening.
- **How to Implement on Windows**:
  - Add a DPAPI-encrypted `CredentialStore` (or Windows `PasswordVault` + DPAPI metadata index) with `CredentialCSVImporter` (import/export).
  - Inject a thin WebView2 bridge shim (`window.webkit = { messageHandlers: { zhuoAutoFill: { postMessage: (msg) => chrome.webview.postMessage(msg) } } }`) before `core/js/autofill-agent.js` so the shared script works without diverging from `core/js/`. Gate fills and password reveals via Windows Hello (`UserConsentVerifier`) when available.
  - Add Save Password banner, AutoFill suggestion popup, Leaked/Weak password heuristic check, Safe Browsing toggle (`blocked-link-guard.js`), DoH args on `CoreWebView2EnvironmentOptions` (`--dns-over-https-mode` / `--dns-over-https-templates` when enabled), and `makeHardenedNoJITScript()` toggle.

---

### M04 — Tab Suspend/Snapshot Fidelity, `MemorySaverBadge`, Session Cookies & EasyList CSS Blocking

- **macOS Baseline**:
  - `TabStateSnapshot.swift`, `TabStateStore.swift`, `TabController.swift:551-673`: Binary `WKWebView.interactionState` archived up to 4 MB / 16-item LRU cache; preserves DOM, scroll, form inputs, and back/forward stack across freezes and app restarts.
  - `MemorySaverBadge.swift:1-126`: Toolbar indicator showing live/total tabs, pressure dot, and popover with `切换复用页面` (`liveReuseCount`) and `页面重建` (`pageRebuildCount`).
  - `CookieSessionStore.swift:1-643`: Persists session-only cookies + `window.sessionStorage` across restarts (excluding private tabs).
  - `ContentBlocker.swift:34-76`: Applies **5,601** `css-display-none` rules from `easylistchina.json` + `supplement.json`.
- **Windows Gap & Implementation**:
  - Use `CoreWebView2.TrySuspendAsync()` for in-process memory-saver freezing (retaining DOM, back/forward history, and scroll without teardown!) and fall back to `DisposeView` + `read-form-draft.js` capture only under critical memory pressure or app exit; wire `TabRestorePolicy.Evaluate` (`B12`) so stale/1h-refresh badges actually work; add a `MemorySaverBadge` button & popover to `MainWindow.xaml`.
  - Sync `core/rules/easylistchina.json` and `core/rules/supplement.json` in `sync-core.ps1`, extract `css-display-none` selectors at load time into an idempotent style-injector (`AddScriptToExecuteOnDocumentCreatedAsync`), and gate by `!Settings.IsHostAllowed(pageHost)`.
  - Add optional session-cookie & `sessionStorage` backup/restore via `CoreWebView2CookieManager` when `RestoreSessionOnLaunch` is enabled (excluding `IsPrivate`).

---

### M05 — Start Page Desktop Polish, Folder Popover & Active Favicon Engine

- **macOS Baseline**: `FavoritesManager.swift:1-520` (54 seeded bookmarks across 6 folders + 18 root items + 24 bundled PNG icons), `HomeBackgroundManager.swift:1-834` (5 bundled Pexels photos, thumbnail grid popover, Bing 30-day archive, date lock), `FavoritesSectionView.swift:1-971` (unified sortOrder up to 24, folder popover with inline edit & "Open All in New Tabs"), `MinimalStartView.swift:86-163` (live omnibox dropdown on Start Page), `SiteIconStore.swift` / `SiteIconPolicy.swift` (active HTML `<link rel=icon>` fetcher with 14-day cache).
- **Windows Gap & Implementation**:
  - Fix `B10` bugs; bundle/sync the 5 preset wallpapers and 24 site icons; build a `WallpaperPickerPopup` with thumbnails + Bing archive thumbnails; unify Start Page Favorites & Folders ordering; add `FavoriteFolderPopup` with inline CRUD + "Open All in New Tabs"; wire `MoveFavorite`/`MoveQuickSite` to drag-and-drop or explicit reorder buttons; wire `StartPage` `SearchBox` to `OmniSuggestions`; add background `HttpClient` favicon discovery (`FaviconPolicy`) with 14-day expiry for unvisited bookmarks.

---

### M06 — Omnibox Ranking, Dual-Pane Bookmark Manager, Offline Article Images & Multi-Window Profiles

- **macOS Baseline**:
  - `OmniboxSuggestionPolicy.swift:1-863` + `OmniboxAutocompleteView.swift:1-1053`: Tier-1 host aggregation (`SuggestionKind.host`), group headers, merged badges, real favicons, unfocused simplified `displayAddress`, `zhuo://extensions` navigation.
  - `BookmarkManagerView.swift:1-1248` + `LibraryModels.swift:1107-1264`: `860×580` dual-pane manager, smart views, 5 sort modes, folder reorder, multi-select batch actions, manual URL add/edit, Netscape HTML import/export.
  - `DownloadManager.swift:674-864`: Retry button, copy download URL, system file icons, Save-As path option (`Cmd+S`), auto-close blank download tabs.
  - `ProfileManager.swift:1-496` + `ProfileViews.swift:1-710` + `ZhuoBrowserMacApp.swift:918-935`: Multi-window per-profile (`WindowGroup`), 8 profile colors + 10 icons, isolated bookmarks/history/session per profile.
  - `WindowConfigurator.swift:1-120`: Integrated hidden-titlebar window chrome.
- **Windows Gap & Implementation**:
  - Port Tier-1 host grouping, real favicons, and unfocused `displayAddress` (`B17`); add dual-pane Bookmark Manager (`Ctrl+Shift+O`) with sort/batch/URL-edit and Netscape HTML import/export; add Download retry/copy-URL/file-icons/Save-As; add bounded local image caching (15s / 30 images / 5MB-per-image / 20MB-total per `docs/article-library-remediation.md`) + Markdown/HTML export to Reading List; add `Ctrl+F5`/`Ctrl+Shift+R` cache-bypass reload; implement `Ctrl+N` multi-window and per-profile isolated data folders (`%LOCALAPPDATA%\ZhuoBrowser\profiles\<id>\`); optionally merge tab strip into `WindowChrome` caption.

---

### M07 — Telemetry, Real Installer/Updater, `win-arm64`, Packaging & CI Gate

- **macOS Baseline**:
  - `ShuYiShuAnalytics.swift:1-810` + `TelemetryService.swift:1-189`: Thread-safe persistent queue (`https://trending.youdroid.top/api/events`), 18-fragment PII scrubber, exponential backoff, `isPrivate` suppression, Settings opt-out toggle. *(Note: `/v1/feedback` in-app feedback is missing on both macOS and Windows today; only `ios/` and `ohos/` have it.)*
  - `build-release-packages.sh:1-255`: Dual-arch (`arm64` + `x86_64`) signed/notarized `.dmg` + MAS build; `web/index.html` & `run_release.sh` ship macOS directly.
- **Windows Gap & Implementation**:
  - Port `ShuYiShuAnalytics` + `TelemetryService` (`platform: "windows"`, `prod_zhuobrowser_windows` / `dev_zhuobrowser_windows` appKey, strict `IsPrivate` suppression, Settings toggle).
  - Create a real per-user installer (`setup.exe` via Inno Setup or Velopack) registering Start Menu/Desktop shortcuts, `Uninstall` entry, `zhuo://` protocol + `.html`/`.htm`/`.xhtml`/`.mhtml`/`.svg`/`.webp`/`.pdf` associations, and WebView2 Evergreen Bootstrapper pre-check.
  - Fix `UpdateService` (`B08`) so self-updates execute `setup.exe /SILENT` or an out-of-process updater script that waits for `ZhuoBrowser.exe` exit, replaces files, and relaunches.
  - Add `win-arm64` support in `ZhuoBrowser.App.csproj` & `windows/build.ps1`.
  - Add `.github/workflows/ci.yml` job steps on the existing macOS ARM64 self-hosted runner to validate `windows/assets` sync (via Node/pwsh SHA-256 check) and `dotnet test windows/tests/ZhuoBrowser.Core.Tests` (and move pure host policies/view-models into testable assemblies).
  - Update `web/`, `run_release.sh`, `windows/README.md`, `FEATURES.md`, and `docs/multiplatform.md` once signed/tested artifacts are ready.

---

## 4. Platform Guardrails & Constraints for Follow-Up Agents

1. **WebView2 `HwndHost` Airspace**: Never place WPF controls over a visible `WebView2` — toggle `WebView2.Visibility = Hidden` for native pages/overlays (`StartPage`, `CrashOverlay`), use `Popup` HWNDs for overlays, and keep all `Popup` positions synced on `LocationChanged`/`StateChanged`/`DpiChanged`/`Deactivated` (`B06`).
2. **Never Hand-Edit Synced `core/` Mirrors**: `windows/assets/{js,rules,tokens}` and `macos/ZhuoBrowserMac/Resources/{js,rules}` are generated. If a shared JS file needs changes, edit `ohos/entry/src/main/ets/constants/AppConstants.ets`, run `cd core && npm run export-js`, run every platform's `sync-core` script, and commit together. For `autofill-agent.js`, prefer a tiny document-start WebView2 adapter shim (`window.webkit.messageHandlers.zhuoAutoFill` -> `chrome.webview.postMessage`) so `core/js/autofill-agent.js` works unchanged.
3. **Publish Regression Guard**: Never add `-p:IncludeNativeLibrariesForSelfExtract=true` to `dotnet publish` (`windows/build.ps1` verifies `assets/rules/android-network.json` survives publish).
4. **CI Cost Contract (`scripts/mobile_cicd/check_ci_cost_contract.py`)**: Never add `runs-on: windows-latest` to `.github/workflows/*.yml`; CI checks must run on the existing `[self-hosted, macOS, ARM64, harmonyos, zhuobrowser]` runner (`ZhuoBrowser.Core` and `ZhuoBrowser.Core.Tests` target `net9.0` and run cross-platform).
5. **External Release Gates**: Authenticode signing certificates, production update manifest URLs, and publishing `web/` Windows download links require explicit user configuration/approval — do not hardcode placeholder public download URLs into `web/` or ship unsigned binaries as "verified releases".

---

## 5. Recommended Execution Batches (`Batch A` – `Batch G`)

Execute in order; each batch should land as its own focused commit on `main` after passing `cd core && npm test`, `dotnet test windows/tests/ZhuoBrowser.Core.Tests` (plus `windows/build.ps1` + `--smoke` when on Windows).

1. **Batch A — P0 Data Integrity, Privacy & Blocker Correctness** (`B01`–`B05`, `B13`–`B15`)
   - Lossless `BookmarkSyncPolicy` & `SettingsSyncPolicy` round-trip + live theme/runtime apply.
   - Fix per-site allowlist page-host matching (`B03`), subframe `<iframe>` blocking + `403` blocked response + per-page counter reset (`B04`).
   - Fix `IsPrivate` download persistence, InPrivate extension isolation/poisoning, and `ActiveIndex` shift (`B05`).
   - Fix `RemoveProfile` disk/tab cleanup, `ClearBrowsingDataAsync` null-profile & `AllDomStorage` wipe (`B13`), `RemoveDownload` cancel + transient download tab auto-close (`B14`), and HTTPS-first cert-error downgrade (`B15`).
2. **Batch B — P0/P1 Windowing, Accelerators, Popups & Dead Policy Wiring** (`B06`–`B12`, `B16`–`B18`)
   - Fix `Popup` `LocationChanged`/`StateChanged`/`DpiChanged`/`Deactivated` tracking (`B06`) and `AcceleratorKeyPressed` shortcut forwarding (`B07`).
   - Fix WebView2 context-menu `"收藏此页"` (`B09`), `StartPage` bugs (`B10`), split-view `DisposeView` leak (`B11`), `TabRestorePolicy` / `IsStale` / history dedupe on wake (`B12`), blank `window.open("", ...)` + `OAuthPolicy` + popup permissions (`B16`), missing-WebView2 precheck (`B08` runtime part), and CLI / HTML5 fullscreen `Esc` (`B18`).
3. **Batch C — Extension System Completion (`M01`)**
   - Seed the 5 built-in MV3 extensions; build Pinned Extension Toolbar Strip + live `chrome-extension://` `ActionPopup` flyout + `OptionsPage` tab + toolbar context menu; add `GM_*` & `@require` UserScript runtime shim + UserScript Creator dialog + `zhuo://extensions` routing + MV2 error guidance.
4. **Batch D — Account Center, OAuth & Full v3 Sync (`M02`)**
   - Build dedicated Account Center dialog/popover, region-gated Google + Apple Web PKCE OAuth, avatar compression/upload, identity linking, permanent account deletion, Pro entitlement display, 401/403 session cleanup, `site_controls` sync, and `device_tabs` push + Remote Device Tabs UI.
5. **Batch E — Credential Vault, Biometric AutoFill, Security & Memory Fidelity (`M03`, `M04`)**
   - DPAPI Credential Store + `autofill-agent.js` shim + Save Password banner + Windows Hello gate + Password Manager + CSV import/export + Leaked Password warning + Safe Browsing (`blocked-link-guard.js`) + DoH + No-JIT toggle.
   - `CoreWebView2.TrySuspendAsync()` + `read-form-draft.js` + toolbar `MemorySaverBadge` + EasyListChina CSS cosmetic hiding + optional session-cookie/`sessionStorage` continuity.
6. **Batch F — Start Page, Omnibox, Dual-Pane Bookmark Manager & Multi-Window Profiles (`M05`, `M06`)**
   - Bundled 5 wallpapers + 24 icons, thumbnail `WallpaperPickerPopup`, Bing date lock, `FavoriteFolderPopup` ("Open All"), tile reorder, Start Page live suggestions, active HTML favicon fetcher.
   - Omnibox Tier-1 host aggregation, `displayAddress`, native selection completion & `www.baidu.com` fix (`B17`); dual-pane Bookmark Manager (`Ctrl+Shift+O`) with Netscape HTML import/export; Reading List bounded image caching + Markdown/HTML export; Download retry/Save-As; `Ctrl+F5`; Multi-Window (`Ctrl+N`) + isolated per-profile data directories.
7. **Batch G — Telemetry, Installer/Updater Closure, `win-arm64` & CI (`M07`, `B08`)**
   - Port `ShuYiShuAnalytics` + `TelemetryService`; unify versions; build Inno Setup / Velopack installer + working zip/installer self-update helper + `win-arm64` target + `DefaultBrowserService` `UserChoice` & moved-install check; wire `ZhuoBrowser.Core.Tests` + asset drift check into `.github/workflows/ci.yml`; reconcile `windows/README.md`, `FEATURES.md`, and `docs/multiplatform.md`.
