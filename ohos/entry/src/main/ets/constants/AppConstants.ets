import { QuickSite, QUICK_SITE_LIMIT_MAX } from '../models/BrowserModels';

/** Internal URL for the native start page. It is never handed to ArkWeb. */
export const HOME_URL: string = 'browser://home';
export const STORE_NAME: string = 'minimal_browser_store';
export const SESSION_KEY: string = 'browser_session';
export const TAB_ARCHIVE_KEY: string = 'tab_archive';

export const MAX_HISTORY_COUNT: number = 300;
export const MAX_BOOKMARK_COUNT: number = 200;
export const MAX_TAB_COUNT: number = 100;
export const MAX_SUGGESTION_COUNT: number = 6;
export const WEEKLY_WINDOW_DAYS: number = 7;
export const RESUME_WINDOW_DAYS: number = 30;
/** The resume snackbar is an offer, not a question: it leaves on its own. */
export const RESUME_PROMPT_TIMEOUT_MS: number = 7000;
export const QUICK_SITE_COUNT: number = QUICK_SITE_LIMIT_MAX;

export const DESKTOP_USER_AGENT: string =
  'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 ' +
  '(KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36';
export const MIN_COMPATIBLE_CHROME_MAJOR: number = 132;
export const COMPATIBLE_MOBILE_USER_AGENT: string =
  'Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 ' +
  '(KHTML, like Gecko) Chrome/132.0.0.0 Mobile Safari/537.36';

/** Reader typography bounds. Line height is stored x100 to stay an integer. */
export const READER_FONT_MIN: number = 15;
/** Four persisted sizes: 15, 17, 19 and 21sp. */
export const READER_FONT_MAX: number = 21;
export const READER_FONT_STEP: number = 2;
export const READER_LINE_HEIGHTS: number[] = [170, 205, 240];

/** Shipped shortcuts that fill start-page slots after user bookmarks. */
export const DEFAULT_QUICK_SITES: QuickSite[] = [
  { title: '知乎', url: 'https://www.zhihu.com', badge: '知', colorIndex: 0 },
  { title: '哔哩哔哩', url: 'https://www.bilibili.com', badge: '哔', colorIndex: 1 },
  { title: '少数派', url: 'https://sspai.com', badge: '派', colorIndex: 2 },
  { title: '微博', url: 'https://weibo.com', badge: '微', colorIndex: 3 },
  { title: '豆瓣', url: 'https://www.douban.com', badge: '豆', colorIndex: 4 },
  { title: '36氪', url: 'https://36kr.com', badge: '氪', colorIndex: 5 }
];

/**
 * URL fragments that identify a blocked request as analytics/telemetry rather
 * than a display ad. Used to split ArkWeb's blocked-request list into the
 * "广告" and "追踪器" buckets shown in the blocking panel.
 */
// Match stat endpoints with a delimiter; /stat also matches /static and /status.
export const TRACKER_URL_PATTERNS: string[] = [
  'google-analytics', 'googletagmanager', 'analytics.', '/analytics',
  'hm.baidu.com', 'cnzz.com', 'umeng.com', 'talkingdata',
  'scorecardresearch', 'quantserve', 'mixpanel', 'segment.io', 'segment.com',
  'amplitude', 'hotjar', 'clarity.ms', 'sentry.io', 'bugsnag',
  'matomo', 'piwik', 'newrelic', 'track', 'beacon', 'telemetry',
  'pixel', 'collect?', '/stat/', '/stat?', '/stat.', 'sensorsdata'
];

export const STRICT_AD_TOKEN_PATTERN: string =
  '(^|[\\s_-])ads?([\\s_-]|$)|advert|adsbygoogle|sponsor|promotion|banner-?ad|gg-?wrap';

export function matchesStrictAdToken(id: string, className: string): boolean {
  return new RegExp(STRICT_AD_TOKEN_PATTERN, 'i').test(`${id} ${className}`);
}

/**
 * Hides ad slots, floating overlays and cookie walls that survive the network
 * blocker, and reports what it removed so the blocking panel shows real counts.
 *
 * Idempotent: every node it touches is tagged, so repeated runs report 0.
 * Returns `{"ads":n,"popups":n,"cookieBanners":n}`.
 */
