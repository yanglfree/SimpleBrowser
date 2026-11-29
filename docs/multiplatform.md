# Multi-platform architecture

Zhuoyue Browser is a HarmonyOS NEXT product on ArkWeb. iOS and Android are
native shells that share scripts, rules, and contracts through `core/`.
Harmony is not rewritten in Flutter.

See `core/README.md` for the portable package and `core/spec/kernel.md` for
the kernel method table.

## Decision

- Keep the shipping ArkTS client as the product source of truth.
- Implement iOS with SwiftUI + `WKWebView`.
- Implement Android with Jetpack Compose + system `WebView`.
- Share injected JavaScript, EasyList compilation, design tokens, and model
  JSON keys. Do not share UI widgets.

Flutter-OH remains the right stack for other youdroid apps. It is the wrong
stack for a browser kernel: `AdsBlockManager`, live-webview hibernation,
multi-window, and downloads do not survive a PlatformView rewrite.

## Phone V1 vs later

The living matrix is `core/spec/phone-v1.json`. FEATURES.md labels the same
buckets in prose. Harmony-only items (AdsBlockManager, specified windows,
AGC IAP, HAP signing) stay in this repository's existing pipelines.

## Sync rule

`ohos/entry/src/main/ets/constants/AppConstants.ets` owns injected scripts.
`cd core && npm run export-js:check` fails CI if `core/js/` drifts.
Change the ArkTS constants, then regenerate the snapshot.

Layout: `ohos/` Harmony client, `ios/` SwiftUI shell, `android/` Compose +
WebView shell, `windows/` WPF + WebView2 preview shell, `web/` marketing site. Sync iOS scripts and compiled content rules with
`ios/Scripts/sync-core.sh`. iOS Phone V1 now compiles `core/rules` into
`WKContentRuleList`, keeps private tabs on a non-persistent data store, and
hibernates webviews beyond the live-tab budget. Reader mode, find-in-page, and
desktop UA are available from the address-bar action menu. Settings, sharing,
and `WKDownload` attachments are in this shell as well. Bookmarks, history, and
omni suggestions follow the shared `core` library policy; private tabs never
write those records. Per-site allow-list uses exact `rawHost` matching, same as
Harmony: blocking is skipped for listed hosts and restored when the host is
removed. Camera, microphone, and location use an in-app confirmation first,
then the system permission prompt; private tabs do not persist those decisions.

Sync Android scripts and compact `{host,path}` network rules with
`android/Scripts/sync-core.sh` (not Safari JSON). The Compose shell now has
native home, tabs, private tabs, background `shouldInterceptRequest` blocking,
per-site allow-list, bookmarks, history, omni suggestions from the shared
`core` library policy, and `Intent.ACTION_SEND` sharing. Private tabs never
write those records. Reader mode, find-in-page, and desktop UA are available
from the address-bar action menu. Attachment downloads use `DownloadListener`
and app-private storage with `FileProvider` sharing. Camera, microphone, and
location use an in-app confirmation first, then the system permission prompt;
private tabs do not persist those decisions.

## Windows (desktop shell)

`windows/` is a WPF + WebView2 desktop shell, still not a store release. It reuses the same
generated `core/js` scripts, the Android compact `{host,path}` rule table
(`core/rules/android-network.json`), and `core/tokens/color.json`, synced byte-for-byte with
`windows/Scripts/sync-core.ps1`. Policy that is worth testing (address parsing, blocking,
history/bookmarks/folders/favorites, session shape, reader typography, suggestions/ranking,
residency, zoom, security, downloads) lives in `windows/src/ZhuoBrowser.Core` with xunit coverage;
the WPF layer is chrome only.

