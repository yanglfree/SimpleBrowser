# HarmonyOS Release Readiness (1.1.0 / 1000027)

Prepared for ZhuoBrowser `1.1.0` (`versionCode: 1000027`), superseding the stale `1.0.1` baseline. Live on-shelf version in Huawei Developer Center is `1.0.3` (`versionCode: 1000026`, updated 2026-09-21 19:59:46 CST), which already covers Phone, Tablet, and PC/2in1.

This file separates facts verified from the repository and live store metadata from external console gates that still require manual action. It is preparation evidence only; it does not mean a `1.1.0` package has been built, associated, uploaded, submitted, reviewed, or published.

## Privacy data flow

| Data or capability | Stored on device | Sent to ZhuoBrowser service | Sent to another party | Purpose and trigger | Store declaration guidance |
| --- | --- | --- | --- | --- | --- |
| Browsing history, tabs, bookmarks, quick sites, settings and site exceptions | Yes | No (unless the user signs in and enables cloud sync) | Page requests go to the website or search provider chosen by the user | Core browser behavior | Do not declare as developer-collected data for signed-out usage. Explain local storage and user-controlled deletion. |
| Cookies, web storage and cache | Yes, managed by ArkWeb | No | Exchanged with the visited website as required by the website | Website session and page loading | Do not declare as developer-collected data. Disclose that websites apply their own policies. |
| Offline article source URL, title, author, excerpt, extracted HTML/Markdown, images, topics, notes, highlights and reading position | Yes | No (synced only if the user signs in with an active Pro entitlement) | Only when the user explicitly exports or shares a file | Pro local reading library | Declare under optional cloud sync when signed in; local-only when signed out. |
| Optional reliability events | Yes, in the HarmonyOS `hiAppEvent` directory | Yes, `trending.youdroid.top` (only after explicit consent & opt-in, and strictly outside private tabs) | No | Anonymous crash/performance reliability and feature-usage metrics | Declare anonymous, opt-in diagnostics omitting URLs, hosts, page text, search terms, and private sessions. |
| Optional cross-platform account & cloud sync | Yes (AssetStore token + Preferences cache) | Yes, `auth.zhuobrowser.youdroid.top` (Cloudflare D1 & R2) | Identity providers chosen by the user (Email OTP/password, Huawei Account on HarmonyOS, Google Sign-In strictly outside Mainland China) | Optional multi-device sync of bookmarks/folders, cross-platform settings allowlist, site controls, non-private remote device tabs, and (for Pro) offline article metadata/snapshots | Declare optional account credentials & synced user content; note browsing works 100% signed out and permanent deletion is available via 「账号中心 → 永久注销并删除账号」 (`DELETE /api/auth/account`). |
| Random installation identifier (`install_id`) | Yes | Yes, `gateway.youdroid.top` | No | Entitlement lookup, verification, restore, duplicate-delivery prevention, and optional `user_id ↔ install_id` cross-device Pro sharing | Declare a pseudonymous identifier used for app functionality and fraud prevention. |
| AppGallery purchase evidence | Pending purchase state may be stored until completion | Yes, `gateway.youdroid.top` | AppGallery processes the payment | Product ID/type, order ID, purchase token, raw purchase data, idempotency key, platform/app ID, client event time and reason are sent for verification or restore | Declare purchase information used for app functionality and fraud prevention. The app does not receive bank-card or payment-password data. |
| Camera and microphone | No app-owned recording | No | Granted to the requesting website only after a site request and user decision | WebRTC or web capture initiated by the visited website | Keep the sensitive-permission usage reasons. State that ZhuoBrowser does not retain or upload captured media. |
| Precise or approximate location | Site decision is stored locally | No | Granted to the requesting website only after a site request and user decision | Website geolocation initiated by the visited website | Keep the sensitive-permission usage reason. State that ZhuoBrowser does not retain or upload location coordinates. |
| Clipboard text | Read only through the explicit Visit Clipboard Link action | No | The resulting address is sent to the selected website when the user visits it | User-initiated navigation | State the explicit trigger if asked about clipboard access. |

Supported deletion behavior:

- Settings can clear history, cookies, web storage, cache, site permissions and exceptions by the selected time range.
- Bookmarks and offline articles can be deleted individually.
- Account Center provides irreversible self-service deletion (`DELETE /api/auth/account`), removing the cloud account, synced scopes, device tabs, and R2 snapshots/avatars.
- Uninstalling removes app-private data. Files the user exported or downloaded via the system document picker remain under user control.
- Purchase and entitlement records remain on the verification service for the period required to deliver purchases, restore entitlements, process refunds and meet legal obligations.

