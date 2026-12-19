import { describe, expect, it } from '@ohos/hypium';
import {
  ACTION_SHEET_DISMISS_THRESHOLD,
  clampedActionSheetDrag,
  shouldDismissActionSheet
} from '../main/ets/components/ActionSheet';
import {
  ADDRESS_MENU_HEIGHT,
  ADDRESS_MENU_ROW_HEIGHT
} from '../main/ets/components/BrowserDock';
import {
  matchesSettingsSearch,
  shouldShowCurrentSiteDarkModeRow
} from '../main/ets/components/SettingsPage';
import { GLYPH_GRID, iconStrokeUnits } from '../main/ets/components/AppIcon';
import {
  DOCK_BADGE_ICON_STROKE,
  DOCK_COLLAPSED_HEIGHT,
  DOCK_COLLAPSED_PILL_HEIGHT,
  DOCK_ICON_SIZE,
  DOCK_ICON_STROKE,
  DOCK_PILL_ICON_SIZE,
  TAB_WEB_BOTTOM_INSET_COMPACT
} from '../main/ets/components/TabTokens';
import { SearchEngine, WebDarkModePreference } from '../main/ets/models/BrowserModels';
import {
  applyOmniboxShortcut,
  OmniboxEditResult,
  OmniboxShortcut,
  OmniboxShortcutKind
} from '../main/ets/utils/OmniboxInput';
import { quickSiteEditorPanelHeight } from '../main/ets/components/QuickSiteEditor';
import {
  isAddressCompletionRow,
  OMNIBOX_ENTER_KEY_TYPE,
  resolveAddressSheetBottomInset,
  resolveSubmittedOmniboxText
} from '../main/ets/components/AddressSheet';
import {
  isSameDocumentHashNavigation,
  isSameDocumentUrl,
  looksLikeUrl,
  normalizeAddress,
  normalizeUrlInput,
  urlHash
} from '../main/ets/utils/UrlUtils';
import { LegalSection, PRIVACY_SECTIONS, TERMS_SECTIONS } from '../main/ets/components/PrivacyConsentDialog';
import { ACCOUNT_CENTER_MAX_WIDTH } from '../main/ets/components/AccountCenterSheet';

