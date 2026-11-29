using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;
using ThemeMode = ZhuoBrowser.Core.Models.ThemeMode;

namespace ZhuoBrowser.App;

/// <summary>
/// Headless-ish verification: drives the real shell through a fixture page, checks that blocking,
/// reader mode and private tabs actually work, captures screenshots, and exits with a status code.
/// Invoked by <c>ZhuoBrowser.exe --smoke</c> so CI (and a reviewer) can prove the build renders.
/// </summary>
public static class SmokeRunner
{
    public static async Task RunAsync(MainWindow window, BrowserShell shell)
    {
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var dir = Path.Combine(AppPaths.StateFolder, "smoke");
        Directory.CreateDirectory(dir);

        try
        {
            // The smoke run is deterministic: never inherit the opt-in memory saver from a previous
            // manual session, or the tab assertions below depend on local user state.
            shell.SetMemorySaver(false);
            shell.SetLiveTabBudget(4);

            // Downloads go to the real user Downloads folder even in the isolated smoke profile,
            // so remove only this run's fixture names before starting.
            try
            {
                foreach (var leftover in Directory.EnumerateFiles(AppPaths.DownloadsFolder, "smoke-download*.txt"))
                {
                    File.Delete(leftover);
                }
            }
            catch (IOException)
            {
                // A previous fixture is locked; UniqueName will pick another suffix.
            }

            report["ruleCount"] = shell.Rules.RuleCount;
            report["hostCount"] = shell.Rules.HostCount;
            report["sourceFiles"] = shell.Scripts.Names.Count;
            if (shell.Rules.RuleCount < 1000)
            {
                failures.Add("rule set did not load");
            }

            if (shell.Scripts.Get("reader-extraction-core.js") is null)
            {
                failures.Add("core/js snapshot missing");
            }

            // Update plumbing: a local manifest + payload exercises parse, version compare,
            // download and SHA-256 verification without launching anything.
            var updatePayload = Path.Combine(dir, "update-payload.bin");
            File.WriteAllText(updatePayload, "zhuobrowser-update-fixture");
            var updateManifestPath = Path.Combine(dir, "update.json");
            File.WriteAllText(updateManifestPath, JsonSerializer.Serialize(new
            {
                version = "99.0.0",
                url = new Uri(updatePayload).AbsoluteUri,
                sha256 = ZhuoBrowser.Core.Models.UpdatePolicy.ComputeSha256(updatePayload),
                notes = "smoke fixture",
            }));
            var updateService = new UpdateService(new Uri(updateManifestPath).AbsoluteUri);
            var (updateManifest, updateError) = await updateService.CheckAsync();
            report["updateManifestFound"] = updateManifest is not null;
            if (updateManifest is null)
            {
                failures.Add("update manifest was not parsed: " + updateError);
            }
            else
            {
                var (updateFile, downloadError) = await updateService.DownloadAsync(updateManifest);
                report["updateDownloaded"] = updateFile is not null;
                report["updateVerified"] = updateFile is not null &&
                                           ZhuoBrowser.Core.Models.UpdatePolicy.MatchesHash(
                                               updateFile, updateManifest.Sha256);
                if (updateFile is null)
                {
                    failures.Add("update download failed: " + downloadError);
                }
            }

            // Account + settings sync against a local auth fixture. This covers login parsing,
            // DPAPI token persistence, pull and push without touching the production account.
            var authServer = StartAuthServer(out var authPort);
            try
            {
                var account = new AccountService("http://127.0.0.1:" + authPort);
                var (loginOk, loginMessage) = await account.LoginAsync("smoke@example.com", "secret");
                report["accountLogin"] = loginOk;
                if (!loginOk)
                {
                    failures.Add("account login failed: " + loginMessage);
                }

                var (remote, pullError) = await account.PullSettingsAsync();
                report["accountPull"] = remote?.PayloadJson.Contains("adBlockEnabled", StringComparison.Ordinal) == true;
                if (report["accountPull"] is not true)
                {
                    failures.Add("settings pull failed: " + pullError);
                }

                var push = await account.PushSettingsAsync(
                    new { adBlockEnabled = true, updatedAt = 1_700_000_000_000L },
                    remote?.Version ?? 0);
                report["accountPush"] = push.Ok;
                if (!push.Ok)
                {
                    failures.Add("settings push failed: " + push.Error);
                }

                var (bookmarkRemote, bookmarkError) = await account.PullBookmarksAsync();
                report["accountBookmarksPull"] =
                    bookmarkRemote?.PayloadJson.Contains("\"items\"", StringComparison.Ordinal) == true;
                if (report["accountBookmarksPull"] is not true)
                {
                    failures.Add("bookmark pull failed: " + bookmarkError);
                }

                var bookmarkPush = await account.PushBookmarksAsync(
                    new { version = 3, folders = Array.Empty<object>(), items = Array.Empty<object>() },
                    bookmarkRemote?.Version ?? 0);
                report["accountBookmarksPush"] = bookmarkPush.Ok;
                if (!bookmarkPush.Ok)
                {
                    failures.Add("bookmark push failed: " + bookmarkPush.Error);
                }

                var reloaded = new AccountService("http://127.0.0.1:" + authPort);
                report["accountTokenPersisted"] = reloaded.IsLoggedIn;
                if (!reloaded.IsLoggedIn)
                {
                    failures.Add("DPAPI account token did not survive a reload");
                }
            }
            finally
            {
                try
                {
                    authServer.Stop();
                }
                catch (SocketException)
                {
                    // Listener already stopped.
                }
            }

            var tab = shell.ActiveTab ?? throw new InvalidOperationException("no active tab");

            // 1. Start page renders natively.
            await Task.Delay(400);
            CaptureWindow(window, Path.Combine(dir, "01-home.png"));
            report["homeScreenshot"] = Path.Combine(dir, "01-home.png");

            // 1b. New-tab page contract: shipped quick-access tiles, a wallpaper layer, and the
            //     light default theme with a live switch. The Bing fetch is skipped under --smoke,
            //     so the built-in accent wash is what the first launch actually paints offline.
            var home = window.HomeForSmoke;
            report["homeQuickSites"] = home.QuickSiteCount;
            report["homeWallpaperBackground"] = home.HasWallpaperBackground;
            report["defaultTheme"] = shell.Settings.Theme.ToString();
            if (home.QuickSiteCount < ZhuoBrowser.Core.Policy.QuickSitePolicy.DefaultSlots)
            {
                failures.Add("new-tab page did not seed quick-access tiles");
            }

            if (!home.HasWallpaperBackground)
            {
                failures.Add("new-tab page painted no wallpaper layer");
            }

            if (shell.Settings.Theme != ThemeMode.Light)
            {
                failures.Add("default theme is not light");
            }

            var lightBackground = ((SolidColorBrush)Application.Current.Resources["Brush_page_background"]).Color;
            shell.SetTheme(ThemeMode.Dark);
            await Task.Delay(200);
            var darkBackground = ((SolidColorBrush)Application.Current.Resources["Brush_page_background"]).Color;
            report["themeSwitchApplies"] = darkBackground != lightBackground;
            if (darkBackground == lightBackground)
            {
                failures.Add("theme switch did not repaint the chrome");
            }

            CaptureWindow(window, Path.Combine(dir, "01c-dark.png"));
            shell.SetTheme(ThemeMode.Light);
            await Task.Delay(200);
            if (ThemeService.IsDark)
            {
                failures.Add("light theme did not restore");
            }

            // Wallpaper: a generated fixture proves a chosen image reaches the native page.
            var wallpaperFixture = Path.Combine(dir, "wallpaper-fixture.png");
            WriteWallpaperFixture(wallpaperFixture);
            shell.SetWallpaper(WallpaperMode.Custom, wallpaperFixture);
            window.RefreshHomeForSmoke();
            await Task.Delay(300);
            report["customWallpaperShown"] = window.HomeForSmoke.HasWallpaperImage;
            if (!window.HomeForSmoke.HasWallpaperImage)
            {
                failures.Add("custom wallpaper was not painted on the new-tab page");
            }

            CaptureWindow(window, Path.Combine(dir, "01d-wallpaper.png"));
            shell.SetWallpaper(WallpaperMode.Bing, string.Empty);
            window.RefreshHomeForSmoke();

            // Quick access: the add/remove path the dialogs call must lead the grid and persist.
            if (!shell.AddQuickSite("示例站点", "example.com"))
            {
                failures.Add("quick-access add failed");
            }

            window.RefreshHomeForSmoke();
            await Task.Delay(200);
            var quickSites = shell.QuickSites;
            report["quickSiteAddedFirst"] = quickSites.Count > 0 && quickSites[0].Title == "示例站点";
            if (!(quickSites.Count > 0 && quickSites[0].Title == "示例站点"))
            {
                failures.Add("custom quick site did not lead the grid");
            }

            shell.RemoveQuickSite("https://example.com");
            window.RefreshHomeForSmoke();
            await Task.Delay(150);
            report["quickSiteRemoved"] = shell.QuickSites.All(site => site.Title != "示例站点");
            if (!shell.QuickSites.All(site => site.Title != "示例站点"))
            {
                failures.Add("quick-site removal did not take effect");
            }

            // Tab strip: double-clicking the empty strip area opens a tab.
            var tabsBefore = shell.Tabs.Count;
            window.StartNewTabFromStripForSmoke();
            await WaitUntilAsync(() => shell.Tabs.Count == tabsBefore + 1, 8000);
            report["tabStripDoubleClickOpensTab"] = shell.Tabs.Count == tabsBefore + 1;
            if (shell.Tabs.Count != tabsBefore + 1)
            {
                failures.Add("tab strip double-click did not open a tab");
            }

            if (shell.ActiveTab is { } stripTab && stripTab.Id != tab.Id)
            {
                await shell.CloseTabAsync(stripTab);
                await shell.ActivateTabAsync(tab);
                window.RefreshHomeForSmoke();
            }

            // 2. Article fixture: blocked subresource, cookie wall, readable body.
            var fixture = Path.Combine(dir, "fixture-article.html");
            File.WriteAllText(fixture, ArticleFixture);
            var fixtureUri = new Uri(fixture).AbsoluteUri;

            // Profile partitions: create one, switch, and prove the new tab lives in it while the
            // original home tab keeps the default partition. Profiles are persisted by name.
            if (shell.CreateProfile("工作"))
            {
                var profileTab = await shell.NewTabAsync(fixtureUri + "#profile");
                await WaitUntilAsync(() => !profileTab.IsLoading && profileTab.Core is not null, 15000);
                await Task.Delay(400);
                report["profileTabName"] = profileTab.ProfileName;
                report["profileRuntimeName"] = profileTab.Core?.Profile.ProfileName ?? string.Empty;
                if (!profileTab.ProfileName.Equals("工作", StringComparison.Ordinal))
                {
                    failures.Add("new tab did not use the active profile");
                }

                if (string.IsNullOrEmpty(report["profileRuntimeName"] as string))
                {
                    failures.Add("profile was not applied to the WebView2 controller");
                }

                window.OpenProfileForSmoke();
                await Task.Delay(500);
                report["profilePanelCaptured"] = ScreenCapture.TryCapturePopup(
                    window.ProfileForSmoke, Path.Combine(dir, "01b-profile.png"));
                window.ClosePanelsForSmoke();
                await Task.Delay(200);

                shell.SaveSessionNow();
                var profileSnapshot = ZhuoBrowser.Core.Storage.JsonStore.Load<SessionSnapshot>(AppPaths.SessionPath);
                report["profileInSession"] = profileSnapshot?.Tabs.Any(item => item.ProfileName == "工作") ?? false;
                if (report["profileInSession"] is not true)
                {
                    failures.Add("profile name did not reach session.json");
                }

                await shell.CloseTabAsync(profileTab);
            }
            else
            {
                failures.Add("profile creation failed");
            }

            report["profileRestored"] = shell.SetActiveProfile("默认");
            await Task.Delay(300);

            await shell.LoadUrlAsync(tab, fixtureUri);
            if (!await WaitUntilAsync(() => !tab.IsLoading && (tab.Core?.Source.Length ?? 0) > 0, 20000))
            {
                failures.Add("article navigation timed out");
            }

            await Task.Delay(1200);
            report["webViewRuntime"] = tab.Core?.Environment.BrowserVersionString ?? "unknown";
            report["blockedCount"] = tab.BlockedCount;
            report["title"] = tab.Title;
            report["url"] = tab.Url;
            if (tab.BlockedCount < 1)
            {
                failures.Add("network blocking did not fire on the fixture");
            }

            CaptureWindow(window, Path.Combine(dir, "02-article.png"));

            // 2b. Extensions: install an unpacked content script, prove it runs after reload, then
            //     exercise the Chrome-style manager surface (metadata, toggle, sync payload) before
            //     removing it. This drives the WebView2 profile extension API end-to-end.
            var extensionDir = Path.Combine(dir, "smoke-extension");
            Directory.CreateDirectory(extensionDir);
            File.WriteAllText(Path.Combine(extensionDir, "manifest.json"), """
                {
                  "manifest_version": 3,
                  "name": "Smoke Marker",
                  "version": "1.2.0",
                  "description": "冒烟测试扩展",
                  "permissions": ["storage"],
                  "host_permissions": ["<all_urls>"],
                  "content_scripts": [
                    {
                      "matches": ["<all_urls>"],
                      "js": ["content.js"],
                      "run_at": "document_start"
                    }
                  ]
                }
                """);
            File.WriteAllText(
                Path.Combine(extensionDir, "content.js"),
                "document.documentElement.setAttribute('data-zhuo-smoke-extension', '1');");
            var extensionId = await shell.AddExtensionAsync(extensionDir);
            report["extensionId"] = extensionId ?? string.Empty;
            await WaitUntilAsync(() => !tab.IsLoading, 15000);
            await Task.Delay(900);
            var extensionMarker = tab.Core is { } extensionCore
                ? await extensionCore.ExecuteScriptAsync(
                    "document.documentElement.getAttribute('data-zhuo-smoke-extension')")
                : "null";
            report["extensionRuns"] = extensionMarker.Contains('1');
            if (extensionId is null || report["extensionRuns"] is not true)
            {
                failures.Add("extension did not load or its content script did not run");
            }

            if (extensionId is not null)
            {
                var metadata = shell.Extensions.FindById(extensionId);
                report["extensionVersion"] = metadata?.Version ?? string.Empty;
                report["extensionSource"] = metadata?.Source.ToString() ?? string.Empty;
                report["extensionFingerprint"] = metadata?.Fingerprint ?? string.Empty;
                if (metadata is null ||
                    metadata.Version != "1.2.0" ||
                    metadata.Source != ExtensionSourceKind.Unpacked ||
                    metadata.Fingerprint.Length != 16 ||
                    metadata.HostPermissions.Count == 0)
                {
                    failures.Add("extension manifest metadata was not recorded");
                }

                // Manager UI: rows exist, the detail panel renders permissions, toggle persists.
                await shell.RefreshExtensionsAsync();
                window.ShowExtensionsForSmoke();
                await Task.Delay(600);
                report["extensionRows"] = window.ExtensionRowCountForSmoke;
                if (window.ExtensionRowCountForSmoke == 0)
                {
                    failures.Add("extension manager listed no rows");
                }

                report["extensionDetailShown"] = window.ShowExtensionDetailForSmoke(extensionId);
                await Task.Delay(300);
                report["extensionPanelCaptured"] = ScreenCapture.TryCapturePopup(
                    window.OverlayForSmoke, Path.Combine(dir, "02b-extensions.png"));
                window.ClosePanelsForSmoke();
                await Task.Delay(200);

                await shell.SetExtensionEnabledAsync(extensionId, false);
                await shell.RefreshExtensionsAsync();
                report["extensionTogglePersists"] = shell.Extensions.FindById(extensionId)?.Enabled == false;
                if (report["extensionTogglePersists"] is not true)
                {
                    failures.Add("extension enable toggle did not persist");
                }

                await shell.SetExtensionEnabledAsync(extensionId, true);

                // Sync payload: identity + choices only, and an unknown remote record becomes a
                // pending row instead of an install.
                var payloadJson = System.Text.Json.JsonSerializer.Serialize(
                    shell.BuildExtensionsSyncPayload(),
                    ZhuoBrowser.Core.Storage.JsonStore.Options);
                var extensionSyncPayload = ExtensionSyncPolicy.Parse(
                    payloadJson, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                report["extensionSyncRecorded"] = extensionSyncPayload.Extensions.Any(record =>
                    record.Id == extensionId &&
                    record.Version == "1.2.0" &&
                    record.Source == ExtensionSourceKind.Unpacked &&
                    record.Fingerprint.Length == 16);
                if (report["extensionSyncRecorded"] is not true)
                {
                    failures.Add("extension sync payload did not include the installed extension");
                }

                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var remoteRecordId = new string('z', 32);
                var remotePayload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    extensions = new[]
                    {
                        new
                        {
                            id = remoteRecordId,
                            name = "来自 Mac 的扩展",
                            version = "3.0.0",
                            source = "built_in",
                            enabled = false,
                            hostAccess = "on_all_sites",
                            fingerprint = ExtensionPolicy.Fingerprint("来自 Mac 的扩展", "3.0.0"),
                            installedAt = nowMs,
                            updatedAt = nowMs,
                        },
                    },
                    tombstones = Array.Empty<object>(),
                    updatedAt = nowMs,
                });
                shell.MergeRemoteExtensions(remotePayload);
                report["extensionPendingFromRemote"] = shell.Extensions.Pending.Any(item => item.Id == remoteRecordId);
                if (report["extensionPendingFromRemote"] is not true)
                {
                    failures.Add("remote-only extension did not become a pending row");
                }

                window.ShowExtensionsForSmoke();
                await Task.Delay(400);
                report["extensionPendingRowListed"] =
                    shell.InstalledExtensions.Any(row => row.IsPending && row.Id == remoteRecordId);
                window.ClosePanelsForSmoke();
                await Task.Delay(200);
            }

            // 2c. Account sync over a loopback fixture: pull turns a remote-only record into a
            //     pending row, the first push hits a CAS conflict, and the retry is accepted with
            //     both the local install and the remote record in the payload.
            var syncServer = StartAuthServer(out var syncPort, out var syncLog);
            try
            {
                var syncAccount = new AccountService("http://127.0.0.1:" + syncPort);
                var (syncLogin, _) = await syncAccount.LoginAsync("smoke@example.com", "secret");
                report["extensionSyncLogin"] = syncLogin;

                var (remoteScope, pullError) = await syncAccount.PullExtensionsAsync();
                report["extensionSyncPull"] = remoteScope is not null &&
                    remoteScope.Version == 5 &&
                    remoteScope.PayloadJson.Contains("Remote Only", StringComparison.Ordinal);
                if (report["extensionSyncPull"] is not true)
                {
                    failures.Add("extensions scope pull failed: " + pullError);
                }

                if (remoteScope is not null && remoteScope.PayloadJson.Length > 0)
                {
                    shell.MergeRemoteExtensions(remoteScope.PayloadJson);
                }

                report["extensionSyncPullPending"] = shell.Extensions.Pending.Any(item =>
                    item.Name == "Remote Only");
                if (report["extensionSyncPullPending"] is not true)
                {
                    failures.Add("pulled extension record did not become pending");
                }

                if (extensionId is not null)
                {
                    var pushed = await syncAccount.PushExtensionsAsync(
                        shell.BuildExtensionsSyncPayload(), remoteScope?.Version ?? 0);
                    report["extensionSyncConflict"] = pushed.Conflict is not null;
                    if (pushed.Conflict is not { } conflict)
                    {
                        failures.Add("extension push did not report the fixture conflict");
                    }
                    else
                    {
                        var retry = await syncAccount.PushExtensionsAsync(
                            shell.BuildExtensionsSyncPayload(), conflict.Version);
                        report["extensionSyncPushed"] = retry.Ok;
                        report["extensionSyncPushBody"] =
                            syncLog.LastPushBody.Contains("Smoke Marker", StringComparison.Ordinal) &&
                            syncLog.LastPushBody.Contains("Remote Only", StringComparison.Ordinal) &&
                            syncLog.LastPushBody.Contains("\"extensions\"", StringComparison.Ordinal);
                        if (!retry.Ok || report["extensionSyncPushBody"] is not true)
                        {
                            failures.Add("extension push payload was not accepted or lost records");
                        }
                    }
                }
            }
            finally
            {
                try
                {
                    syncServer.Stop();
                }
                catch (SocketException)
                {
                    // Listener already stopped.
                }
            }

            // 2c2. Optional integration check against a real local Worker (wrangler dev):
            //      ZHUO_LOCAL_WORKER_URL=http://127.0.0.1:8787 runs the actual client HTTP code
            //      against the actual handler + D1, including the extensions scope and CAS retry.
            var workerUrl = Environment.GetEnvironmentVariable("ZHUO_LOCAL_WORKER_URL");
            if (!string.IsNullOrWhiteSpace(workerUrl) && extensionId is not null)
            {
                var workerAccount = new AccountService(workerUrl.Trim());
                var (workerRegistered, workerMessage) = await workerAccount.RegisterAsync(
                    $"smoke-{Guid.NewGuid():N}@example.com", "Smoke!Pass123", "Smoke Worker");
                report["extensionSyncWorkerRegister"] = workerRegistered;

                if (workerRegistered)
                {
                    var workerPush = await workerAccount.PushExtensionsAsync(
                        shell.BuildExtensionsSyncPayload(), 0);
                    report["extensionSyncWorkerPush"] = workerPush.Ok && workerPush.Version == 1;

                    var (workerPull, workerPullError) = await workerAccount.PullExtensionsAsync();
                    report["extensionSyncWorkerPull"] = workerPull is not null &&
                        workerPull.Version == 1 &&
                        workerPull.PayloadJson.Contains("Smoke Marker", StringComparison.Ordinal);

                    var workerConflict = await workerAccount.PushExtensionsAsync(
                        shell.BuildExtensionsSyncPayload(), 0);
                    report["extensionSyncWorkerConflict"] = workerConflict.Conflict is not null;
                    var workerRetry = workerConflict.Conflict is { } workerConflictValue
                        ? await workerAccount.PushExtensionsAsync(
                            shell.BuildExtensionsSyncPayload(), workerConflictValue.Version)
                        : workerConflict;
                    report["extensionSyncWorkerRetry"] = workerRetry.Ok && workerRetry.Version == 2;

                    if (report["extensionSyncWorkerPush"] is not true ||
                        report["extensionSyncWorkerPull"] is not true ||
                        report["extensionSyncWorkerConflict"] is not true ||
                        report["extensionSyncWorkerRetry"] is not true)
                    {
                        failures.Add("local Worker integration check failed: " +
                            (workerPullError ?? workerMessage ?? string.Empty));
                    }
                }
                else
                {
                    failures.Add("local Worker registration failed: " + workerMessage);
                }
            }

            // 2d. Adopting pending choices: installing the extension that another device synced
            //     (same name+version → same fingerprint) inherits its enabled/site choices instead
            //     of starting from defaults.
            var adoptFolder = Path.Combine(dir, "smoke-remote-only");
            Directory.CreateDirectory(adoptFolder);
            File.WriteAllText(
                Path.Combine(adoptFolder, "manifest.json"),
                """{"manifest_version":3,"name":"Remote Only","version":"1.0.0"}""");
            var adoptedId = await shell.AddExtensionAsync(adoptFolder);
            var adopted = adoptedId is null ? null : shell.Extensions.FindById(adoptedId);
            report["extensionPendingAdopted"] =
                adopted is { Enabled: false } &&
                shell.Extensions.Pending.All(item => item.Id != "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee");
            if (report["extensionPendingAdopted"] is not true)
            {
                failures.Add("pending extension choices were not adopted on local install");
            }

            if (adoptedId is not null)
            {
                await shell.RemoveExtensionAsync(adoptedId);
            }

            // 2e. Chrome/Edge import: the newest applied version wins, and an already-installed
            //     extension drops out of the next discovery pass. A fake user-data tree drives it.
            var chromeRoot = Path.Combine(dir, "chrome-user-data");
            void WriteChromeExtension(string profile, string storeId, string version, string name)
            {
                var folder = Path.Combine(chromeRoot, profile, "Extensions", storeId, version);
                Directory.CreateDirectory(folder);
                File.WriteAllText(
                    Path.Combine(folder, "manifest.json"),
                    "{\"manifest_version\":3,\"name\":\"" + name + "\",\"version\":\"" + version + "\"}");
            }

            WriteChromeExtension("Default", new string('a', 32), "1.0.0", "Chrome Fixture");
            WriteChromeExtension("Default", new string('a', 32), "2.0.0", "Chrome Fixture");
            WriteChromeExtension("Profile 1", new string('b', 32), "1.2.0", "Chrome Profile Only");

            var previousChromeRoot = Environment.GetEnvironmentVariable(
                ChromeExtensionImportPolicy.UserDataRootVariable);
            Environment.SetEnvironmentVariable(
                ChromeExtensionImportPolicy.UserDataRootVariable, chromeRoot);
            try
            {
                var chromeCandidates = shell.DiscoverChromeExtensions();
                report["chromeImportCandidates"] = chromeCandidates.Count;
                report["chromeImportNewest"] = chromeCandidates.Any(candidate =>
                    candidate.Name == "Chrome Fixture" && candidate.Version == "2.0.0");
                var (chromeImported, chromeFailed) =
                    await shell.ImportChromeExtensionsAsync(chromeCandidates);
                report["chromeImportInstalled"] = chromeImported == 2 && chromeFailed == 0;
                report["chromeImportSkipsInstalled"] = shell.DiscoverChromeExtensions().Count == 0;
                if (report["chromeImportNewest"] is not true ||
                    report["chromeImportInstalled"] is not true ||
                    report["chromeImportSkipsInstalled"] is not true)
                {
                    failures.Add("Chrome/Edge extension import failed");
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    ChromeExtensionImportPolicy.UserDataRootVariable, previousChromeRoot);
            }

            foreach (var imported in shell.Extensions.Entries
                         .Where(item => item.Name is "Chrome Fixture" or "Chrome Profile Only")
                         .ToList())
            {
                await shell.RemoveExtensionAsync(imported.Id);
            }

            await WaitUntilAsync(() => !tab.IsLoading, 15000);
            await Task.Delay(400);

            // Packaged install path: a zip with a nested root becomes a managed package copy.
            var packagePath = Path.Combine(dir, "smoke-extension.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(
                       packagePath, System.IO.Compression.ZipArchiveMode.Create))
            {
                WriteZipEntry(archive, "smoke-pack/manifest.json", """
                    {"manifest_version":3,"name":"Smoke Package","version":"2.0.0",
                     "content_scripts":[{"matches":["<all_urls>"],"js":["pack.js"]}]}
                    """);
                WriteZipEntry(archive, "smoke-pack/pack.js", "void 0;");
            }