export function contentCleanupScript(strict: boolean): string {
  return `
(function(strict) {
  var TAG = '__mbCleaned';
  var ads = 0, popups = 0, cookieBanners = 0;

  function hide(node) {
    if (!node || node.nodeType !== 1 || node.hasAttribute(TAG)) return false;
    if (node === document.body || node === document.documentElement) return false;
    node.setAttribute(TAG, '1');
    node.style.setProperty('display', 'none', 'important');
    return true;
  }

  var cookieClassRe = /cookie|consent|gdpr|ccpa|onetrust|cybot|didomi|quantcast|privacy[-_]?(?:banner|notice|bar|wall)/i;
  var cookieRe = /\\bcookies?\\b|\\bgdpr\\b|cookie\\s*(?:policy|consent|settings|preferences|notice)|accept\\s+(?:all\\s+)?cookies|使用\\s*cookie|本网站使用.*cookie|(?:隐私政策|隐私声明).*(?:同意|接受|知晓|继续浏览)|(?:同意|接受).*(?:隐私政策|隐私声明)/i;
  var popupRe = /(?:^|[\\s_-])(?:ad|ads|advert|promo|sponsor)[_-]?(?:modal|popup|pop-up|overlay|interstitial|dialog|layer|mask)|(?:modal|popup|pop-up|overlay|interstitial)[_-]?(?:ad|ads|advert|promo|sponsor)(?:$|[\\s_-])|floating[_-]?ad|splash[_-]?ad|open-?app|download-?app|app-?download|guide-?app|下载app|打开app|立即下载/i;
  var interactiveSelector = 'textarea, input:not([type="hidden"]):not([type="checkbox"]):not([type="radio"]):not([type="button"]):not([type="submit"]), select, [contenteditable="true"], [contenteditable=""], video, audio, canvas';
  var dialogRoleSelector = 'dialog, [role="dialog"], [role="alertdialog"], [aria-modal="true"]';
  var adRe = new RegExp(${JSON.stringify(STRICT_AD_TOKEN_PATTERN)}, 'i');

  var viewport = Math.max(1, window.innerWidth * window.innerHeight);
  var documentText = Math.max(1, (document.body.innerText || '').length);

  function tokens(node) {
    return (node.id || '') + ' ' + (typeof node.className === 'string' ? node.className : '');
  }

  function containsInteractiveFormOrMedia(node) {
    if (!node || node.nodeType !== 1) return false;
    try {
      if (node.matches && node.matches(interactiveSelector)) return true;
      return Boolean(node.querySelector && node.querySelector(interactiveSelector));
    } catch (e) {
      return false;
    }
  }

  function isSemanticModal(node) {
    if (!node || node.nodeType !== 1) return false;
    try {
      if (node.matches && node.matches(dialogRoleSelector)) return true;
      return Boolean(node.querySelector && node.querySelector(dialogRoleSelector));
    } catch (e) {
      return false;
    }
  }

  // Single-page apps often wrap the whole document in a fixed, full-viewport
  // element. Hiding one of those would blank the page, so anything holding a
  // meaningful share of the text is never treated as an overlay.
  function isPageChrome(node, text) {
    return text.length > documentText * 0.25;
  }

  // Floating overlays and cookie walls are always position:fixed/sticky, so the
  // expensive computed-style check only runs on that much smaller set.
  var floating = document.querySelectorAll('div,section,aside,dialog,ins,iframe');
  var limit = Math.min(floating.length, 2500);
  for (var i = 0; i < limit; i++) {
    var node = floating[i];
    if (node.hasAttribute(TAG)) continue;
    var style = null;
    try { style = window.getComputedStyle(node); } catch (e) { continue; }
    if (!style || style.display === 'none') continue;
    var fixed = style.position === 'fixed' || style.position === 'sticky';
    var text = node.innerText || '';
    if (fixed && !isPageChrome(node, text)) {
      if (containsInteractiveFormOrMedia(node)) continue;
      var box = node.getBoundingClientRect();
      var area = Math.max(0, box.width) * Math.max(0, box.height);
      var nodeTokens = tokens(node);
      var isExplicitCookieBanner = cookieClassRe.test(nodeTokens);
      if ((isExplicitCookieBanner || (!isSemanticModal(node) && cookieRe.test(text.slice(0, 400)))) && area > viewport * 0.02) {
        if (hide(node)) cookieBanners++;
        continue;
      }
      // Naming, not size alone: a large fixed element is just as likely to be
      // the site's own layout as it is to be an interstitial.
      if (!isSemanticModal(node) && popupRe.test(nodeTokens) && area > viewport * 0.08) {
        if (hide(node)) popups++;
        continue;
      }
    }
    if (strict && adRe.test(tokens(node))) {
      if (hide(node)) ads++;
    }
  }

  if (strict) {
    var slots = document.querySelectorAll('ins.adsbygoogle,[data-ad-slot],[data-ad-client],[aria-label*="advert" i]');
    for (var j = 0; j < slots.length; j++) {
      if (hide(slots[j])) ads++;
    }
  }

  return JSON.stringify({ ads: ads, popups: popups, cookieBanners: cookieBanners });
})(${strict ? 'true' : 'false'});`;
}

/**
 * Compatibility entry point for shared platform callers. Network rules own
 * request blocking: removing loaded nodes breaks framework DOM ownership, and
 * replacing sendBeacon can silently discard application writes. Observing a
 * resource is not evidence that its request was blocked.
 */
export const TRACKER_BLOCK_SCRIPT: string = `
(function() {
  return JSON.stringify({ trackers: 0, malicious: 0, resources: [] });
})();`;

/** Overrides restrictive viewport declarations so native pinch zoom remains available. */
export const FORCE_ZOOM_SCRIPT: string = `
(function() {
  var head = document.head || document.documentElement;
  if (!head) return 'no-head';
  var meta = document.querySelector('meta[name="viewport"]');
  if (!meta) {
    meta = document.createElement('meta');
    meta.setAttribute('name', 'viewport');
    head.appendChild(meta);
  }
  var content = meta.getAttribute('content') || '';
  var parts = content.split(',');
  var kept = [];
  for (var i = 0; i < parts.length; i++) {
    var part = parts[i].trim().toLowerCase();
    if (part.indexOf('user-scalable') === 0 || part.indexOf('maximum-scale') === 0 ||
        part.indexOf('minimum-scale') === 0) {
      continue;
    }
    if (part.length > 0) kept.push(parts[i].trim());
  }
  kept.push('user-scalable=yes');
  kept.push('minimum-scale=0.25');
  kept.push('maximum-scale=5');
  meta.setAttribute('content', kept.join(', '));
  return 'ok';
})();`;

/** Records the link or image under a 500ms touch without preventing page input. */
export const LONG_PRESS_TARGET_SCRIPT: string = `
(function() {
  if (window.__mbLongPressTargetInstalled) return 'ready';
  window.__mbLongPressTargetInstalled = true;
  var lastX = 0, lastY = 0;
  document.addEventListener('touchstart', function(event) {
    var touch = event.touches && event.touches[0];
    if (!touch) return;
    lastX = touch.clientX;
    lastY = touch.clientY;
  }, { passive: true });
  window.__mbResolveLongPressTarget = function() {
    var node = document.elementFromPoint(lastX, lastY);
    if (!node) return "";
    var image = node.closest ? node.closest('img') : null;
    var anchor = node.closest ? node.closest('a[href]') : null;
    var target = null;
    if (image && (image.currentSrc || image.src)) {
      target = { kind: 'image', url: image.currentSrc || image.src,
        title: image.alt || document.title || '' };
    } else if (anchor && anchor.href) {
      target = { kind: 'link', url: anchor.href,
        title: (anchor.innerText || anchor.getAttribute('aria-label') || '').trim() };
    }
    if (target && /^(https?):/i.test(target.url)) {
      return JSON.stringify(target);
    }
    return "";
  };
  return 'ready';
})();`;

/** Starts a browser-managed download for an image chosen from the context menu. */
export function triggerDownloadScript(url: string): string {
  return `(function() {
    var link = document.createElement('a');
    link.href = ${JSON.stringify(url)};
    link.download = '';
    link.rel = 'noopener';
    document.body.appendChild(link);
    link.click();
    link.remove();
    return 'ok';
  })();`;
}

