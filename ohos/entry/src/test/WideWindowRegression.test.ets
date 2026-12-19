import { describe, expect, it } from '@ohos/hypium';
import { desktopTabWidth } from '../main/ets/components/DesktopTabStrip';
import { canUseDesktopPageActions, compactDockOpticalOffset } from '../main/ets/components/BrowserDock';
import {
  TabOverviewPanAction,
  tabOverviewCardPanDirection,
  tabOverviewPanAction
} from '../main/ets/components/TabOverview';
import {
  Overlay,
  nextSidebarPanel,
  resolveOverlayRowJustifyContent,
  shouldShowBrowserChrome,
  shouldMountOverlayLayer,
  shouldUseInlineOmnibox,
  resolveDockBottomPadding,
  resolveReaderBarTopInset,
  resolveTabTopInset,
  resolveBottomAvoidAreaHeight,
  shouldUseResponsivePanel,
  shouldUseWideActionMenu
} from '../main/ets/pages/Index';
import { SidebarPanel } from '../main/ets/components/BrowserSidebar';
import { DESKTOP_BOOKMARK_BAR_HEIGHT, shouldShowDesktopBookmarkBar } from '../main/ets/components/DesktopBookmarkBar';
import { moveOmniboxHighlight } from '../main/ets/components/DesktopOmniboxPopover';
import {
  UserAgentPreference,
  defaultLiveWebViewLimitForDevice,
  defaultTabSoftLimitForDevice,
  resolveDefaultDesktopUserAgent
} from '../main/ets/models/BrowserModels';
import { BrowserLayoutClass, shouldEnableDockTabSwipe } from '../main/ets/models/WindowMetrics';
import { shouldLayoutFullScreen, systemBarBackgroundColor } from '../main/ets/services/ThemeService';
import {
  MAIN_WINDOW_INSTANCE_ID,
  resolveWindowInstanceId
} from '../main/ets/models/WindowLaunchPolicy';