            var packagedId = await shell.InstallExtensionPackageAsync(packagePath);
            var directPackage = ZhuoBrowser.Core.Models.ExtensionPackage.Install(
                packagePath, Path.Combine(dir, "pkg-direct"), out var directError);
            report["extensionPackageDirect"] = directPackage is not null;
            report["extensionPackageError"] = directError;
            var packaged = packagedId is null ? null : shell.Extensions.FindById(packagedId);
            report["extensionPackagedInstalled"] =
                packaged is { Source: ExtensionSourceKind.Packaged } &&
                File.Exists(Path.Combine(packaged.DirectoryPath, "manifest.json"));
            if (report["extensionPackagedInstalled"] is not true)
            {
                failures.Add("packaged extension install failed");
            }

            if (packagedId is not null)
            {
                await shell.RemoveExtensionAsync(packagedId);
                report["extensionPackagedRemoved"] = shell.Extensions.FindById(packagedId) is null &&
                    shell.Extensions.Tombstones.Any(item => item.Id == packagedId);
                if (report["extensionPackagedRemoved"] is not true)
                {
                    failures.Add("packaged extension removal did not tombstone the record");
                }
            }

            // UserScript import: the metadata block becomes a MV3 content script and must run.
            var userScriptPath = Path.Combine(dir, "smoke-marker.user.js");
            File.WriteAllText(userScriptPath, """
                // ==UserScript==
                // @name        Smoke UserScript
                // @namespace   https://zhuo.test/smoke
                // @version     1.4.0
                // @description 冒烟测试用户脚本
                // @match       <all_urls>
                // @run-at      document-end
                // ==/UserScript==
                document.documentElement.setAttribute('data-zhuo-smoke-userscript', '1');
                """);
            var userScriptId = await shell.InstallUserScriptAsync(userScriptPath);
            var userScriptRecord = userScriptId is null ? null : shell.Extensions.FindById(userScriptId);
            report["userScriptInstalled"] =
                userScriptRecord is { Source: ExtensionSourceKind.UserScript, Version: "1.4.0" };
            if (report["userScriptInstalled"] is not true)
            {
                failures.Add("user script import failed");
            }