/**
 * Applies a same-document fragment through the DOM. ArkWeb's loadUrl/src path
 * for hash-only URLs updates history without dispatching hashchange, which
 * leaves Vue/React hash routers on the previous view.
 */
export function applyDocumentHashScript(hash: string): string {
  return `(function() {
    var next = ${JSON.stringify(hash)};
    if (window.location.hash === next) return 'same';
    var old = window.location.href;
    var nativeEventFired = false;
    function observedHashChange() {
      nativeEventFired = true;
    }
    window.addEventListener('hashchange', observedHashChange, { once: true });
    window.location.hash = next;
    setTimeout(function() {
      window.removeEventListener('hashchange', observedHashChange);
      if (nativeEventFired || window.location.hash !== next) return;
      try {
        if (typeof HashChangeEvent !== 'undefined') {
          window.dispatchEvent(new HashChangeEvent('hashchange', { oldURL: old, newURL: window.location.href }));
        } else if (document.createEvent) {
          var ev = document.createEvent('HTMLEvents');
          ev.initEvent('hashchange', true, true);
          window.dispatchEvent(ev);
        }
      } catch (_e) {}
    }, 0);
    return window.location.hash;
  })();`;
}

/**
 * Undoes the tracker/cleanup passes for a site the user allow-listed, including
 * the cosmetic stylesheet — leaving it behind would keep hiding elements on a
 * site whose blocking the user just switched off.
 */
export const RESTORE_HIDDEN_SCRIPT: string = `
(function() {
  // Hiding reaches into every shadow root the page owns, so undoing it has to
  // walk them too, or switching blocking off would leave the deep ones hidden.
  var removed = 0;
  function strip(root, depth) {
    if (depth > 12) return;
    var style = root === document
      ? document.getElementById('__minimalBrowserCosmeticRules')
      : root.__mbCosmeticNode;
    if (style && style.parentNode) {
      style.parentNode.removeChild(style);
      removed++;
    }
    if (root !== document) {
      root.__mbCosmetic = undefined;
      root.__mbCosmeticNode = undefined;
    }
    var cleaned = root.querySelectorAll('[__mbCleaned]');
    for (var i = 0; i < cleaned.length; i++) {
      cleaned[i].removeAttribute('__mbCleaned');
      cleaned[i].style.removeProperty('display');
    }
    var all = root.querySelectorAll('*');
    for (var j = 0; j < all.length; j++) {
      if (all[j].shadowRoot) strip(all[j].shadowRoot, depth + 1);
    }
  }
  if (window.__mbCosmeticObserver) {
    window.__mbCosmeticObserver.disconnect();
    window.__mbCosmeticObserver = undefined;
  }
  strip(document, 0);
  return 'restored ' + removed;
})();`;

export const READ_SCROLL_POSITION_SCRIPT: string = `
(function() {
  return String(Math.max(0, Math.round(window.scrollY || 0)));
})();`;

/**
 * Reports '1' when the content under the given viewport point is scrolled away
 * from the top — the document itself or any scrollable ancestor of the touched
 * element. The document-level onScroll event never fires for inner scroll
 * containers, so without this check a downward drag on a scrolled list would
 * be mistaken for a pull-to-refresh. Falls back to scanning every scrollable
 * element when no point is supplied, and to '1' (block the pull) on error so
 * the gesture errs on the side of not refreshing mid-list.
 */
export function scrolledFromTopScript(x: number, y: number): string {
  const px: number = Math.max(0, Math.round(x));
  const py: number = Math.max(0, Math.round(y));
  const usePoint: boolean = x >= 0 && y >= 0;
  const pointQuery: string = usePoint
    ? `
    var el = document.elementFromPoint(${px}, ${py});
    while (el && el !== doc) {
      if (el.scrollTop > 8) return '1';
      el = el.parentElement;
    }`
    : `
    var all = document.querySelectorAll('*');
    for (var i = 0; i < all.length; i++) {
      var node = all[i];
      if (node.scrollTop > 8 && node.scrollHeight - node.clientHeight > 8) return '1';
    }`;
  return `
(function() {
  try {
    var doc = document.scrollingElement || document.documentElement;
    if (doc.scrollTop > 8) return '1';${pointQuery}
    return '0';
  } catch (e) {
    return '1';
  }
})();`;
}

export const READ_FORM_DRAFT_SCRIPT: string = `
(function() {
  var fields = document.querySelectorAll('input:not([type="password"]),textarea,select');
  var draft = [];
  for (var i = 0; i < fields.length && draft.length < 80; i++) {
    var field = fields[i];
    var key = field.id || field.name || ('field-' + i);
    var value = field.value || '';
    if (value.length > 0) draft.push({ key: key, value: value });
  }
  return JSON.stringify(draft);
})();`;

export const READ_FAVICON_SCRIPT: string = `
(function() {
  var links = document.querySelectorAll('link[rel~="icon"],link[rel="shortcut icon"],link[rel="apple-touch-icon"]');
  for (var i = 0; i < links.length; i++) {
    var href = links[i].href || links[i].getAttribute('href') || '';
    if (href.length > 0) return href;
  }
  return '';
})();`;

export function restoreScrollPositionScript(position: number): string {
  const safePosition: number = Math.max(0, Math.round(position));
  return `
(function() {
  window.scrollTo(0, ${safePosition});
  return 'restored';
})();`;
}

export function restoreFormDraftScript(draft: string): string {
  const payload: string = JSON.stringify(draft);
  return `(function(serialized) {
  var fields = document.querySelectorAll('input:not([type="password"]),textarea,select');
  var draft = [];
  try { draft = JSON.parse(serialized || '[]'); } catch (e) { return 'invalid'; }
  for (var i = 0; i < fields.length; i++) {
    var field = fields[i];
    var key = field.id || field.name || ('field-' + i);
    for (var j = 0; j < draft.length; j++) {
      if (draft[j].key === key) { field.value = draft[j].value || ''; break; }
    }
  }
  return 'restored';
})(${payload});`;
}

/** Makes a mobile page lay out at desktop width once the desktop UA is set. */
export const DESKTOP_VIEWPORT_SCRIPT: string = `
(function() {
  var meta = document.querySelector('meta[name="viewport"]');
  if (!meta) {
    meta = document.createElement('meta');
    meta.setAttribute('name', 'viewport');
    document.head.appendChild(meta);
  }
  meta.setAttribute('content', 'width=device-width, initial-scale=1');
  return 'desktop';
})();`;