export default function browserInteractionTest(): void {
  describe('Browser surface interactions', (): void => {
    it('applies omnibox shortcuts at the current selection', 0, (): void => {
      const suffix: OmniboxShortcut = { label: '.com', value: '.com', kind: OmniboxShortcutKind.Suffix };
      const result: OmniboxEditResult = applyOmniboxShortcut('openai', 6, 6, suffix);

      expect(result.text).assertEqual('openai.com');
      expect(result.selection.start).assertEqual(10);
      expect(result.selection.end).assertEqual(10);
    });

    it('inserts a domain prefix after an existing scheme', 0, (): void => {
      const prefix: OmniboxShortcut = { label: 'www.', value: 'www.', kind: OmniboxShortcutKind.Prefix };
      const result: OmniboxEditResult = applyOmniboxShortcut('https://example.com', 19, 19, prefix);
      const selectedResult: OmniboxEditResult = applyOmniboxShortcut('https://example.com', 0, 19, prefix);

      expect(result.text).assertEqual('https://www.example.com');
      expect(result.selection.start).assertEqual(12);
      expect(selectedResult.text).assertEqual('https://www.example.com');
      expect(selectedResult.selection.start).assertEqual(12);
    });

    it('replaces the address with the current-host shortcut', 0, (): void => {
      const host: OmniboxShortcut = {
        label: 'example.com',
        value: 'example.com',
        kind: OmniboxShortcutKind.CurrentHost
      };
      const result: OmniboxEditResult = applyOmniboxShortcut('https://example.com/article', 0, 27, host);

      expect(result.text).assertEqual('example.com');
      expect(result.selection.start).assertEqual(11);
    });

    it('does not duplicate suffixes or path separators', 0, (): void => {
      const suffix: OmniboxShortcut = { label: '.com', value: '.com', kind: OmniboxShortcutKind.Suffix };
      const path: OmniboxShortcut = { label: '/', value: '/', kind: OmniboxShortcutKind.Path };

      expect(applyOmniboxShortcut('openai.com', 10, 10, suffix).text).assertEqual('openai.com');
      expect(applyOmniboxShortcut('openai.com/', 11, 11, path).text).assertEqual('openai.com/');
      expect(applyOmniboxShortcut('https://openai.com', 0, 18, path).text).assertEqual('https://openai.com/');
    });

    it('keeps the address sheet above the keyboard without double-counting the IME', 0, (): void => {
      expect(resolveAddressSheetBottomInset(320, 34)).assertEqual(320);
      expect(resolveAddressSheetBottomInset(0, 34)).assertEqual(34);
      expect(resolveAddressSheetBottomInset(-12, 0)).assertEqual(0);
      expect(isAddressCompletionRow(0)).assertTrue();
      expect(isAddressCompletionRow(1)).assertFalse();
    });

    it('keeps the shortcut editor inside the keyboard-safe window height', 0, (): void => {
      expect(quickSiteEditorPanelHeight(780, 300, 36)).assertEqual(432);
      expect(quickSiteEditorPanelHeight(930, 0, 36)).assertEqual(620);
      expect(quickSiteEditorPanelHeight(320, 240, 24)).assertEqual(44);
      expect(quickSiteEditorPanelHeight(960, 400, 43, 760)).assertEqual(505);
    });

    it('recognizes common mobile address formats without treating phrases as URLs', 0, (): void => {
      expect(looksLikeUrl('localhost:8787')).assertTrue();
      expect(looksLikeUrl('192.168.1.20:3000/path')).assertTrue();
      expect(looksLikeUrl('[::1]:8080')).assertTrue();
      expect(looksLikeUrl('例子.中国')).assertTrue();
      expect(looksLikeUrl('999.168.1.20')).assertFalse();
      expect(looksLikeUrl('privacy browser')).assertFalse();
    });

    it('treats AGC-style hash routes as the same document', 0, (): void => {
      const home: string = 'https://developer.huawei.com/consumer/cn/service/josp/agc/index.html#/';
      const apps: string = 'https://developer.huawei.com/consumer/cn/service/josp/agc/index.html#/myApp';
      const other: string = 'https://developer.huawei.com/consumer/cn/doc/index.html#/';

      expect(isSameDocumentUrl(home, apps)).assertTrue();
      expect(isSameDocumentHashNavigation(home, apps)).assertTrue();
      expect(isSameDocumentHashNavigation(home, home)).assertFalse();
      expect(isSameDocumentHashNavigation(home, other)).assertFalse();
      expect(urlHash(apps)).assertEqual('#/myApp');
      expect(urlHash('https://example.com/path')).assertEqual('');
    });

    it('uses local-friendly schemes and searches non-address input', 0, (): void => {
      expect(normalizeUrlInput('localhost:8787')).assertEqual('http://localhost:8787');
      expect(normalizeUrlInput('192.168.1.20')).assertEqual('http://192.168.1.20');
      expect(normalizeUrlInput('例子.中国')).assertEqual('https://例子.中国');
      expect(normalizeAddress('privacy browser', SearchEngine.Bing))
        .assertEqual('https://www.bing.com/search?q=privacy%20browser');
    });

    it('dismisses the action sheet only after a deliberate downward drag', 0, (): void => {
      expect(clampedActionSheetDrag(-20)).assertEqual(0);
      expect(clampedActionSheetDrag(ACTION_SHEET_DISMISS_THRESHOLD - 1))
        .assertEqual(ACTION_SHEET_DISMISS_THRESHOLD - 1);
      expect(shouldDismissActionSheet(ACTION_SHEET_DISMISS_THRESHOLD - 1)).assertFalse();
      expect(shouldDismissActionSheet(ACTION_SHEET_DISMISS_THRESHOLD)).assertTrue();
    });

    it('reserves only the collapsed pill height beneath a scrolled page', 0, (): void => {
      expect(DOCK_COLLAPSED_HEIGHT).assertEqual(DOCK_COLLAPSED_PILL_HEIGHT);
      expect(TAB_WEB_BOTTOM_INSET_COMPACT).assertEqual(DOCK_COLLAPSED_PILL_HEIGHT + 2);
    });

    it('calculates address menu height for three items and two dividers', 0, (): void => {
      expect(ADDRESS_MENU_HEIGHT).assertEqual(ADDRESS_MENU_ROW_HEIGHT * 3 + 2);
    });

    it('draws one stroke weight across the toolbar glyph sizes', 0, (): void => {
      const bar: number = iconStrokeUnits(DOCK_ICON_SIZE, DOCK_ICON_STROKE) * DOCK_ICON_SIZE / GLYPH_GRID;
      const field: number =
        iconStrokeUnits(DOCK_PILL_ICON_SIZE, DOCK_ICON_STROKE) * DOCK_PILL_ICON_SIZE / GLYPH_GRID;
      expect(Math.abs(bar - DOCK_ICON_STROKE) < 0.001).assertTrue();
      expect(Math.abs(field - DOCK_ICON_STROKE) < 0.001).assertTrue();
      // Status glyphs stay a step lighter than the controls they sit beside.
      expect(DOCK_BADGE_ICON_STROKE < DOCK_ICON_STROKE).assertTrue();
      expect(iconStrokeUnits(0, DOCK_ICON_STROKE)).assertEqual(DOCK_ICON_STROKE);
    });

    it('hides the current-site dark-mode row only when web dark mode is light', 0, (): void => {
      expect(shouldShowCurrentSiteDarkModeRow('zhihu.com', WebDarkModePreference.System)).assertTrue();
      expect(shouldShowCurrentSiteDarkModeRow('zhihu.com', WebDarkModePreference.Light)).assertFalse();
      expect(shouldShowCurrentSiteDarkModeRow('', WebDarkModePreference.System)).assertFalse();
    });

    it('matches settings by their localized label as well as indexed keywords', 0, (): void => {
      expect(matchesSettingsSearch('网页最小字号', '网页 字号 字体 大字 无障碍', '网页最小字号')).assertTrue();
      expect(matchesSettingsSearch('网页最小字号', '网页 字号 字体 大字 无障碍', '大字')).assertTrue();
      expect(matchesSettingsSearch('网页最小字号', '网页 字号 字体 大字 无障碍', '下载')).assertFalse();
    });

    it('keeps omnibox enter key stable and prefers submitted event text when available', 0, (): void => {
      expect(OMNIBOX_ENTER_KEY_TYPE).assertEqual(EnterKeyType.Go);
      expect(resolveSubmittedOmniboxText('google.com', 'google.co')).assertEqual('google.com');
      expect(resolveSubmittedOmniboxText('', 'google.com')).assertEqual('google.com');
    });

    it('keeps in-app privacy disclosures aligned with telemetry and cloud sync', 0, (): void => {
      const privacyText: string = PRIVACY_SECTIONS
        .map((section: LegalSection): string => `${section.title}\n${section.body}`)
        .join('\n');
      expect(privacyText.includes('trending.youdroid.top')).assertTrue();
      expect(privacyText.includes('Cloudflare D1 / R2')).assertTrue();
      expect(privacyText.includes('DELETE /api/auth/account')).assertTrue();
      expect(privacyText.includes('install_id')).assertTrue();
      expect(privacyText.includes('user_id')).assertTrue();
      expect(privacyText.includes('不会由卓阅上传到服务器')).assertFalse();
    });

    it('discloses optional cloud sync in in-app terms', 0, (): void => {
      const termsText: string = TERMS_SECTIONS
        .map((section: LegalSection): string => `${section.title}\n${section.body}`)
        .join('\n');
      expect(termsText.includes('云同步')).assertTrue();
    });

    it('matches privacy policy and user agreement entries in settings search', 0, (): void => {
      expect(matchesSettingsSearch('隐私政策', '隐私政策 隐私协议 个人信息 权限 统计', '隐私政策')).assertTrue();
      expect(matchesSettingsSearch('隐私政策', '隐私政策 隐私协议 个人信息 权限 统计', '个人信息')).assertTrue();
      expect(matchesSettingsSearch('用户协议', '用户协议 服务条款 协议 条款', '用户协议')).assertTrue();
    });

    it('bounds AccountCenterSheet width on wide tablet and 2in1 screens', 0, (): void => {
      expect(ACCOUNT_CENTER_MAX_WIDTH).assertEqual(560);
    });
  });
}