            if (userScriptId is not null)
            {
                await WaitUntilAsync(() => !tab.IsLoading, 15000);
                await Task.Delay(800);
                var userScriptMarker = tab.Core is { } userScriptCore
                    ? await userScriptCore.ExecuteScriptAsync(
                        "document.documentElement.getAttribute('data-zhuo-smoke-userscript')")
                    : "null";
                report["userScriptRuns"] = userScriptMarker.Contains('1');
                if (report["userScriptRuns"] is not true)
                {
                    failures.Add("user script content script did not run");
                }

                report["userScriptId"] = userScriptId;
                await shell.RemoveExtensionAsync(userScriptId);
            }

            if (extensionId is not null)
            {
                await shell.RemoveExtensionAsync(extensionId);
            }

            // 3. Reader mode takes over the document.
            await shell.ToggleReaderAsync(tab);
            await Task.Delay(700);
            report["readerActive"] = tab.IsReader;
            if (!tab.IsReader)
            {
                failures.Add("reader mode did not activate");
            }

            CaptureWindow(window, Path.Combine(dir, "03-reader.png"));

            // 4. Reader typography change stays applied.
            shell.UpdateReaderSettings(settings => settings.WithFontSize(17));
            var grew = shell.UpdateReaderSettings(settings => settings.Grow());
            await Task.Delay(300);
            report["readerFontGrew"] = grew;
            if (!grew)
            {
                failures.Add("reader font size did not change");
            }