/**
 * Watches for password fields being focused. On insecure (HTTP) pages this is
 * the only way to warn the user, since there is no browser-level indicator the
 * page controls.
 */
export const PASSWORD_FIELD_WATCHER_SCRIPT: string = `
(function() {
  if (window.__mbPasswordWatcher) return 'watching';
  window.__mbPasswordWatcher = true;
  document.addEventListener('focusin', function(event) {
    var target = event.target;
    if (target && target.tagName === 'INPUT' && (target.type === 'password')) {
      if (window.dolphinSecurity && window.dolphinSecurity.notifyPasswordFocus) {
        window.dolphinSecurity.notifyPasswordFocus();
      }
      if (window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.zhuoSecurity) {
        window.webkit.messageHandlers.zhuoSecurity.postMessage({ type: 'password-focus', url: window.location.href });
      }
    }
  }, true);
  return 'armed';
})();`;

/**
 * ArkWeb executes javascript: anchors without reporting them as a navigation.
 * Guard user-activated links and form actions inside the page before page
 * handlers run; ordinary page scripts remain enabled.
 * Dummy javascript placeholders (e.g. javascript:void(0), javascript:;) prevent
 * default navigation but preserve DOM event dispatch for web click handlers.
 * Also enables toggle-restore on touch devices for CSS :hover dropdowns.
 */
export const BLOCKED_LINK_GUARD_SCRIPT: string = `
(function() {
  if (window.__zhuoBlockedLinkGuard) return 'armed';
  window.__zhuoBlockedLinkGuard = true;
  var blocked = /^(?:javascript|arkweb|chrome|chrome-devtools|devtools):/i;
  var dummyJs = /^(?:javascript|#):?\\s*(?:\\/\\*[\\s\\S]*?\\*\\/|\\/\\/.*[\\r\\n]*)*\\s*(?:void\\s*(?:\\(\\s*['"]?[0-9a-z_]*['"]?\\s*\\)|[0-9a-z_]+)|;|#|null|undefined|return\\s+(?:false|true);?|false|true)?\\s*;?\\s*(?:\\/\\*[\\s\\S]*?\\*\\/)?$/i;

  function nearestLink(node) {
    if (!node || node === document) return null;
    if (node.closest) {
      try {
        return node.closest('a, area');
      } catch (_e) {}
    }
    while (node && node !== document) {
      var tag = (node.tagName || '').toUpperCase();
      if (tag === 'A' || tag === 'AREA') return node;
      node = node.parentNode;
    }
    return null;
  }

  function extractUrl(node, attr) {
    var raw = node && node.getAttribute ? (node.getAttribute(attr) || '').trim() : '';
    try {
      return decodeURIComponent(raw);
    } catch (_e) {
      return raw;
    }
  }

  function sameDocumentTarget(url) {
    try {
      var target = new URL(url, window.location.href);
      if (target.origin !== window.location.origin) return null;
      if (target.pathname !== window.location.pathname) return null;
      if (target.search !== window.location.search) return null;
      return target;
    } catch (_e) {
      return null;
    }
  }

  function applyNativeHash(hash) {
    if (window.location.hash !== hash) window.location.hash = hash;
  }

  // Some embedded engines fail to apply an otherwise ordinary same-document
  // anchor after the click completes. Compensate only when the page did not
  // cancel the click and only for current-window navigation. Assigning the
  // native hash preserves browser history and lets the engine own its events.
  document.addEventListener('click', function(event) {
    if (event.button && event.button !== 0) return;
    if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    var link = nearestLink(event.target);
    if (!link) return;
    var target = extractUrl(link, 'target').toLowerCase();
    if (target && target !== '_self') return;
    if (link.hasAttribute && link.hasAttribute('download')) return;
    var resolved = sameDocumentTarget(link.href || extractUrl(link, 'href'));
    if (!resolved || !resolved.hash) return;
    var wanted = resolved.hash;
    setTimeout(function() {
      if (event.defaultPrevented) return;
      if (window.location.hash !== wanted) {
        applyNativeHash(wanted);
      }
    }, 0);
  }, false);

  function stopBlockedLink(event) {
    var link = nearestLink(event.target);
    var href = extractUrl(link, 'href');
    if (!blocked.test(href)) return;
    event.preventDefault();
    if (!dummyJs.test(href)) {
      event.stopImmediatePropagation();
    }
  }

  document.addEventListener('click', stopBlockedLink, true);
  document.addEventListener('auxclick', stopBlockedLink, true);
  document.addEventListener('submit', function(event) {
    var form = event.target;
    var action = extractUrl(form, 'action');
    if (!blocked.test(action)) return;
    event.preventDefault();
    if (!dummyJs.test(action)) {
      event.stopImmediatePropagation();
    }
  }, true);

  // Preserve window.open semantics. A failed explicit _self navigation may be
  // recovered in the current document, but new-window intent must never be
  // converted into a current-page redirect.
  try {
    var origOpen = window.open;
    window.open = function(url, target, features) {
      var result = null;
      try {
        if (origOpen) result = origOpen.call(window, url, target, features);
      } catch (_e) {}
      if (result) return result;
      var normalizedTarget = typeof target === 'string' ? target.trim().toLowerCase() : '';
      if (normalizedTarget !== '_self') return result;
      if (url && typeof url === 'string') {
        var u = url.trim();
        if (u && !blocked.test(u)) {
          var hashTarget = sameDocumentTarget(u);
          if (hashTarget !== null && hashTarget.hash) {
            applyNativeHash(hashTarget.hash);
            return window;
          }
          window.location.href = u;
          return window;
        }
      }
      return result;
    };
  } catch (_e) {}

  // Huawei's callback shells only contain scripts. When a callback arrives from
  // another browser, its state and return-location cookies are absent, so the
  // site's own code cannot recover and leaves a permanently blank document.
  // Keep this scoped to the two observed Huawei callbacks, and never interrupt
  // a callback whose state cookie still proves an in-browser login flow.
  try {
    var callbackPath = window.location.pathname || '';
    var callbackFile = 'handleAllianceLogin.html';
    var recoveryPath = '';
    if (callbackPath.indexOf('/service/josp/agc/' + callbackFile) !== -1) {
      recoveryPath = callbackPath.substring(0, callbackPath.length - callbackFile.length) + 'index.html';
    } else if (callbackPath.indexOf('/hdc-console/' + callbackFile) !== -1) {
      recoveryPath = callbackPath.substring(0, callbackPath.length - callbackFile.length);
    }
    if (recoveryPath) {
      setTimeout(function() {
        if (window.location.pathname === callbackPath) {
          var body = document.body;
          var hasContent = body && (body.innerText || '').trim().length > 0;
          var stateMatch = (window.location.search || '').match(/[?&]state=([^&]+)/);
          var cookieMatch = (document.cookie || '').match(/(?:^|;\\s*)state=([^;]+)/);
          var queryState = stateMatch ? decodeURIComponent(stateMatch[1]) : '';
          var cookieState = cookieMatch ? decodeURIComponent(cookieMatch[1]) : '';
          var hasValidLoginState = queryState && cookieState && queryState === cookieState;
          if (!hasContent && !hasValidLoginState) {
            window.location.href = window.location.origin + recoveryPath;
          }
        }
      }, 2500);
    }
  } catch (_e) {}

  // Touch / pointer hover toggle helper:
  // When an element uses CSS :hover to show dropdowns (like .header-lang),
  // tapping on touch devices leaves :hover active indefinitely.
  // This helper tracks tap/click toggling on hover menus so tapping the trigger
  // toggles between open and closed, and tapping outside resets/closes it.
  function ensureHoverStyle() {
    try {
      if (!document.getElementById('__zhuo_touch_hover_style')) {
        var s = document.createElement('style');
        s.id = '__zhuo_touch_hover_style';
        s.textContent = [
          '.header-lang[data-zhuo-dropdown="open"] .header-lang-list { display: block !important; }',
          '.header-lang[data-zhuo-dropdown="open"] .header-icon-arrow-down { transform: rotateX(180deg) !important; -webkit-transform: rotateX(180deg) !important; }',
          '.header-lang[data-zhuo-dropdown="closed"] .header-lang-list { display: none !important; }',
          '.header-lang[data-zhuo-dropdown="closed"] .header-icon-arrow-down { transform: rotateX(0deg) !important; -webkit-transform: rotateX(0deg) !important; }',
          '.__zhuo_touch_closed .header-lang-list, .__zhuo_touch_closed .dropdown-menu { display: none !important; }'
        ].join(' ');
        (document.head || document.documentElement).appendChild(s);
      }
    } catch (_e) {}
  }
  ensureHoverStyle();

  function handleDropdownClick(event) {
    var target = event.target;
    if (!target) return;
    ensureHoverStyle();

    var langContainer = target.closest ? target.closest('.header-lang') : null;
    if (langContainer) {
      var menuItem = target.closest('.header-lang-item');
      if (menuItem) {
        // User clicked an actual language choice item
        langContainer.setAttribute('data-zhuo-dropdown', 'closed');
        return;
      }
      // User clicked on the language trigger or toggle area
      var currentState = langContainer.getAttribute('data-zhuo-dropdown');
      if (currentState === 'open') {
        langContainer.setAttribute('data-zhuo-dropdown', 'closed');
      } else {
        langContainer.setAttribute('data-zhuo-dropdown', 'open');
      }
      return;
    }

    // Clicked outside any language dropdown -> close open dropdowns without unfocusing page inputs
    var openContainers = document.querySelectorAll('[data-zhuo-dropdown="open"]');
    if (!openContainers || !openContainers.length) return;
    for (var i = 0; i < openContainers.length; i++) {
      var container = openContainers[i];
      container.setAttribute('data-zhuo-dropdown', 'closed');
      try {
        if (document.activeElement && document.activeElement.blur && container.contains(document.activeElement)) {
          document.activeElement.blur();
        }
      } catch (_e) {}
    }
  }
  document.addEventListener('click', handleDropdownClick, true);

  return 'armed';
})();`;

