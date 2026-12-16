import { describe, expect, it } from '@ohos/hypium';
import { LoadErrorKind } from '../main/ets/models/BrowserModels';
import {
  classifyLoadError,
  formatServiceError,
  isLoopbackOrLocalUrl
} from '../main/ets/services/LoadErrorClassifier';

class MockServiceError {
  code?: number;
  message?: string;

  constructor(code?: number, message?: string) {
    this.code = code;
    this.message = message;
  }
}

export default function loadErrorClassifierTest(): void {
  describe('Load error classifier', (): void => {
    it('treats TLS handshake errors as SecureConnection online and Offline offline', 0, (): void => {
      const tlsCodes: number[] = [-107, -113, -126, -148];
      for (let i: number = 0; i < tlsCodes.length; i++) {
        const code: number = tlsCodes[i];
        expect(classifyLoadError(code, '', 'https://youdroid.top/', true))
          .assertEqual(LoadErrorKind.SecureConnection);
        expect(classifyLoadError(code, '', 'https://youdroid.top/', false))
          .assertEqual(LoadErrorKind.Offline);
      }
    });

    it('keeps genuine Chromium certificate errors as Certificate even when offline', 0, (): void => {
      const certCodes: number[] = [-200, -202, -207, -215];
      for (let i: number = 0; i < certCodes.length; i++) {
        const code: number = certCodes[i];
        expect(classifyLoadError(code, '', 'https://youdroid.top/', false))
          .assertEqual(LoadErrorKind.Certificate);
      }
    });

    it('distinguishes ssl handshake vs certificate in string fallback', 0, (): void => {
      expect(classifyLoadError(-9999, 'ERR_SSL_PROTOCOL_ERROR', 'https://youdroid.top/', true))
        .assertEqual(LoadErrorKind.SecureConnection);
      expect(classifyLoadError(-9999, 'ssl handshake failed', 'https://youdroid.top/', true))
        .assertEqual(LoadErrorKind.SecureConnection);
      expect(classifyLoadError(-9999, 'certificate untrusted', 'https://youdroid.top/', false))
        .assertEqual(LoadErrorKind.Certificate);
    });

    it('maps connection drop, proxy, and DNS codes accurately', 0, (): void => {
      const offlineCodes: number[] = [-103, -104, -111, -120, -336];
      for (let i: number = 0; i < offlineCodes.length; i++) {
        expect(classifyLoadError(offlineCodes[i], '', 'https://youdroid.top/', true))
          .assertEqual(LoadErrorKind.Offline);
      }
      expect(classifyLoadError(-137, '', 'https://youdroid.top/', true))
        .assertEqual(LoadErrorKind.Dns);
    });

    it('does not override non-network codes or loopback URLs to Offline', 0, (): void => {
      const nonNetworkCodes: number[] = [-6, -20, -300, -310];
      for (let i: number = 0; i < nonNetworkCodes.length; i++) {
        expect(classifyLoadError(nonNetworkCodes[i], '', 'https://youdroid.top/', false))
          .assertEqual(LoadErrorKind.Unknown);
      }
      expect(isLoopbackOrLocalUrl('http://localhost:3000/test')).assertTrue();
      expect(isLoopbackOrLocalUrl('https://youdroid.top/')).assertFalse();
      expect(classifyLoadError(-118, '', 'http://localhost:3000/test', false))
        .assertEqual(LoadErrorKind.Timeout);
    });

    it('formats HarmonyOS business errors without leaking [object Object]', 0, (): void => {
      expect(formatServiceError(new MockServiceError(2300006), true))
        .assertEqual('无法解析服务器地址，请检查网络或代理设置');
      expect(formatServiceError(new MockServiceError(2300007), true))
        .assertEqual('无法连接到服务器，请检查网络连接后重试');
      expect(formatServiceError(new MockServiceError(2300028), true))
        .assertEqual('请求超时，请检查当前网络状况后重试');
      expect(formatServiceError(new MockServiceError(2300035), true))
        .assertEqual('无法建立安全连接，请检查网络或代理设置后重试');
      expect(formatServiceError(new MockServiceError(2300035), false))
        .assertEqual('当前设备似乎未连接到互联网，请检查网络后重试');
      expect(formatServiceError(new MockServiceError(2300060), false))
        .assertEqual('安全证书验证失败，请检查网络环境或系统时间');
      expect(formatServiceError(new MockServiceError(1001502012), true))
        .assertEqual('已取消华为账号登录');

      const emptyObj: MockServiceError = new MockServiceError();
      const emptyFormatted: string = formatServiceError(emptyObj, true);
      expect(emptyFormatted.includes('[object Object]')).assertFalse();
      expect(emptyFormatted).assertEqual('网络请求失败，请稍后重试');

      expect(formatServiceError(new MockServiceError(undefined, '账号密码错误'), true))
        .assertEqual('账号密码错误');
    });
  });
}