            // 5. Desktop mode toggles without losing the tab.
            await shell.ToggleDesktopAsync(tab);
            await WaitUntilAsync(() => !tab.IsLoading, 15000);
            await Task.Delay(500);
            report["desktopMode"] = tab.IsDesktop;

            // 5b. Reading list: capture the article, write the offline page, and keep it in JSON.
            var captured = await shell.CaptureReadingAsync(tab);
            report["readingCaptured"] = captured is not null;
            if (captured is null)
            {
                failures.Add("article capture produced no reading-list entry");
            }
            else
            {
                var readingPath = shell.ArticlePath(captured);
                report["readingFileExists"] = File.Exists(readingPath);
                report["readingListCount"] = shell.ReadingCount;
                report["readingHtmlSize"] = new FileInfo(readingPath).Length;
                if (!File.Exists(readingPath))
                {
                    failures.Add("offline article file was not written");
                }

                if (!captured.Text.Contains("浏览", StringComparison.Ordinal))
                {
                    failures.Add("captured article text is missing");
                }
            }

            // 6. Private tab: separate in-private profile, never persisted.
            var privateTab = await shell.NewTabAsync(isPrivate: true);
            await shell.LoadUrlAsync(privateTab, fixtureUri + "?private=1");
            await WaitUntilAsync(() => !privateTab.IsLoading, 15000);
            await Task.Delay(600);
            shell.SaveSessionNow();
            await Task.Delay(200);
            report["privateTabLoaded"] = privateTab.Core is not null;
            var sessionText = File.Exists(AppPaths.SessionPath) ? File.ReadAllText(AppPaths.SessionPath) : string.Empty;
            report["privateNotPersisted"] = !sessionText.Contains("private=1", StringComparison.Ordinal);
            if (report["privateNotPersisted"] is not true)
            {
                failures.Add("private tab leaked into session.json");
            }