/** Installs the single extraction core shared by reader mode and offline capture. */
export const READER_EXTRACTION_CORE_SCRIPT: string = `
(function() {
  if (window.__zhuoReaderExtract) return;
  var SITE_SELECTOR = '#js_content,.rich_media_content';
  var CANDIDATE_SELECTOR =
    'article,main,[role="main"],[itemprop="articleBody"],.article,.article-body,.article-content,' +
    '.post,.post-body,.post-content,.entry-content,.story-body,.story-content,.content,#content';
  var STRUCTURAL_NOISE_SELECTOR =
    'script,style,iframe,noscript,form,button,nav,aside,header,footer,video,' +
    '[role="navigation"],[role="complementary"],[aria-label*="comment"]';
  var CHROME_TOKENS = [
    'comment', 'comments', 'comment-list', 'comment-section', 'comment-area', 'comment-container',
    'recommend', 'recommended', 'recommendations', 'recommend-list', 'recommend-section',
    'recommend-area', 'recommend-container', 'recommend-widget', 'related-post', 'related-posts',
    'related-article', 'related-articles', 'related-content', 'related-list', 'related-section',
    'breadcrumb', 'breadcrumbs', 'sidebar', 'advert', 'advertisement', 'advert-slot',
    'advert-container', 'advert-banner'
  ];

  function textOf(node) {
    return ((node && (node.innerText || node.textContent)) || '').trim();
  }

  function removeStructuralNoise(root) {
    var nodes = root.querySelectorAll(STRUCTURAL_NOISE_SELECTOR);
    for (var index = 0; index < nodes.length; index++) nodes[index].remove();
  }

  function hasChromeToken(node) {
    var value = ((node.getAttribute('class') || '') + ' ' + (node.getAttribute('id') || '')).toLowerCase();
    var tokens = value.split(' ');
    for (var tokenIndex = 0; tokenIndex < tokens.length; tokenIndex++) {
      if (CHROME_TOKENS.indexOf(tokens[tokenIndex].trim()) >= 0) return true;
    }
    return false;
  }

  function cleanCandidate(candidate) {
    var article = candidate.cloneNode(true);
    removeStructuralNoise(article);
    var elements = [article].concat(Array.prototype.slice.call(article.querySelectorAll('*')));
    for (var elementIndex = elements.length - 1; elementIndex >= 0; elementIndex--) {
      var element = elements[elementIndex];
      if (hasChromeToken(element)) {
        element.remove();
        continue;
      }
      var allowedTags = 'ARTICLE MAIN DIV SECTION P H1 H2 H3 H4 H5 H6 SPAN A IMG FIGURE FIGCAPTION ' +
        'STRONG B EM I U S DEL SMALL SUP SUB BR HR BLOCKQUOTE PRE CODE UL OL LI DL DT DD TABLE ' +
        'THEAD TBODY TFOOT TR TH TD';
      if (element !== article && allowedTags.split(' ').indexOf(element.tagName) < 0) {
        element.replaceWith.apply(element, Array.prototype.slice.call(element.childNodes));
        continue;
      }
      var attributes = Array.prototype.slice.call(element.attributes || []);
      for (var attributeIndex = 0; attributeIndex < attributes.length; attributeIndex++) {
        var attributeName = attributes[attributeIndex].name.toLowerCase();
        if (['href', 'src', 'data-src', 'data-original', 'alt', 'title', 'colspan', 'rowspan', 'dir', 'lang']
          .indexOf(attributeName) < 0) {
          element.removeAttribute(attributes[attributeIndex].name);
        }
      }
      var href = element.getAttribute('href') || '';
      if (href) {
        try {
          var resolved = new URL(href, document.baseURI);
          if (/^https?:$/.test(resolved.protocol)) element.setAttribute('href', resolved.href);
          else element.removeAttribute('href');
        } catch (error) { element.removeAttribute('href'); }
      }
    }
    var images = article.querySelectorAll('img');
    for (var imageIndex = 0; imageIndex < images.length; imageIndex++) {
      var image = images[imageIndex];
      var source = image.getAttribute('data-src') || image.getAttribute('data-original') ||
        image.getAttribute('src') || '';
      if (source && !/^(https?:|data:image\\/)/i.test(source)) {
        try { source = new URL(source, document.baseURI).href; } catch (error) { source = ''; }
      }
      if (!/^(https?:|data:image\\/)/i.test(source)) source = '';
      image.removeAttribute('src');
      if (source) image.setAttribute('src', source);
      image.removeAttribute('srcset');
      image.removeAttribute('data-src');
      image.removeAttribute('data-original');
    }
    return article;
  }

  function candidateScore(candidate) {
    var probe = candidate.cloneNode(true);
    removeStructuralNoise(probe);
    var text = textOf(probe);
    var minimum = /^(ARTICLE|MAIN)$/i.test(candidate.tagName) ||
      candidate.matches(SITE_SELECTOR) ? 40 : 240;
    if (text.length < minimum) return null;
    var paragraphs = candidate.querySelectorAll('p').length;
    var linkNodes = candidate.querySelectorAll('a');
    var linkText = 0;
    for (var linkIndex = 0; linkIndex < linkNodes.length; linkIndex++) linkText += textOf(linkNodes[linkIndex]).length;
    var punctuation = (text.match(/[。！？.!?]/g) || []).length;
    var paragraphDensity = paragraphs === 0 ? 0 : Math.min(1, punctuation / paragraphs / 2);
    var semanticBoost = /^(ARTICLE|MAIN)$/i.test(candidate.tagName) ? 240 : 0;
    return { length: text.length, score: text.length + Math.min(paragraphs, 80) * 70 + punctuation * 8 +
      paragraphDensity * 260 + semanticBoost - Math.min(linkText, text.length) * 0.6 };
  }

  function paragraphFallback(doc) {
    var paragraphNodes = doc.querySelectorAll('p');
    var fallback = doc.createElement('div');
    var length = 0;
    for (var index = 0; index < paragraphNodes.length; index++) {
      var paragraphText = textOf(paragraphNodes[index]);
      if (paragraphText.length < 24) continue;
      fallback.appendChild(paragraphNodes[index].cloneNode(true));
      length += paragraphText.length;
    }
    return length >= 240 ? { candidate: fallback, length: length } : null;
  }

  window.__zhuoReaderExtract = function(doc) {
    var startedAt = typeof performance !== 'undefined' ? performance.now() : Date.now();
    var best = null;
    var bestLength = 0;
    var bestScore = 0;
    var strategy = 'heuristic';
    var siteCandidate = doc.querySelector(SITE_SELECTOR);
    var siteScore = siteCandidate ? candidateScore(siteCandidate) : null;
    if (siteCandidate && siteScore) {
      best = siteCandidate;
      bestLength = siteScore.length;
      bestScore = siteScore.score;
      strategy = 'site_adapter';
    } else {
      var candidates = doc.querySelectorAll(CANDIDATE_SELECTOR);
      for (var candidateIndex = 0; candidateIndex < candidates.length; candidateIndex++) {
        var scored = candidateScore(candidates[candidateIndex]);
        if (scored && scored.score > bestScore) {
          best = candidates[candidateIndex];
          bestLength = scored.length;
          bestScore = scored.score;
        }
      }
    }
    if (!best) {
      var fallback = paragraphFallback(doc);
      if (fallback) {
        best = fallback.candidate;
        bestLength = fallback.length;
        strategy = 'paragraph_fallback';
      }
    }
    if (!best) {
      return { result: 'unavailable', strategy: 'none', candidateChars: 0, outputChars: 0,
        retainedRatio: 0, paragraphCount: 0, imageCount: 0, durationMs: 0, title: '', node: null };
    }
    var article = cleanCandidate(best);
    var outputChars = textOf(article).length;
    var retainedRatio = bestLength === 0 ? 0 : Math.min(1, outputChars / bestLength);
    var result = outputChars < 40 ? 'unavailable' :
      (strategy === 'paragraph_fallback' || retainedRatio < 0.72 ? 'partial' : 'complete');
    var heading = article.querySelector('h1');
    var ogTitle = doc.querySelector('meta[property="og:title"]');
    var title = heading ? textOf(heading) : (ogTitle ? ogTitle.getAttribute('content') || '' : doc.title || '');
    var finishedAt = typeof performance !== 'undefined' ? performance.now() : Date.now();
    return { result: result, strategy: strategy, candidateChars: bestLength, outputChars: outputChars,
      retainedRatio: retainedRatio, paragraphCount: article.querySelectorAll('p').length,
      imageCount: article.querySelectorAll('img').length,
      durationMs: Math.max(0, Math.round(finishedAt - startedAt)), title: title, node: article };
  };
})();
`;

