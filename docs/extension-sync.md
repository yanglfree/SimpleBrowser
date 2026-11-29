# Cross-device extension sync (`extensions` scope)

Windows and macOS must be able to carry the same extension choices through the shared account so a
user can install an extension once, adjust it once, and find the same state on the other machine.
This document is the contract; the canonical types live in `core/spec/sync-models.ts`, the merge is
`mergeExtensionSync` in `core/src/sync-policy.mjs`, the C# mirror is
`windows/src/ZhuoBrowser.Core/Policy/ExtensionSyncPolicy.cs`, and the service allow-list is
`VALID_SCOPES` in `cloudflare/auth-service/src/sync-v3.ts`.

## What syncs and what never does

| Field | Synced | Why |
|---|---|---|
| `id` | yes | Canonical Chrome-style id (32 chars, `a`–`p`) or a built-in slug |
| `name`, `version` | yes | Display + fingerprint input; also the fallback identity |
| `source` | yes | `built_in` / `unpacked` / `packaged` / `user_script` |
| `enabled`, `pinnedToToolbar`, `allowInPrivate` | yes | The user's choices |
| `hostAccess`, `allowedHosts`, `blockedHosts` | yes | Chrome-style site access (macOS enforces it today) |
| `fingerprint` | yes | `sha256(lower(trim(name)) + "\0" + trim(version))[0..16]` |
| `installedAt`, `updatedAt` | yes | Newest-wins merge + tombstone comparison |
| install folder, WebView2/WKWebView runtime id, manifest body, `lastLoadError` | **no** | Device-local, and extension code never leaves its machine |

Payload:

```json
{
  "extensions": [
    {
      "id": "abcdefghijklmnopabcdefghijklmnop",
      "name": "Dark Reader",
      "version": "4.9.1",
      "source": "unpacked",
      "enabled": true,
      "pinnedToToolbar": true,
      "allowInPrivate": false,
      "hostAccess": "on_all_sites",
      "allowedHosts": [],
      "blockedHosts": [],
      "fingerprint": "6de57237a53d1341",
      "installedAt": 1760000000000,
      "updatedAt": 1760000100000
    }
  ],
  "tombstones": [{ "id": "…", "deletedAt": 1760000200000 }],
  "updatedAt": 1760000300000
}
```

A pulled record is adopted only into extension state the platform can honour. macOS additionally
has to leave Windows-only or unknown fields untouched rather than writing local defaults back, or
the two clients would fight on every sync.

## Identity rules (must be byte-identical on both clients)

- ids: `sha256(seed)` → 16 bytes → each nibble mapped to `a`–`p`.
  - unpacked: `unpacked:<absolute folder path>` (machine-specific; sync matches by fingerprint)
  - packaged: `pkg:<manifest name>:<package file name>` (portable)
  - user script: `userscript:<namespace>:<name>` (portable)
  - built-in: fixed slugs such as `ext-dark-reader` (portable)
- fingerprint: lowercase, collapse internal whitespace runs to one space, trim; version trimmed and
  lowercased, `"0"` when empty; append `"\0"`, SHA-256, take 16 lowercase hex characters.
  Pinned by unit tests on both sides (`6de57237a53d1341` for `Dark Reader` / `4.9.1`).

## Merge

1. Tomstones: union by id, keep the newest `deletedAt`, drop entries older than 60 days.
2. Records: union by id, newest `updatedAt` wins (local wins an exact tie).
3. Drop records whose tombstone is at least as new as their `updatedAt`.
4. Collapse by fingerprint: newest `updatedAt` wins; an exact tie keeps the lexicographically
   smaller id, so the scope converges on one record per extension even when two devices seeded
   different path-based ids.
5. Sort by `installedAt`, then `id`; `updatedAt` = max(local, remote, records, tombstones, now).

Apply step (per client): a record matching a local install by id **or** fingerprint overwrites the
synced fields when newer; a record with no local install becomes a *pending* row ("来自其他设备")
that never installs code by itself. Removing an extension writes a tombstone; a remote tombstone
removes the pending row but **never uninstalls a local extension** (Chrome behaves the same way).

macOS bundles five curated built-in extensions (`ext-dark-reader`, …) that Windows does not ship.
Their records therefore stay pending on Windows — that is the intended behaviour, not a bug: the
scope can only adopt choices for code that exists on the device.

Push is CAS like the other scopes: pull → merge → push with the pulled version; on `409` merge the
conflict payload and retry once with the conflict version.

