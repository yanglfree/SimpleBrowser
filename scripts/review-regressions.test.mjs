import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';

const read = path => readFileSync(new URL(`../${path}`, import.meta.url), 'utf8');
const pageSource = read('ohos/entry/src/main/ets/pages/Index.ets');
const repositorySource = read('ohos/entry/src/main/ets/repositories/BrowserRepository.ets');
const viewModelSource = read('ohos/entry/src/main/ets/viewmodels/BrowserViewModel.ets');
const cloneSettings = value => ({ ...value });
const Logger = { warn() {}, error() {}, info() {} };
function between(source, start, end) {
  const from = source.indexOf(start);
  const to = source.indexOf(end, from);
  assert.ok(from >= 0 && to > from, `${start} -> ${end}`);
  return source.slice(from, to);
}
function evaluate(source, context = {}) {
  return runInNewContext(stripTypeScriptTypes(source), { Logger, cloneSettings, ...context });
}
const styleSource = read('ohos/entry/src/main/ets/models/SystemBarStyle.ets')
  .replace(/^import .*;\n/gm, '').replace(/export /g, '');
const readerSource = between(read('ohos/entry/src/main/ets/models/BrowserModels.ets'),
  'export function getReaderTheme', 'export enum');
const getReaderTheme = evaluate(`${readerSource.replace(/export /g, '')}\ngetReaderTheme;`, {
  ReaderPaper: { White: 0, Sepia: 1, Night: 2 }
});
const styles = evaluate(`${styleSource}\n({ resolveSystemBarStyle, resolveStatusBarBackdropHeight, HOME_STATUS_SCRIM, STATUS_SCRIM_FADE_HEIGHT });`, { getReaderTheme });
function luminance(rgb) {
  const linear = rgb.map(value => value / 255).map(v => v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
  return linear[0] * 0.2126 + linear[1] * 0.7152 + linear[2] * 0.0722;
}
const rgb = hex => hex.match(/[a-f0-9]{2}/gi).map(value => parseInt(value, 16));
function contrast(a, b) {
  const values = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (values[0] + 0.05) / (values[1] + 0.05);
}

test('status backdrop meets contrast on white wallpaper, light/dark pages and reader sheets', () => {
  const alpha = parseInt(styles.HOME_STATUS_SCRIM.slice(1, 3), 16) / 255;
  assert.ok(contrast([255, 255, 255], [255, 255, 255].map(v => v * (1 - alpha))) >= 3);
  for (const dark of [true, false]) {
    for (const overlay of [true, false]) {
      for (const paper of [0, 1, 2]) {
        const style = styles.resolveSystemBarStyle(dark, false, true, paper, overlay);
        assert.ok(contrast(rgb(style.background), rgb(style.content)) >= 3);
        if (overlay) assert.equal(style.background, dark ? '#131311' : '#FAF9F7');
      }
    }
  }
});

test('status bar backdrop stays pinned to the top, bounds its height and never intercepts hit testing', () => {
  assert.equal(styles.resolveStatusBarBackdropHeight(0, true), 0);
  assert.equal(styles.resolveStatusBarBackdropHeight(36, false), 36);
  assert.equal(styles.resolveStatusBarBackdropHeight(36, true), 36 + styles.STATUS_SCRIM_FADE_HEIGHT);

  const backdropSource = read('ohos/entry/src/main/ets/components/StatusBarBackdrop.ets');
  assert.match(backdropSource, /\.position\(\{\s*x:\s*0,\s*y:\s*0\s*\}\)/);
  assert.match(backdropSource, /\.hitTestBehavior\(HitTestMode\.None\)/);

  const indexBackdropBlock = between(pageSource, 'if (!this.isFullscreen && this.topInset > 0) {', '\n    }\n    .width(\'100%\')');
  assert.match(indexBackdropBlock, /\.position\(\{\s*x:\s*0,\s*y:\s*0\s*\}\)/);
  assert.match(indexBackdropBlock, /\.hitTestBehavior\(HitTestMode\.None\)/);
  assert.doesNotMatch(indexBackdropBlock, /\.align\(Alignment\.Top\)/);
});

test('settings refresh preserves modal bar styling and skips repeated native calls', () => {
  const calls = [];
  const Page = evaluate(`class Page {
    ${between(pageSource, '  private onSheetChanged()', '  private decodeTransferredTab()')}
  }\nPage;`, {
    resolveSystemBarStyle: styles.resolveSystemBarStyle,
    ThemeService: { isDark: () => false, applySurface: async (_, style) => calls.push(style) },
    Overlay: { None: 0 }
  });
  const page = new Page();
  Object.assign(page, {
    appContext: () => ({}), isActiveHome: () => true, isActiveReader: () => false, usesWideChrome: () => false,
    settings: { startPageBackgroundEnabled: true }, sheet: 0,
    jsPromptResult: null, cancelHttpAuth: () => {}
  });
  page.refreshSystemBarStyle();
  assert.equal(calls.at(-1).wallpaper, true);
  page.sheet = 1;
  page.onSheetChanged();
  assert.equal(calls.at(-1).content, '#1A1A18');
  page.settings.quickSitesEnabled = false;
  page.refreshSystemBarStyle();
  assert.equal(calls.length, 2);
  page.sheet = 0;
  page.onSheetChanged();
  assert.equal(calls.at(-1).wallpaper, true);
  page.usesWideChrome = () => true;
  page.refreshSystemBarStyle();
  assert.equal(calls.at(-1).wallpaper, false);
});

test('native window resolution cannot apply a stale style after a newer request', async () => {
  let oldResolve;
  let count = 0;
  const calls = [];
  const mainWindow = {
    getWindowProperties: () => ({ isLayoutFullScreen: true }),
    setWindowLayoutFullScreen: async () => { assert.fail('Already-fullscreen windows must not relayout'); },
    setWindowBackgroundColor: () => {},
    setWindowSystemBarProperties: async properties => calls.push(properties)
  };
  const source = read('ohos/entry/src/main/ets/services/ThemeService.ets')
    .replace(/^import .*;\n/gm, '').replace(/export /g, '');
  const ThemeService = evaluate(`${source}\nThemeService;`, {
    window: { getLastWindow: () => ++count === 1 ? new Promise(resolve => { oldResolve = resolve; }) : Promise.resolve(mainWindow) }
  });
  const context = {};
  const old = ThemeService.applySurface(context, { background: '#000000', content: '#FFFFFF' });
  await ThemeService.applySurface(context, { background: '#FFFFFF', content: '#000000' });
  oldResolve(mainWindow);
  await old;
  assert.equal(calls.length, 1);
  assert.equal(calls[0].statusBarContentColor, '#000000');
});

function persistenceFixture() {
  const Repository = evaluate(`class Repository {
    ${between(repositorySource, '  async saveSettings(', '  getSiteStats(')}
  }\nRepository;`, { TAG: 'Repository', SETTINGS_KEY: 'settings' });
  const ViewModel = evaluate(`class ViewModel {
    ${between(viewModelSource, '  async updateSettings(', '  async clearHistory(')}
  }\nViewModel;`, { TAG: 'ViewModel', DownloadService: { setConcurrencyLimit() {} } });
  const repository = new Repository();
  const initial = { privacyConsentAccepted: false, historyRetentionDays: 30 };
  let cached = JSON.stringify(initial);
  let durable = cached;
  let failNext = false;
  repository.settings = cloneSettings(initial);
  repository.saveQueue = Promise.resolve();
  repository.store = {
    put: async (_, value) => { cached = value; },
    flush: async () => {
      if (failNext) { failNext = false; throw new Error('disk unavailable'); }
      durable = cached;
    }
  };
  const viewModel = new ViewModel();
  viewModel.settings = cloneSettings(initial);
  viewModel.repository = repository;
  return { repository, viewModel, fail: () => { failNext = true; }, durable: () => JSON.parse(durable) };
}

test('failed consent flush restores both settings snapshots and the Preferences cache, then permits retry', async () => {
  const { repository, viewModel, fail, durable } = persistenceFixture();
  fail();
  await assert.rejects(viewModel.updateSettings({ ...viewModel.settings, privacyConsentAccepted: true }), /disk unavailable/);
  assert.equal(viewModel.settings.privacyConsentAccepted, false);
  assert.equal(repository.settings.privacyConsentAccepted, false);
  assert.equal(durable().privacyConsentAccepted, false);
  await repository.store.flush();
  assert.equal(durable().privacyConsentAccepted, false);
  await viewModel.updateSettings({ ...viewModel.settings, privacyConsentAccepted: true });
  assert.equal(viewModel.settings.privacyConsentAccepted, true);
  assert.equal(durable().privacyConsentAccepted, true);
});

test('settings cannot succeed before storage initialization', async () => {
  const { repository, viewModel } = persistenceFixture();
  repository.store = undefined;
  await assert.rejects(viewModel.updateSettings({ ...viewModel.settings, privacyConsentAccepted: true }), /not initialized/);
  assert.equal(viewModel.settings.privacyConsentAccepted, false);
});

test('ordinary settings changes skip history cleanup and preserve queued ordering', async () => {
  const { repository, viewModel, durable } = persistenceFixture();
  let retentions = 0;
  repository.applyHistoryRetention = async () => { retentions++; };
  repository.getHistory = () => [];
  await Promise.all([
    viewModel.updateSettings({ ...viewModel.settings, quickSitesEnabled: false }),
    viewModel.updateSettings({ ...viewModel.settings, quickSitesEnabled: true })
  ]);
  assert.equal(durable().quickSitesEnabled, true);
  assert.equal(viewModel.settings.quickSitesEnabled, true);
  assert.equal(retentions, 0);
  await viewModel.updateSettings({ ...viewModel.settings, historyRetentionDays: 7 });
  assert.equal(retentions, 1);
});

test('privacy card fits phone, landscape and floating heights with system clearance', () => {
  const source = read('ohos/entry/src/main/ets/components/PrivacyConsentDialog.ets');
  const fn = evaluate(`${between(source, 'export function privacyDialogHeight', '@Component').replace('export ', '')}\nprivacyDialogHeight;`);
  for (const height of [360, 480, 800, 1000]) {
    for (const bottom of [0, 24, 40]) {
      const top = 36;
      const card = fn(height, top, bottom);
      const offset = (Math.max(top, 28) - Math.max(bottom, 28) - 4) / 2;
      const cardBottom = (height + card) / 2 + offset;
      assert.ok(height - cardBottom >= Math.max(bottom, 28) + 16);
      assert.ok((height - card) / 2 + offset >= top + 12);
    }
  }
});

test('launcher icon has one unambiguous 1024px PNG resource', () => {
  const roots = ['ohos/AppScope/resources/base/media', 'ohos/entry/src/main/resources/base/media'];
  const matches = roots.flatMap(root => readdirSync(new URL(`../${root}`, import.meta.url))
    .filter(name => /^app_icon\./.test(name)).map(name => `${root}/${name}`));
  assert.deepEqual(matches, ['ohos/AppScope/resources/base/media/app_icon.png']);
  const png = readFileSync(new URL(`../${matches[0]}`, import.meta.url));
  assert.equal(png.readUInt32BE(16), 1024);
  assert.equal(png.readUInt32BE(20), 1024);
});

test('Harmony module.json5 declares Huawei Account Kit client_id metadata', () => {
  const raw = read('ohos/entry/src/main/module.json5').replace(/,(\s*[}\]])/g, '$1');
  const manifest = JSON.parse(raw);
  const metadata = manifest.module?.metadata ?? [];
  const clientId = metadata.find(entry => entry.name === 'client_id');
  assert.equal(clientId?.value, '6917615697859663256');
});