Feature set now follows the macOS desktop client: resident tabs by default with an opt-in memory
saver (freeze LRU background tabs, capture and restore scroll, critical-pressure emergency valve),
pinned/reorderable/mutable tabs with a recently-closed list, named WebView2 profiles with isolated
cookie/login partitions, bookmark folders plus a new-tab favorites grid, an offline reading list
built from `article-capture.js`, a persistent download manager (pause/resume/cancel/open), per-site
zoom, a security centre (tracking prevention, DNT, HTTPS-first with HTTP fallback, autofill,
clear-on-exit), a Bing daily wallpaper archive, unpacked Chromium/Edge extensions, a docked
sidebar, a macOS-style full-bleed start page with personal favorites and folder tiles,
a configurable SHA-256-verified auto-updater, custom page context menu,
print/save/fullscreen, real popup windows for `window.open`, HKCU default-browser registration with
the Windows Settings hand-off, and a single-instance URL hand-off. The account service is wired for
email/password + OTP login and cross-device **settings and bookmarks** sync (DPAPI token, v3
folders/items/tombstones). Two-pane split view and the docked sidebar are implemented as well.

The extension systems on macOS and Windows are one contract, not two ports. Both parse MV2/MV3
manifests with the same rules (`ExtensionManifest` in Swift and
`windows/src/ZhuoBrowser.Core/Models/ExtensionModels.cs`), derive the same Chrome-style 32-character
ids (`unpacked:<path>`, `pkg:<name>:<file>`, `userscript:<ns>:<name>`), and compute the same
`fingerprint = sha256(lower(name) + "\0" + version)` so a record synced from one client can be matched
on the other. macOS runs its own injection runtime (content scripts, action popups, `chrome.*`
bridge); Windows delegates injection to WebView2's native extension host and manages installs, a
managed `.zip`/`.crx` folder, enable/disable/reload and permission disclosure — Chrome's runtime on
Windows, a custom one on macOS, with identical identity and sync semantics. An `extensions` sync
scope carries identity + user choices only (never code): enabled, pinned, private-tab choice, host
access, allowed/blocked hosts, plus 60-day tombstones. `core/spec/sync-models.ts` and
`core/src/sync-policy.mjs#mergeExtensionSync` are the canonical payload and merge, mirrored by
`ExtensionSyncPolicy` in C# and `ExtensionSyncPolicy.swift` on macOS; both clients pull, merge and
push the scope, and `cloudflare/auth-service/src/sync-v3.ts` lists it in `VALID_SCOPES`. The full
contract, identity rules and per-client status are in [extension-sync.md](extension-sync.md).

The new-tab page matches the macOS start page: light is the shipped theme with dark and
follow-system in Settings → 外观 (the section leads the panel, and follow-system tracks desktop
changes, including the native title bar), a Bing daily wallpaper is the default source with an
accent-wash fallback when the fetch has not landed, the top-right 背景 chip switches source in
place, and the quick-access grid is seeded from the same shipped defaults Harmony uses
(`DEFAULT_QUICK_SITES`) with add/edit/remove/reorder persisted in settings. Double-clicking the
empty tab strip opens a tab. Known limits: the extension manager loads local unpacked/`.zip`/`.crx`
extensions and `.user.js` scripts only (no Web Store) and WebView2 applies a loaded extension to the
whole profile, so the macOS “仅指定站点/点击时生效” grant has no Windows counterpart; article-bundle
cloud sync is not wired, and the updater needs a configured manifest URL.

Two WebView2 facts shape the shell: the control is an `HwndHost`, so every overlay is a `Popup` and
a home tab hides the WebView rather than covering it; and publishing with
`IncludeNativeLibrariesForSelfExtract` silently drops the rule table, so `windows/build.ps1` owns
the publish line and verifies the asset. `ZhuoBrowser.exe --smoke` exercises blocking, reader mode,
private tabs, profile partitioning, panels, bookmark folders/favorites, the offline reading list,
the memory saver and scroll restore, downloads, popup windows, extension content scripts, the
extension manager (metadata/fingerprint, permission detail, enable toggle, sync payload, pending
remote record, packaged install/remove, `.user.js` import, and an `extensions` scope round-trip
against a loopback auth fixture including the CAS-conflict retry), the docked
sidebar, account login + settings sync (local fixture), update download/hash, network navigation,
the start-page contract (shipped quick-access tiles, wallpaper layer, light default theme plus a
dark switch, custom wallpaper), the tab strip's double-click, and session persistence, writing
screenshots and `smoke.json` under `%LOCALAPPDATA%\ZhuoBrowser-smoke\state\smoke`.