## Status by client

- **Windows** — complete: `ExtensionPolicy`, `ExtensionStore` (installed/pending/tombstones +
  `syncedVersion`), `ExtensionSyncPolicy` (build/parse/merge/apply), manager UI, and
  `SyncExtensionsAsync` in `MainWindow` wired into the manual and startup sync. Pending records are
  included in the pushed payload so a device that lacks the code cannot erase another device's
  install. The client reports “服务端尚未启用 extensions 范围（部署后生效）” when the deployed
  Worker predates the scope.
- **macOS** — complete: `macos/ZhuoBrowserMac/Core/ExtensionSyncPolicy.swift` mirrors the shared
  merge, `ExtensionManager` persists `pendingExtensions` / tombstones / `syncedVersion` (optional
  fields keep old registries decodable), adopts synced choices on the first local install of the
  same id or fingerprint, and writes a tombstone on uninstall; `AccountManager.syncWithCloud` pulls,
  merges, pushes and retries conflicts for the scope; `ExtensionManagerView` lists “来自其他设备”.
  Contract tests live in `macos/ZhuoBrowserMacTests/ExtensionSyncTests.swift`.
- **Worker** — code complete (`extensions` in `VALID_SCOPES`, `tsc --noEmit` passes under the
  project's strict config); the deployed Worker must be redeployed before the scope is accepted.
  Contract test: `cd cloudflare/auth-service && node --test test/sync-scopes.test.mjs`.

> The macOS sources were syntax-checked (tree-sitter Swift) and written against the existing APIs,
> but this checkout was produced on Windows where no Swift toolchain exists. Run
> `cd macos && xcodegen generate && xcodebuild test -project ZhuoBrowserMac.xcodeproj -scheme ZhuoBrowserMacTests -destination 'platform=macOS' CODE_SIGN_IDENTITY="-"` on a Mac before shipping a DMG.

## When it syncs

Both clients sync the scope on sign-in/startup, on a manual “立即同步”, and — so the two machines
follow each other without the user thinking about it — a few seconds after any local extension
change (install, enable/disable, pin, site grant, uninstall). The change is debounced (2 s on macOS,
3 s on Windows) to collapse an install → reload → toggle burst into one push; remote application
never raises the local-change signal, so the two clients cannot ping-pong.

Windows additionally pulls when the window is activated and every five minutes (throttled to one
attempt per minute), so a change made on macOS shows up without restarting the browser.

## Verification before claiming end-to-end sync

The three clients share golden fixtures in `core/spec/fixtures/extension-sync/`
(`local.json`, `remote.json`, `merged.json`) plus a generated table (`cases.json`, produced by
`core/test/tools/gen-extension-sync-cases.mjs`). Every client must merge the same inputs to exactly
the same output, so a drift in one client's merge is caught before two devices disagree — the
tombstone-ordering divergence between JS and C# was found by this table.

1. `node --test core/test/sync-policy.test.mjs` and `node --test cloudflare/auth-service/test/*.test.mjs`.
2. `dotnet test windows/tests/ZhuoBrowser.Core.Tests` (fingerprint parity, golden merge, apply by
   fingerprint, pending/tombstone propagation).
3. `windows/build.ps1` (published `--smoke` asserts the sync payload, pending row, packaged install).
4. macOS: `xcodegen generate` + the macOS test target (`ExtensionSyncTests` also reads the golden
   fixtures).
5. Worker, end-to-end against a real local instance (register → push → pull → 409 → retry → third
   device):
   ```bash
   cd cloudflare/auth-service
   npm install --legacy-peer-deps
   npx wrangler d1 migrations apply zhuobrowser-auth-db --local
   npx wrangler dev --local --ip 127.0.0.1 --port 8787 --compatibility-date 2026-05-03
   node test/worker-sync-e2e.mjs   # or: npm run test:e2e
   ```
   The `--compatibility-date` override is only needed while the bundled `workerd` is older than
   the date in `wrangler.jsonc`.
   With the Worker still running, `ZHUO_LOCAL_WORKER_URL=http://127.0.0.1:8787 ZhuoBrowser.exe --smoke`
   additionally drives the real Windows `AccountService` against the handler (register → push v1 →
   pull sees the installed extension → stale push conflicts → retry v2).
6. Two-device manual pass after the Worker redeploy: install on macOS, sign in on Windows, confirm a
   pending row; install the same extension there, confirm the synced enabled state; toggle on
   Windows, sync, confirm macOS.