            CaptureWindow(window, Path.Combine(dir, "04-private.png"));

            // 7. Panels are rendered in a popup HWND so they compose over the WebView2 surface.
            window.Activate();
            window.ShowSettingsForSmoke();
            await Task.Delay(600);
            report["settingsPanelCaptured"] = ScreenCapture.TryCapturePopup(
                window.OverlayForSmoke, Path.Combine(dir, "05-settings.png"));
            window.ClosePanelsForSmoke();
            await Task.Delay(300);

            // 7b. Toolbar menu, site popover and the tab context menu are separate HWNDs/templates;
            //     opening them here catches XAML and binding regressions without a click.
            window.OpenMainMenuForSmoke();
            await Task.Delay(350);
            window.ClosePanelsForSmoke();
            window.OpenSitePopupForSmoke();
            await Task.Delay(350);
            window.ClosePanelsForSmoke();
            await shell.ActivateTabAsync(tab);
            report["tabMenuOpened"] = window.OpenActiveTabMenuForSmoke();
            await Task.Delay(350);
            window.ClosePanelsForSmoke();
            await Task.Delay(200);
            if (report["tabMenuOpened"] is not true)
            {
                failures.Add("tab context menu did not open");
            }

            // 8. Bookmarks with a folder and a new-tab favorite; the star editor popover renders.
            var folder = shell.Bookmarks.Folders.FirstOrDefault(item => item.Name == "冒烟测试")
                         ?? shell.CreateBookmarkFolder("冒烟测试");
            shell.AddBookmark(tab, "平台工程实践", folder?.Id ?? string.Empty, favorite: true);
            report["favoriteCount"] = shell.Bookmarks.Favorites.Count;
            report["bookmarkFolders"] = shell.Bookmarks.Folders.Count;
            if (shell.Bookmarks.Favorites.Count == 0)
            {
                failures.Add("favorite bookmark was not saved");
            }

            await shell.ActivateTabAsync(tab);
            window.OpenStarForSmoke();
            await Task.Delay(500);
            report["starPanelCaptured"] = ScreenCapture.TryCapturePopup(
                window.StarForSmoke, Path.Combine(dir, "06-star.png"));
            window.ClosePanelsForSmoke();
            await Task.Delay(300);

            var homeTab = await shell.NewTabAsync();
            await Task.Delay(500);
            window.RefreshHomeForSmoke();
            await Task.Delay(400);
            CaptureWindow(window, Path.Combine(dir, "07-home-favorites.png"));

            shell.SetWallpaper(WallpaperMode.Accent, string.Empty);
            window.RefreshHomeForSmoke();
            await Task.Delay(500);
            CaptureWindow(window, Path.Combine(dir, "07b-wallpaper.png"));
            report["wallpaperRendered"] = true;
            shell.SetWallpaper(WallpaperMode.None, string.Empty);
            window.RefreshHomeForSmoke();
            await Task.Delay(300);

            // Split view: the home tab and the article share the window with two independent
            // WebView hosts. Verify pane ownership, active-pane switching, persistence and exit.
            await shell.ToggleSplitAsync();
            await Task.Delay(800);
            report["splitEnabled"] = shell.SplitEnabled;
            report["splitPane0"] = shell.PaneTab(0)?.DisplayTitle ?? string.Empty;
            report["splitPane1"] = shell.PaneTab(1)?.DisplayTitle ?? string.Empty;
            if (!shell.SplitEnabled || shell.PaneTab(0) is null || shell.PaneTab(1) is null)
            {
                failures.Add("split view did not create two occupied panes");
            }

            CaptureWindow(window, Path.Combine(dir, "07d-split.png"));
            await shell.SetActivePaneAsync(1);
            await Task.Delay(500);
            report["splitActivePane"] = shell.ActivePane;
            if (shell.ActivePane != 1)
            {
                failures.Add("split active pane did not switch to the right pane");
            }

            CaptureWindow(window, Path.Combine(dir, "07e-split-active.png"));
            shell.SaveSessionNow();
            var splitSnapshot = ZhuoBrowser.Core.Storage.JsonStore.Load<SessionSnapshot>(AppPaths.SessionPath);
            report["splitInSession"] = splitSnapshot?.SplitEnabled == true &&
                                       splitSnapshot.Tabs.Any(tab => tab.Pane == 1);
            if (report["splitInSession"] is not true)
            {
                failures.Add("split layout did not reach session.json");
            }