/** Extracts the article on first run, then restyles it without re-extracting. */
export function readerApplyScript(
  fontSize: number,
  lineHeight: number,
  paperBackground: string,
  bodyColor: string,
  titleColor: string,
  accentColor: string
): string {
  const lineHeightRatio: string = (lineHeight / 100).toFixed(2);
  return `
${READER_EXTRACTION_CORE_SCRIPT}
(function(fontSize, lineHeight, paper, body, title, accent) {
  var S = window.__mbReader || (window.__mbReader = {});

  if (!S.active) {
    var extraction = window.__zhuoReaderExtract(document);
    if (!extraction.node || extraction.result === 'unavailable') {
      return JSON.stringify({ status: 'no-article', result: extraction.result, strategy: extraction.strategy });
    }

    S.bodyStyle = document.body.getAttribute('style');
    S.scroll = window.scrollY;
    S.metrics = extraction;
    S.documentHandlers = {
      selectstart: document.onselectstart,
      copy: document.oncopy,
      contextmenu: document.oncontextmenu
    };
    S.bodyHandlers = {
      selectstart: document.body.onselectstart,
      copy: document.body.oncopy,
      contextmenu: document.body.oncontextmenu
    };

    var viewport = document.querySelector('meta[name="viewport"]');
    S.viewportExisted = !!viewport;
    S.viewportContent = viewport ? viewport.getAttribute('content') : null;
    if (!viewport) {
      viewport = document.createElement('meta');
      viewport.setAttribute('name', 'viewport');
      document.head.appendChild(viewport);
    }
    viewport.setAttribute('content', 'width=device-width, initial-scale=1, user-scalable=yes, maximum-scale=5');

    var article = document.createElement('article');
    article.id = '__mb-reader';

    var titleNode = document.createElement('h1');
    titleNode.textContent = extraction.title;
    article.appendChild(titleNode);

    var wrapper = document.createElement('div');
    wrapper.className = '__mb-reader-body';
    wrapper.appendChild(extraction.node);
    article.appendChild(wrapper);

    document.body.appendChild(article);
    window.scrollTo(0, 0);
    S.active = true;
  }

  try {
    document.onselectstart = null;
    document.oncopy = null;
    document.oncontextmenu = null;
    if (document.body) {
      document.body.onselectstart = null;
      document.body.oncopy = null;
      document.body.oncontextmenu = null;
    }
  } catch (e) {}

  var sheet = document.getElementById('__mb-reader-css');
  if (!sheet) {
    sheet = document.createElement('style');
    sheet.id = '__mb-reader-css';
    document.head.appendChild(sheet);
  }
  sheet.textContent =
    'html,body{background:' + paper + ' !important;margin:0 !important;padding:0 !important;' +
      '-webkit-user-select:text !important;user-select:text !important;-webkit-touch-callout:default !important}' +
    '#__mb-reader, #__mb-reader *{-webkit-user-select:text !important;user-select:text !important;-webkit-touch-callout:default !important}' +
    'body > :not(#__mb-reader){display:none !important}' +
    '#__mb-reader{box-sizing:border-box;width:100%;max-width:680px;margin:0 auto;padding:26px 22px 64px;' +
      'font-family:"Noto Serif SC","Songti SC",Georgia,serif;color:' + body + '}' +
    '#__mb-reader h1{font-size:' + (fontSize + 8) + 'px;line-height:1.55;font-weight:600;' +
      'color:' + title + ';margin:0 0 22px;text-wrap:pretty}' +
    '#__mb-reader .__mb-reader-body{font-size:' + fontSize + 'px;line-height:' + lineHeight + ';' +
      'text-align:justify;color:' + body + '}' +
    '#__mb-reader p{margin:0 0 ' + Math.round(fontSize * 1.3) + 'px}' +
    '#__mb-reader h2,#__mb-reader h3{color:' + title + ';line-height:1.5;margin:1.6em 0 .6em}' +
    '#__mb-reader img{max-width:100%;height:auto;border-radius:10px;display:block;margin:22px auto}' +
    '#__mb-reader a{color:' + accent + ';text-decoration:none}' +
    '#__mb-reader pre,#__mb-reader code{font-family:ui-monospace,Menlo,monospace;font-size:' +
      (fontSize - 3) + 'px}' +
    '#__mb-reader pre{overflow-x:auto;padding:14px;border-radius:10px;background:rgba(128,128,128,.12)}' +
    '#__mb-reader blockquote{margin:1.4em 0;padding-left:16px;border-left:2px solid ' + accent + ';opacity:.85}';

  document.body.setAttribute('style', 'margin:0;background:' + paper + ';font-size:0;-webkit-user-select:text !important;user-select:text !important;');
  var metrics = S.metrics || {};
  return JSON.stringify({ status: 'reader', result: metrics.result || 'complete',
    strategy: metrics.strategy || 'unknown', candidateChars: metrics.candidateChars || 0,
    outputChars: metrics.outputChars || 0, retainedRatio: metrics.retainedRatio || 0,
    paragraphCount: metrics.paragraphCount || 0, imageCount: metrics.imageCount || 0,
    durationMs: metrics.durationMs || 0 });
})(${fontSize}, '${lineHeightRatio}', '${paperBackground}', '${bodyColor}', '${titleColor}', '${accentColor}');`;
}