## Sensitive permission explanations

| Permission | Console explanation |
| --- | --- |
| Camera | A visited website can request camera access. ZhuoBrowser asks the user before granting the request and does not retain or upload captured media. |
| Microphone | A visited website can request microphone access. ZhuoBrowser asks the user before granting the request and does not retain or upload audio. |
| Precise and approximate location | A visited website can request location access. ZhuoBrowser asks the user before granting the request and does not retain or upload the returned coordinates. |

`READ_WRITE_DOWNLOAD_DIRECTORY` was removed from `ohos/entry/src/main/module.json5`; file downloads use the system document picker (`picker.DocumentViewPicker`). The release profile and `ohos/entry/src/main/module.json5` must remain aligned.

## Age rating questionnaire notes

- Current live content rating on Developer Center: `HW: 16+`, `ClassInd: 16`.
- The app is not designed only for children.
- The app provides user-directed access to the open web and offers AppGallery in-app purchases and auto-renewable subscriptions.

## Release materials and console gates (1.1.0 / 1000027)

| Gate | Current state | Required action |
| --- | --- | --- |
| Public privacy policy | Published and verified (2026-11-26 wording) | Keep `https://browser.youdroid.top/privacy.html` in the store draft; matches in-app `PrivacyConsentDialog.ets`. |
| In-app legal disclosures & links | Aligned in `1.1.0` | `PrivacyConsentDialog.ets` matches live `web/privacy.html`; `SettingsPage.ets` exposes User Agreement, Privacy Policy, and telemetry upload disclosure. |
| Phone / Tablet / PC (2in1) store screenshots | Live `1.0.3` already has 3 screenshots for each device type (`4` Phone, `5` Tablet, `19` 2in1) | Optionally refresh PC/2in1 & Phone screenshots to showcase new `DesktopBookmarkBar`, inline omnibox, and account sync. |
| Huawei Account Kit `client_id` metadata | Configured (2026-12-19) | `metadata[name="client_id"] = "6917615697859663256"` added to `ohos/entry/src/main/module.json5` (confirm Account Kit enabled in Developer Center console before device QA). |
| Developer Center certificate fingerprints | Registered and verified (2026-12-19) | Both active `all_debug` and `all_dis` cert SHA-256 fingerprints are registered via `connect-api-cli provision fp-add` and verified via `provision fp-list` (`totalCount: 3`, including 1 legacy fingerprint). |
| Backend Huawei OAuth verification | Configured (2026-12-19) | `HUAWEI_CLIENT_ID` secret set on `cloudflare/auth-service` (`zhuobrowser-auth-service`) to enforce strict `aud` validation on Huawei `idToken`. |
| Fresh `1.1.0` real-device QA | MatePad Pro (`WEB-W00`, OS 7.0.0.111 / API 26) passed (2026-12-19) | 18/28 passed, 0 failed, 0 blocked, 10 not-run (phone-only/excluded/not re-run). Huawei Account one-tap login passed end-to-end; fixed wide-screen full-bleed layout on `SettingsPage` and `AccountCenterSheet` and re-verified on device (`tool/agent_harmony_tests/report.html`). Optional phone & 2in1 hardware spot-check recommended before upload. |
| Store App Pack (`app_gallery`) | Candidate built locally (`1.1.0 / 1000027`) | Build and verify via `scripts/mobile_cicd/build_harmony_artifacts.sh` to `output/harmony-release-1.1.0/ZhuoBrowser-HarmonyOS-1.1.0+1000027.app` (local gitignored artifact; manual Developer Center upload/submission still pending real-device QA). |
| Filing material | App shows `鄂ICP备2024064800号-14A` | Keep supporting console record up to date. |

## Verification notes

- Live Developer Center version: `1.0.3 (1000026)`, last approved on `HUAWEI MateBook Pro` (HarmonyOS 6.1.0) and `HUAWEI Mate 80 Pro` (HarmonyOS 6.1.0).
- Signing source `~/.config/zhuobrowser/signing.json` profiles (`debug`, `app_gallery`, `internaltesting`) are all currently valid with IAP capability enabled.
- Automated `main` CI runner is currently queued; local verification runs `core`, `scripts`, `scripts/mobile_cicd`, `ohos` hypium unit tests, and `hvigorw assembleHap`.