export default function wideWindowRegressionTest(): void {
  describe('Wide-window regression boundaries', (): void => {
    it('does not mount a responsive panel when no overlay is visible', 0, (): void => {
      const shouldMount: boolean = shouldUseResponsivePanel(true, Overlay.None);

      expect(shouldMount).assertFalse();
    });

    it('keeps the address sheet full-screen instead of a right-hand panel on wide layouts', 0, (): void => {
      expect(shouldUseResponsivePanel(true, Overlay.Address)).assertFalse();
    });

    it('keeps page-answer sheets as full-width bottom sheets on wide layouts', 0, (): void => {
      expect(shouldUseResponsivePanel(true, Overlay.JsPrompt)).assertFalse();
      expect(shouldUseResponsivePanel(true, Overlay.HttpAuth)).assertFalse();
    });

    it('keeps Settings and AccountCenter full-bleed instead of padded responsive panels', 0, (): void => {
      expect(shouldUseResponsivePanel(true, Overlay.Settings)).assertFalse();
      expect(shouldUseResponsivePanel(true, Overlay.AccountCenter)).assertFalse();
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Desktop, Overlay.AccountCenter))
        .assertEqual(FlexAlign.Center);
    });

    it('centers responsive overlay panels across wide layout classes', 0, (): void => {
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Medium, Overlay.Settings))
        .assertEqual(FlexAlign.Center);
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Expanded, Overlay.PageSettings))
        .assertEqual(FlexAlign.Center);
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Desktop, Overlay.History))
        .assertEqual(FlexAlign.Center);
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Desktop, Overlay.Favorites))
        .assertEqual(FlexAlign.Center);
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Desktop, Overlay.Downloads))
        .assertEqual(FlexAlign.Center);
    });

    it('preserves protected overlay placement outside the responsive panel path', 0, (): void => {
      const protectedSheets: Overlay[] = [
        Overlay.Actions,
        Overlay.Address,
        Overlay.Find,
        Overlay.Tabs,
        Overlay.Onboarding,
        Overlay.Permission
      ];

      protectedSheets.forEach((sheet: Overlay): void => {
        expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Expanded, sheet))
          .assertEqual(FlexAlign.End);
      });
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Desktop, Overlay.QuickSiteEditor))
        .assertEqual(FlexAlign.Center);
      expect(resolveOverlayRowJustifyContent(BrowserLayoutClass.Compact, Overlay.Actions))
        .assertEqual(FlexAlign.Center);
    });

    it('uses an anchored menu instead of the phone modal panel on wide layouts', 0, (): void => {
      expect(shouldUseResponsivePanel(true, Overlay.Actions)).assertFalse();
      expect(shouldUseResponsivePanel(false, Overlay.Actions)).assertFalse();
      expect(shouldUseWideActionMenu(BrowserLayoutClass.Compact, Overlay.Actions)).assertFalse();
      expect(shouldUseWideActionMenu(BrowserLayoutClass.Medium, Overlay.Actions)).assertTrue();
      expect(shouldUseWideActionMenu(BrowserLayoutClass.Expanded, Overlay.Actions)).assertTrue();
      expect(shouldUseWideActionMenu(BrowserLayoutClass.Desktop, Overlay.Actions)).assertTrue();
      expect(shouldUseWideActionMenu(BrowserLayoutClass.Desktop, Overlay.Settings)).assertFalse();
      expect(shouldShowBrowserChrome(BrowserLayoutClass.Desktop, Overlay.Actions)).assertTrue();
      expect(shouldShowBrowserChrome(BrowserLayoutClass.Compact, Overlay.Actions)).assertFalse();
      expect(shouldShowBrowserChrome(BrowserLayoutClass.Desktop, Overlay.Settings)).assertFalse();
      expect(shouldShowBrowserChrome(BrowserLayoutClass.Desktop, Overlay.QuickSiteEditor)).assertTrue();
      expect(shouldShowBrowserChrome(BrowserLayoutClass.Compact, Overlay.QuickSiteEditor)).assertFalse();
    });

    it('toggles the active sidebar panel from the same toolbar action', 0, (): void => {
      expect(nextSidebarPanel(SidebarPanel.None, SidebarPanel.Tabs)).assertEqual(SidebarPanel.Tabs);
      expect(nextSidebarPanel(SidebarPanel.Tabs, SidebarPanel.Tabs)).assertEqual(SidebarPanel.None);
      expect(nextSidebarPanel(SidebarPanel.History, SidebarPanel.Tabs)).assertEqual(SidebarPanel.Tabs);
      expect(nextSidebarPanel(SidebarPanel.Block, SidebarPanel.Block)).assertEqual(SidebarPanel.None);
    });

    it('does not mount an overlay layer when no overlay is visible', 0, (): void => {
      expect(shouldMountOverlayLayer(Overlay.None)).assertFalse();
      expect(shouldMountOverlayLayer(Overlay.Actions)).assertTrue();
    });

    it('disables phone tab swipe navigation when the desktop tab strip is visible', 0, (): void => {
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Compact, true)).assertTrue();
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Medium, true)).assertTrue();
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Expanded, true)).assertTrue();
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Desktop, true)).assertFalse();
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Compact, false)).assertFalse();
      expect(shouldEnableDockTabSwipe(BrowserLayoutClass.Desktop, false)).assertFalse();
    });

    it('keeps desktop page actions enabled when the visible host is a web page', 0, (): void => {
      expect(canUseDesktopPageActions('juejin.cn', true)).assertTrue();
      expect(canUseDesktopPageActions('', true)).assertFalse();
    });

    it('uses half the compact safe area to optically align the whole dock in both states', 0, (): void => {
      expect(compactDockOpticalOffset(0, false, false)).assertEqual(0);
      expect(compactDockOpticalOffset(28, false, false)).assertEqual(14);
      expect(compactDockOpticalOffset(28, true, false)).assertEqual(0);
      expect(compactDockOpticalOffset(28, false, true)).assertEqual(14);
    });

    it('does not close a tab when a card is vertically scrolled', 0, (): void => {
      expect(tabOverviewPanAction(0, -80)).assertEqual(TabOverviewPanAction.None);
      expect(tabOverviewPanAction(12, 96)).assertEqual(TabOverviewPanAction.None);
      expect(tabOverviewPanAction(-80, 12)).assertEqual(TabOverviewPanAction.SwitchNext);
      expect(tabOverviewPanAction(80, -12)).assertEqual(TabOverviewPanAction.SwitchPrevious);
    });

    it('leaves vertical drags to the tab overview scroll container', 0, (): void => {
      expect(tabOverviewCardPanDirection()).assertEqual(PanDirection.Horizontal);
    });

    it('continuously fits desktop tab widths to the available chrome', 0, (): void => {
      expect(desktopTabWidth(1200, 4, 0)).assertEqual(240);
      expect(desktopTabWidth(1200, 8, 0)).assertEqual(139);
      expect(desktopTabWidth(1200, 16, 0)).assertEqual(88);
      expect(desktopTabWidth(1200, 8, 2)).assertEqual(168);
    });

    it('keeps one window coordinate system while switching between home and web tabs', 0, (): void => {
      expect(shouldLayoutFullScreen(true)).assertTrue();
      expect(shouldLayoutFullScreen(false)).assertTrue();
    });

    it('keeps full-screen system bars transparent during page transitions', 0, (): void => {
      expect(systemBarBackgroundColor(true, '#FAF9F7')).assertEqual('#00000000');
      expect(systemBarBackgroundColor(true, '#131311')).assertEqual('#00000000');
      expect(systemBarBackgroundColor(false, '#FAF9F7')).assertEqual('#FAF9F7');
    });

    it('reserves the bottom safe area for the compact dock on web pages', 0, (): void => {
      expect(resolveDockBottomPadding(false, 0)).assertEqual(0);
      expect(resolveDockBottomPadding(false, 24)).assertEqual(24);
      expect(resolveDockBottomPadding(true, 24)).assertEqual(0);
    });

    it('keeps compact web pages below the status bar without moving the home background', 0, (): void => {
      expect(resolveTabTopInset(false, true, 35, 52)).assertEqual(0);
      expect(resolveTabTopInset(false, false, 35, 52)).assertEqual(35);
      expect(resolveTabTopInset(true, false, 35, 52)).assertEqual(95);
      expect(resolveTabTopInset(false, false, 35, 52, true)).assertEqual(0);
      expect(resolveTabTopInset(true, false, 35, 52, true)).assertEqual(0);
      expect(resolveReaderBarTopInset(false, 35, 52)).assertEqual(35);
      expect(resolveReaderBarTopInset(true, 35, 52)).assertEqual(95);
    });

    it('uses the largest bottom avoid area', 0, (): void => {
      expect(resolveBottomAvoidAreaHeight(0, 0, 42)).assertEqual(42);
      expect(resolveBottomAvoidAreaHeight(24, 42, 0)).assertEqual(42);
    });

    it('reuses the main instance for ordinary launches', 0, (): void => {
      const instanceId: string = resolveWindowInstanceId('');

      expect(instanceId).assertEqual(MAIN_WINDOW_INSTANCE_ID);
    });

    it('keeps an explicit token for a moved-tab window', 0, (): void => {
      const instanceId: string = resolveWindowInstanceId('window-42');

      expect(instanceId).assertEqual('window-42');
    });

    it('adapts fullscreen layout, UA, quotas, inline omnibox, and bookmark bar for 2in1 desktop', 0, (): void => {
      expect(shouldLayoutFullScreen(false, false)).assertTrue();
      expect(shouldLayoutFullScreen(false, true)).assertFalse();

      expect(resolveDefaultDesktopUserAgent(UserAgentPreference.Default, true)).assertTrue();
      expect(resolveDefaultDesktopUserAgent(UserAgentPreference.Default, false)).assertFalse();
      expect(resolveDefaultDesktopUserAgent(UserAgentPreference.Mobile, true)).assertFalse();
      expect(resolveDefaultDesktopUserAgent(UserAgentPreference.Desktop, false)).assertTrue();

      expect(defaultLiveWebViewLimitForDevice(true)).assertEqual(12);
      expect(defaultLiveWebViewLimitForDevice(false)).assertEqual(4);
      expect(defaultTabSoftLimitForDevice(true)).assertEqual(30);
      expect(defaultTabSoftLimitForDevice(false)).assertEqual(12);

      expect(shouldUseInlineOmnibox(BrowserLayoutClass.Expanded)).assertFalse();
      expect(shouldUseInlineOmnibox(BrowserLayoutClass.Desktop)).assertTrue();

      expect(DESKTOP_BOOKMARK_BAR_HEIGHT).assertEqual(34);
      expect(shouldShowDesktopBookmarkBar(true, false, 3)).assertTrue();
      expect(shouldShowDesktopBookmarkBar(true, true, 3)).assertFalse();
      expect(shouldShowDesktopBookmarkBar(true, false, 0)).assertFalse();
      expect(shouldShowDesktopBookmarkBar(false, false, 3)).assertFalse();

      expect(moveOmniboxHighlight(-1, 0, 1)).assertEqual(-1);
      expect(moveOmniboxHighlight(-1, 3, 1)).assertEqual(0);
      expect(moveOmniboxHighlight(2, 3, 1)).assertEqual(-1);
      expect(moveOmniboxHighlight(-1, 3, -1)).assertEqual(2);
      expect(moveOmniboxHighlight(1, 3, -1)).assertEqual(0);
    });
  });
}