/** Puts the original document back. */
export const READER_EXIT_SCRIPT: string = `
(function() {
  var S = window.__mbReader;
  if (!S || !S.active) return 'not-reader';
  var sheet = document.getElementById('__mb-reader-css');
  if (sheet) sheet.remove();
  var viewport = document.querySelector('meta[name="viewport"]');
  if (viewport) {
    if (!S.viewportExisted) viewport.remove();
    else if (S.viewportContent === null) viewport.removeAttribute('content');
    else viewport.setAttribute('content', S.viewportContent);
  }
  var reader = document.getElementById('__mb-reader');
  if (reader) reader.remove();
  if (S.bodyStyle === null) document.body.removeAttribute('style');
  else document.body.setAttribute('style', S.bodyStyle);
  if (S.documentHandlers) {
    if (document.onselectstart === null) document.onselectstart = S.documentHandlers.selectstart;
    if (document.oncopy === null) document.oncopy = S.documentHandlers.copy;
    if (document.oncontextmenu === null) document.oncontextmenu = S.documentHandlers.contextmenu;
  }
  if (S.bodyHandlers) {
    if (document.body.onselectstart === null) document.body.onselectstart = S.bodyHandlers.selectstart;
    if (document.body.oncopy === null) document.body.oncopy = S.bodyHandlers.copy;
    if (document.body.oncontextmenu === null) document.body.oncontextmenu = S.bodyHandlers.contextmenu;
  }
  window.scrollTo(0, S.scroll || 0);
  S.active = false;
  return 'restored';
})();`;