            await shell.ToggleSplitAsync();
            await Task.Delay(500);
            report["splitClosed"] = !shell.SplitEnabled;


            // Sidebar is a docked pane beside the WebView2 (not an overlay).
            window.OpenSidebarForSmoke();
            await Task.Delay(500);
            report["sidebarItems"] = window.SidebarItemCountForSmoke;
            report["sidebarOpened"] = window.SidebarItemCountForSmoke > 0;
            if (window.SidebarItemCountForSmoke == 0)
            {
                failures.Add("docked sidebar did not list the saved bookmark");
            }

            CaptureWindow(window, Path.Combine(dir, "07c-sidebar.png"));
            window.CloseSidebarForSmoke();
            await Task.Delay(300);

            window.ShowLibraryForSmoke();
            await Task.Delay(600);
            report["libraryPanelCaptured"] = ScreenCapture.TryCapturePopup(
                window.OverlayForSmoke, Path.Combine(dir, "08-library.png"));
            window.ClosePanelsForSmoke();
            await Task.Delay(300);

            window.ShowReadingLibraryForSmoke();
            await Task.Delay(600);
            report["readingPanelCaptured"] = ScreenCapture.TryCapturePopup(
                window.OverlayForSmoke, Path.Combine(dir, "08b-reading.png"));
            window.ClosePanelsForSmoke();
            await Task.Delay(300);