/** Extracts the best readable article candidate into a detached, script-free snapshot. */
export const ARTICLE_CAPTURE_SCRIPT: string = `${READER_EXTRACTION_CORE_SCRIPT}
(function() {
  var extraction = window.__zhuoReaderExtract(document);
  var best = extraction.node;
  if (!best) {
    return JSON.stringify({ title: document.title || '', author: '', canonicalUrl: location.href, sourceUrl: location.href,
      html: '', text: '', markdown: '', images: [], readerMetrics: extraction });
  }

  var article = best.cloneNode(true);
  var originalImages = best.querySelectorAll('img');
  var copiedImages = article.querySelectorAll('img');
  var images = [];
  for (var imageIndex = 0; imageIndex < copiedImages.length && imageIndex < originalImages.length; imageIndex++) {
    var source = originalImages[imageIndex].currentSrc || originalImages[imageIndex].src || '';
    if (!/^https?:\\/\\//i.test(source)) continue;
    var path = source.split('?')[0].split('#')[0];
    var extension = (path.match(/\\.([a-zA-Z0-9]+)$/) || [])[1] || 'jpg';
    extension = /^(jpg|jpeg|png|gif|webp|avif|svg)$/i.test(extension) ? extension.toLowerCase() : 'jpg';
    var fileName = 'image-' + imageIndex + '.' + extension;
    copiedImages[imageIndex].setAttribute('src', 'images/' + fileName);
    copiedImages[imageIndex].removeAttribute('srcset');
    copiedImages[imageIndex].removeAttribute('data-src');
    images.push({ index: imageIndex, url: source, fileName: fileName });
  }
  function normalizedText(node) {
    return (node.textContent || '').replace(/\\s+/g, ' ').trim();
  }
  function markdownFor(node) {
    if (!node) return '';
    if (node.nodeType === 3) return (node.nodeValue || '').replace(/\\s+/g, ' ');
    if (node.nodeType !== 1) return '';
    var tag = node.tagName.toLowerCase();
    if (tag === 'img') {
      var imageSource = node.getAttribute('src') || '';
      var imageAlt = (node.getAttribute('alt') || '').replace(/[\\[\\]]/g, '');
      return imageSource ? '![' + imageAlt + '](' + imageSource + ')' : '';
    }
    if (tag === 'pre') {
      var fence = String.fromCharCode(96, 96, 96);
      return '\\n\\n' + fence + '\\n' + (node.textContent || '').trim() + '\\n' + fence + '\\n\\n';
    }
    var childMarkdown = '';
    for (var childIndex = 0; childIndex < node.childNodes.length; childIndex++) {
      childMarkdown += markdownFor(node.childNodes[childIndex]);
    }
    childMarkdown = childMarkdown.trim();
    if (!childMarkdown) return '';
    if (/^h[1-6]$/.test(tag)) {
      return '\\n\\n' + new Array(Number(tag.substring(1)) + 1).join('#') + ' ' + childMarkdown + '\\n\\n';
    }
    if (tag === 'p' || tag === 'section' || tag === 'div') return '\\n\\n' + childMarkdown + '\\n\\n';
    if (tag === 'li') return '\\n- ' + childMarkdown;
    if (tag === 'blockquote') return '\\n\\n> ' + childMarkdown.replace(/\\n/g, '\\n> ') + '\\n\\n';
    if (tag === 'br') return '\\n';
    if (tag === 'strong' || tag === 'b') return '**' + childMarkdown + '**';
    if (tag === 'em' || tag === 'i') return '*' + childMarkdown + '*';
    if (tag === 'a') {
      var link = node.getAttribute('href') || '';
      return link ? '[' + childMarkdown + '](' + link + ')' : childMarkdown;
    }
    return childMarkdown;
  }
  var canonical = document.querySelector('link[rel="canonical"]');
  var authorMeta = document.querySelector(
    'meta[name="author"],meta[property="article:author"],[rel="author"],[itemprop="author"]'
  );
  var author = authorMeta ? (authorMeta.getAttribute('content') || normalizedText(authorMeta)) : '';
  var heading = best.querySelector('h1');
  var title = extraction.title || (heading ? normalizedText(heading) : (document.title || ''));
  var text = normalizedText(article);
  var markdown = markdownFor(article).replace(/\\n{3,}/g, '\\n\\n').trim();
  return JSON.stringify({
    title: title,
    author: author,
    canonicalUrl: canonical && canonical.href ? canonical.href : location.href,
    sourceUrl: location.href,
    html: article.outerHTML || '',
    text: text,
    markdown: markdown,
    images: images,
    readerMetrics: {
      result: extraction.result,
      strategy: extraction.strategy,
      candidateChars: extraction.candidateChars,
      outputChars: extraction.outputChars,
      retainedRatio: extraction.retainedRatio,
      paragraphCount: extraction.paragraphCount,
      imageCount: extraction.imageCount,
      durationMs: extraction.durationMs
    }
  });
})();`;

/** Counts visible text matches while ArkWeb owns native highlighting/navigation. */
export function findCountScript(query: string): string {
  const serialized: string = JSON.stringify(query.trim().toLowerCase());
  return `(function(q) {
  if (!q) return '0';
  var text = (document.body.innerText || '').toLowerCase();
  var count = 0, offset = 0, index = -1;
  while ((index = text.indexOf(q, offset)) >= 0) {
    count += 1;
    offset = index + q.length;
  }
  return String(count);
})(${serialized});`;
}