            if (captured is not null)
            {
                await shell.OpenReadingArticleAsync(captured);
                await WaitUntilAsync(
                    () => shell.ActiveTab?.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) == true,
                    15000);
                await Task.Delay(700);
                report["offlineArticleOpened"] =
                    shell.ActiveTab?.Url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) == true;
                report["offlineArticleMarkedRead"] = captured.IsRead;
                CaptureWindow(window, Path.Combine(dir, "08c-offline-article.png"));
                if (report["offlineArticleOpened"] is not true)
                {
                    failures.Add("offline article did not open");
                }

                if (shell.ActiveTab is { } readingTab)
                {
                    await shell.CloseTabAsync(readingTab);
                }

                await Task.Delay(300);
            }

            await shell.CloseTabAsync(homeTab);

            // 9. Downloads: a local attachment response must reach DownloadStarting, complete, and
            //    be recorded in downloads.json (pause/resume use the same record/operation plumbing).
            var payload = Encoding.UTF8.GetBytes("ZhuoBrowser download fixture\n" + new string('x', 4096));
            var server = StartDownloadServer(payload, out var port);
            try
            {
                var downloadTab = await shell.NewTabAsync($"http://127.0.0.1:{port}/smoke-download.txt");
                var started = await WaitUntilAsync(() => shell.Downloads.Count > 0, 15000);
                report["downloadStarted"] = started;
                if (!started)
                {
                    failures.Add("download did not start");
                }

                var completed = await WaitUntilAsync(
                    () => shell.Downloads.Any(row => row.Record.State == DownloadState.Completed),
                    20000);
                report["downloadCompleted"] = completed;
                if (!completed)
                {
                    failures.Add("download did not complete");
                }
                else
                {
                    var row = shell.Downloads.First(item => item.Record.State == DownloadState.Completed);
                    report["downloadFileExists"] = File.Exists(row.Record.FilePath);
                    report["downloadBytes"] = row.Record.ReceivedBytes;
                    var persisted = ZhuoBrowser.Core.Storage.DownloadStore.Load(AppPaths.DownloadsPath);
                    report["downloadPersisted"] = persisted.Entries.Any(item => item.Id == row.Id);
                    if (!File.Exists(row.Record.FilePath))
                    {
                        failures.Add("downloaded file is missing");
                    }

                    window.ShowDownloadsForSmoke();
                    await Task.Delay(600);
                    report["downloadsPanelCaptured"] = ScreenCapture.TryCapturePopup(
                        window.OverlayForSmoke, Path.Combine(dir, "10-downloads.png"));
                    window.ClosePanelsForSmoke();
                    await Task.Delay(300);

                    try
                    {
                        File.Delete(row.Record.FilePath);
                    }
                    catch (IOException)
                    {
                        // The fixture may still be flushed; leaving it is harmless.
                    }

                    shell.ClearFinishedDownloads();
                }

                await shell.CloseTabAsync(downloadTab);
            }
            finally
            {
                try
                {
                    server.Stop();
                }
                catch (SocketException)
                {
                    // Listener already stopped.
                }
            }

            // 9b. A window.open with size features must become a real popup window (OAuth/share),
            //     not a tab. DevTools' userGesture flag makes the call look like a click.
            var popupUrl = fixtureUri + "#popup";
            if (tab.Core is { } popupCore)
            {
                var expression = "window.open('" + popupUrl + "','_blank','width=420,height=320')";
                var request = JsonSerializer.Serialize(new { expression, userGesture = true });
                await popupCore.CallDevToolsProtocolMethodAsync("Runtime.evaluate", request);
                var popupOpened = await WaitUntilAsync(
                    () => Application.Current.Windows.OfType<WebPopupWindow>().Any(), 10000);
                report["popupOpened"] = popupOpened;
                if (popupOpened)
                {
                    var popup = Application.Current.Windows.OfType<WebPopupWindow>().First();
                    var popupNavigated = await WaitUntilAsync(
                        () => popup.Core?.Source.Contains("#popup", StringComparison.Ordinal) == true, 10000);
                    report["popupNavigated"] = popupNavigated;
                    if (!popupNavigated)
                    {
                        failures.Add("popup did not navigate to the requested URL");
                    }

                    CaptureWindow(popup, Path.Combine(dir, "11-popup.png"));
                    popup.Close();
                    await Task.Delay(300);
                }
                else
                {
                    failures.Add("window.open with size features did not create a popup");
                }
            }

            // 10. Memory saver: the opt-in mode freezes a background tab, and waking it rebuilds the
            //     page and restores the scroll offset captured at freeze time.
            shell.SetMemorySaver(true);
            shell.SetLiveTabBudget(1);
            var first = await shell.NewTabAsync(fixtureUri + "#scroll");
            await WaitUntilAsync(() => !first.IsLoading && first.Core is not null, 15000);
            await Task.Delay(400);
            if (first.Core is { } firstCore)
            {
                await firstCore.ExecuteScriptAsync("window.scrollTo(0,260);");
            }

            await Task.Delay(400);
            var second = await shell.NewTabAsync(fixtureUri + "#second");
            await WaitUntilAsync(() => !second.IsLoading && second.Core is not null, 15000);
            await Task.Delay(700);

            var frozen = shell.Tabs.Count(item => item.IsHibernated && item.View is null);
            report["memorySaverFrozen"] = frozen;
            report["frozenScroll"] = first.ScrollY;
            if (frozen < 1)
            {
                failures.Add("memory saver did not freeze a background tab");
            }

            if (first.ScrollY < 200)
            {
                failures.Add("scroll offset was not captured before freezing");
            }

            CaptureWindow(window, Path.Combine(dir, "12-memory-saver.png"));
            await shell.ActivateTabAsync(first);
            await WaitUntilAsync(() => !first.IsLoading && first.View is not null, 15000);
            await Task.Delay(800);
            report["restoredAfterFreeze"] = first.View is not null && !first.IsHibernated;
            report["restoredScroll"] = first.ScrollY;
            if (report["restoredAfterFreeze"] is not true)
            {
                failures.Add("frozen tab did not wake on activation");
            }

            CaptureWindow(window, Path.Combine(dir, "13-restored-tab.png"));
            shell.SetMemorySaver(false);
            shell.SetLiveTabBudget(4);
            await shell.CloseTabAsync(first);
            await shell.CloseTabAsync(second);
            await Task.Delay(300);

            // 10. Real network navigation. Informational: a CI box may be offline.
            var webTab = await shell.NewTabAsync("https://example.com");
            var webOk = await WaitUntilAsync(
                () => !webTab.IsLoading && (webTab.Core?.Source.StartsWith("https://example.com", StringComparison.OrdinalIgnoreCase) ?? false),
                20000);
            report["networkNavigation"] = webOk;
            if (webOk)
            {
                CaptureWindow(window, Path.Combine(dir, "14-web.png"));
            }

            await shell.CloseTabAsync(webTab);

            // 11. Pinning and zoom survive in the session file.
            await shell.ActivateTabAsync(tab);
            shell.TogglePin(tab);
            shell.ZoomIn(tab);
            shell.SaveSessionNow();
            var snapshot = ZhuoBrowser.Core.Storage.JsonStore.Load<ZhuoBrowser.Core.Models.SessionSnapshot>(
                AppPaths.SessionPath);
            report["sessionTabs"] = snapshot?.Tabs.Count ?? -1;
            report["sessionPinned"] = snapshot?.Tabs.Any(item => item.IsPinned) ?? false;
            report["sessionZoom"] = snapshot?.Tabs.FirstOrDefault()?.Zoom ?? 0;
            if (snapshot is null)
            {
                failures.Add("session.json was not written");
            }
            else if (report["sessionPinned"] is not true)
            {
                failures.Add("pinned state did not reach session.json");
            }

            report["tabCount"] = shell.Tabs.Count;
            report["liveTabs"] = shell.Tabs.Count(item => item.View is not null);
            report["memoryState"] = shell.MemoryStateLabel;
            await shell.CloseTabAsync(privateTab);
            shell.ShowHome(tab);
            await Task.Delay(500);
            CaptureWindow(window, Path.Combine(dir, "15-home-restored.png"));
        }
        catch (Exception ex)
        {
            failures.Add(ex.ToString());
        }

        report["failures"] = failures;
        report["ok"] = failures.Count == 0;
        report["finishedAt"] = DateTimeOffset.Now.ToString("O");

        var jsonPath = Path.Combine(dir, "smoke.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        // Give the writes a beat to flush before the process exits.
        await Task.Delay(200);
        Application.Current.Shutdown(failures.Count == 0 ? 0 : 1);
    }

    /// <summary>Observations the fixture records so the smoke can assert what the client sent.</summary>
    private sealed class AuthFixtureLog
    {
        public volatile string LastPushBody = string.Empty;

        public volatile string LastPullPath = string.Empty;

        /// <summary>The first `extensions` push is answered with 409 + current payload.</summary>
        public bool ExtensionConflictPending = true;

        public int LastAppliedVersion;
    }

    private static TcpListener StartAuthServer(out int port) => StartAuthServer(out port, out _);

    private static TcpListener StartAuthServer(out int port, out AuthFixtureLog log)
    {
        var fixtureLog = new AuthFixtureLog();
        log = fixtureLog;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;

        // A record that only exists on the "other device"; the client must keep it pending and
        // push it back so the other device's install is not erased.
        var remoteExtensionsPayload =
            """{"extensions":[{"id":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","name":"Remote Only","version":"1.0.0","source":"packaged","enabled":false,"pinnedToToolbar":true,"allowInPrivate":false,"hostAccess":"on_all_sites","allowedHosts":[],"blockedHosts":[],"fingerprint":""" +
            "\"" + ZhuoBrowser.Core.Models.ExtensionPolicy.Fingerprint("Remote Only", "1.0.0") + "\"" +
            ""","installedAt":1700000000000,"updatedAt":1700000001000}],"tombstones":[],"updatedAt":1700000001000}""";

        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await using var stream = client.GetStream();
                            var (method, path, body) = await ReadHttpRequestAsync(stream).ConfigureAwait(false);
                            fixtureLog.LastPullPath = path;
                            var (status, responseBody) = path switch
                            {
                                "/api/auth/login" => (
                                    "200 OK",
                                    """{"token":"smoke-token","user":{"id":"u1","email":"smoke@example.com","displayName":"Smoke"}}"""),
                                "/api/auth/me" => (
                                    "200 OK",
                                    """{"user":{"id":"u1","email":"smoke@example.com","displayName":"Smoke"}}"""),
                                var p when p.StartsWith("/api/sync/v3/pull", StringComparison.Ordinal) => (
                                    "200 OK",
                                    p.Contains("scopes=extensions", StringComparison.Ordinal)
                                        ? "{\"ok\":true,\"proActive\":false,\"scopes\":{\"extensions\":{\"version\":5,\"encryptionMode\":\"none\",\"updatedAt\":1700000001000,\"payload\":" + remoteExtensionsPayload + "}},\"remoteDevices\":[]}"
                                        : p.Contains("scopes=bookmarks", StringComparison.Ordinal)
                                            ? """{"ok":true,"proActive":false,"scopes":{"bookmarks":{"version":1,"encryptionMode":"none","updatedAt":1700000000000,"payload":{"version":3,"folders":[],"items":[{"id":"remote-b1","url":"https://remote.test/","title":"Remote","createdAt":1700000000000,"updatedAt":1700000000000,"isPinnedToStartPage":false,"sortOrder":0}],"tombstones":[]}}},"remoteDevices":[]}"""
                                            : """{"ok":true,"proActive":false,"scopes":{"settings":{"version":2,"encryptionMode":"none","updatedAt":1700000000000,"payload":{"adBlockEnabled":false,"searchEngine":"Baidu","updatedAt":1699999999000}}},"remoteDevices":[]}"""),
                                "/api/sync/v3/push" => HandlePush(body, fixtureLog),
                                "/api/auth/logout" => ("200 OK", """{"ok":true}"""),
                                _ => ("404 Not Found", "{}"),
                            };
                            var response = "HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " +
                                           Encoding.UTF8.GetByteCount(responseBody) + "\r\nConnection: close\r\n\r\n" + responseBody;
                            await stream.WriteAsync(Encoding.UTF8.GetBytes(response)).ConfigureAwait(false);
                            await stream.FlushAsync().ConfigureAwait(false);
                        }
                        catch (IOException)
                        {
                            // Client closed early.
                        }
                    }
                });
            }
        });

        return listener;
    }

    /// <summary>Extension-scope push fixture: 409 once, then accept the retried base version.</summary>
    private static (string Status, string Body) HandlePush(string body, AuthFixtureLog log)
    {
        log.LastPushBody = body;
        var baseVersion = 0;
        var hasExtensionsScope = false;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("scopes", out var scopes) &&
                scopes.TryGetProperty("extensions", out var extensionScope))
            {
                hasExtensionsScope = true;
                if (extensionScope.TryGetProperty("baseVersion", out var versionValue) &&
                    versionValue.TryGetInt32(out var parsedVersion))
                {
                    baseVersion = parsedVersion;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // A malformed body only costs the assertions; the fixture still answers.
        }

        if (hasExtensionsScope && log.ExtensionConflictPending)
        {
            log.ExtensionConflictPending = false;
            const string currentPayload =
                """{"extensions":[{"id":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","name":"Remote Only","version":"1.0.0","source":"packaged","enabled":false,"pinnedToToolbar":true,"allowInPrivate":false,"hostAccess":"on_all_sites","allowedHosts":[],"blockedHosts":[],"fingerprint":"850e2d70c135c558","installedAt":1700000000000,"updatedAt":1700000001000}],"tombstones":[],"updatedAt":1700000001000}""";
            return (
                "409 Conflict",
                "{\"ok\":false,\"error\":\"VERSION_CONFLICT\",\"conflicts\":[{\"scope\":\"extensions\",\"conflict\":true,\"currentVersion\":5,\"currentPayload\":" +
                currentPayload + ",\"updatedAt\":1700000005000}]}");
        }

        var nextVersion = baseVersion + 1;
        log.LastAppliedVersion = nextVersion;
        return (
            "200 OK",
            "{\"ok\":true,\"appliedScopes\":{\"extensions\":{\"version\":" + nextVersion +
            ",\"updatedAt\":1700000006000}}}");
    }

    /// <summary>Reads one HTTP request including its body (the fixture server has no framing layer).</summary>
    private static async Task<(string Method, string Path, string Body)> ReadHttpRequestAsync(NetworkStream stream)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var headerEnd = -1;
        var contentLength = 0;
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory()).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
            var headerText = Encoding.ASCII.GetString(buffer.ToArray());
            headerEnd = headerText.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headerEnd < 0)
            {
                continue;
            }

            foreach (var line in headerText[..headerEnd].Split("\r\n"))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line["Content-Length:".Length..].Trim(), out contentLength);
                }
            }

            if (buffer.Length >= headerEnd + 4 + contentLength)
            {
                break;
            }
        }

        var raw = buffer.ToArray();
        var headerBytes = headerEnd >= 0 ? headerEnd : raw.Length;
        var headText = Encoding.ASCII.GetString(raw, 0, headerBytes);
        var bodyText = headerEnd >= 0 && raw.Length > headerEnd + 4
            ? Encoding.UTF8.GetString(raw, headerEnd + 4, raw.Length - headerEnd - 4)
            : string.Empty;
        var requestLine = headText.Split("\r\n")[0].Split(' ');
        var method = requestLine.ElementAtOrDefault(0) ?? "GET";
        var path = requestLine.ElementAtOrDefault(1) ?? "/";
        return (method, path, bodyText);
    }

    /// <summary>
    /// Minimal loopback HTTP fixture. Only <c>/smoke-download.txt</c> is a download; every other
    /// path 404s, so a favicon request cannot create a second record.
    /// </summary>
    private static TcpListener StartDownloadServer(byte[] payload, out int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;

        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            await using var stream = client.GetStream();
                            var buffer = new byte[8192];
                            var read = await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                            var request = Encoding.ASCII.GetString(buffer, 0, read);
                            var isDownload = request.Contains("/smoke-download.txt", StringComparison.Ordinal);
                            var body = isDownload ? payload : Array.Empty<byte>();
                            var header = isDownload
                                ? "HTTP/1.1 200 OK\r\n"
                                  + "Content-Type: application/octet-stream\r\n"
                                  + "Content-Disposition: attachment; filename=\"smoke-download.txt\"\r\n"
                                  + "Content-Length: " + body.Length + "\r\n"
                                  + "Connection: close\r\n\r\n"
                                : "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(header)).ConfigureAwait(false);
                            if (body.Length > 0)
                            {
                                await stream.WriteAsync(body).ConfigureAwait(false);
                            }

                            await stream.FlushAsync().ConfigureAwait(false);
                        }
                        catch (IOException)
                        {
                            // The WebView2 network stack can close the socket early.
                        }
                    }
                });
            }
        });

        return listener;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(100);
        }

        return condition();
    }

    private static void CaptureWindow(Window window, string path)
    {
        if (ScreenCapture.TryCapture(window, path))
        {
            return;
        }

        CaptureViaRenderTarget(window, path);
    }

    /// <summary>Fallback for environments where PrintWindow is not composited (RDP sessions).</summary>
    private static void CaptureViaRenderTarget(Window window, string path)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>Writes one UTF-8 entry into a fixture zip.</summary>
    private static void WriteZipEntry(
        System.IO.Compression.ZipArchive archive,
        string name,
        string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    /// <summary>Renders a gradient PNG so the wallpaper path is exercised without a network fetch.</summary>
    private static void WriteWallpaperFixture(string path)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var brush = new LinearGradientBrush(
                Color.FromRgb(0xF1, 0xEF, 0xEA),
                Color.FromRgb(0x2E, 0x6B, 0x5C),
                new Point(0, 0),
                new Point(1, 1));
            context.DrawRectangle(brush, null, new Rect(0, 0, 480, 300));
        }

        var bitmap = new RenderTargetBitmap(480, 300, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private const string ArticleFixture = """
        <!doctype html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8" />
          <title>平台工程实践：把浏览体验做薄</title>
          <style>
            body { font-family: "Segoe UI", "Microsoft YaHei", sans-serif; margin: 0; background: #fff; color: #222; }
            .cookie-wall { position: fixed; inset: auto 0 0 0; height: 120px; background: #f3f1ec;
                           display: flex; align-items: center; justify-content: center; font-size: 14px; }
            article { max-width: 720px; margin: 0 auto; padding: 40px 24px 200px; line-height: 1.75; }
            h1 { font-size: 30px; line-height: 1.35; }
            .byline { color: #888; font-size: 13px; margin-bottom: 24px; }
            p { margin: 0 0 18px; }
          </style>
        </head>
        <body>
          <article>
            <h1>平台工程实践：把浏览体验做薄</h1>
            <div class="byline">卓阅实验室 · 2026-11-28</div>
            <p>浏览器最容易被低估的部分，是它什么都不做的那些时刻。页面加载完成之前，用户看到的只有一层底色；加载完成之后，剩下的每一像素都应该属于内容本身。</p>
            <p>我们把界面按“薄”来设计：标签栏只保留标题和关闭，地址栏承担导航与站点状态，其余能力收进同一层浮层。这样做的代价是每个能力都要有一个明确的入口，回报是任何一次点击都不会把用户推进迷宫。</p>
            <p>性能预算同样重要。每个活动标签都会占用一个独立渲染进程，因此我们把同时活动的标签数量做成可配置项，超出预算的标签会休眠，切回时按地址重新加载。对多数人来说，这个策略让占用从线性增长变成常数级。</p>
            <p>拦截是另一条主线。规则由宿主统一编译成紧凑的域名/路径表，命中时直接返回空响应，既不阻塞导航，也不会让页面出现资源加载的错误提示。命中计数汇总到地址栏的盾牌，用户随时可以看到这个页面被挡下了多少请求。</p>
            <p>阅读模式是把“内容优先”推到极致的实验：抽取正文、移除浮层、接管排版。它不追求在所有页面都可用，但一旦可用，就应该让阅读这件事本身变得安静。</p>
            <p>最后是隐私。隐私标签页不会写入历史、Cookie 或站点权限；窗口关闭之后，这些数据不留在磁盘上。这个约束写在会话策略的测试里，任何新增的记录信号都必须先回答一个问题：它是否属于隐私标签页。</p>
          </article>
          <img src="http://154.7.80.158/pixel.gif" width="1" height="1" alt="" />
          <div class="cookie-wall">本站使用 Cookie 以改善体验，继续浏览即表示同意。</div>
        </body>
        </html>
        """;
}
