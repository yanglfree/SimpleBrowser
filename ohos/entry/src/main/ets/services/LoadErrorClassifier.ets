import { LoadErrorKind } from '../models/BrowserModels';

interface ErrorLike {
  code?: number;
  message?: string;
}

const HUAWEI_ID_CANCEL_CODE: number = 1001502012;

export function isLoopbackOrLocalUrl(url: string): boolean {
  const trimmed: string = url.trim().toLowerCase();
  if (trimmed.length === 0) {
    return false;
  }
  if (trimmed.startsWith('file://') || trimmed.startsWith('resource://')) {
    return true;
  }
  const schemeIdx: number = trimmed.indexOf('://');
  if (schemeIdx < 0) {
    return false;
  }
  const afterScheme: string = trimmed.substring(schemeIdx + 3);
  const slashIdx: number = afterScheme.indexOf('/');
  const queryIdx: number = afterScheme.indexOf('?');
  const hashIdx: number = afterScheme.indexOf('#');
  let authorityEnd: number = afterScheme.length;
  if (slashIdx >= 0 && slashIdx < authorityEnd) {
    authorityEnd = slashIdx;
  }
  if (queryIdx >= 0 && queryIdx < authorityEnd) {
    authorityEnd = queryIdx;
  }
  if (hashIdx >= 0 && hashIdx < authorityEnd) {
    authorityEnd = hashIdx;
  }
  const authority: string = afterScheme.substring(0, authorityEnd);
  let host: string = authority;
  if (authority.startsWith('[')) {
    const closeBracket: number = authority.indexOf(']');
    if (closeBracket >= 0) {
      host = authority.substring(0, closeBracket + 1);
    }
  } else {
    const colonIdx: number = authority.indexOf(':');
    if (colonIdx >= 0) {
      host = authority.substring(0, colonIdx);
    }
  }
  return host === 'localhost' ||
    host === '127.0.0.1' ||
    host === '0.0.0.0' ||
    host === '::1' ||
    host === '[::1]';
}

export function classifyLoadError(
  code: number,
  message: string,
  url: string = '',
  isNetworkAvailable?: boolean
): LoadErrorKind {
  const value: string = message.toLowerCase();

  // 1. Genuine Chromium server certificate errors (by code or explicit cert string)
  // must never be masked by offline state.
  if ((code >= -217 && code <= -200) ||
    value.includes('certificate') ||
    value.includes('err_cert_')) {
    return LoadErrorKind.Certificate;
  }

  // 2. Non-network errors must not be overridden when the device happens to be offline.
  if (code === -300 || code === -301 || code === -302 ||
    code === -6 || code === -20 || code === -22 || code === -27 || code === -310) {
    return LoadErrorKind.Unknown;
  }

  // 3. Whole-machine offline override for network-dependent failures.
  if (isNetworkAvailable === false && !isLoopbackOrLocalUrl(url)) {
    return LoadErrorKind.Offline;
  }

  // 4. TLS handshake / protocol failures are transport issues, not invalid certificates.
  if (code === -107 || code === -113 || code === -126 ||
    code === -148 || code === -156 || code === -181) {
    return LoadErrorKind.SecureConnection;
  }

  // 5. DNS lookup failures.
  if (code === -105 || code === -137 || code === -803) {
    return LoadErrorKind.Dns;
  }

  // 6. Timeouts.
  if (code === -7 || code === -118) {
    return LoadErrorKind.Timeout;
  }

  // 7. Offline / connection drop / proxy failures.
  if (code === -106 || code === -21 || code === -100 || code === -101 ||
    code === -102 || code === -103 || code === -104 || code === -108 ||
    code === -109 || code === -111 || code === -120 || code === -121 ||
    code === -130 || code === -138 || code === -324 || code === -336) {
    return LoadErrorKind.Offline;
  }

  // 8. Message string fallback for codes outside known Chromium ranges.
  if (value.includes('ssl') || value.includes('tls')) {
    return LoadErrorKind.SecureConnection;
  }
  if (value.includes('dns') || value.includes('resolve')) {
    return LoadErrorKind.Dns;
  }
  if (value.includes('timeout') || value.includes('timed out') || value.includes('超时')) {
    return LoadErrorKind.Timeout;
  }
  if (value.includes('offline') || value.includes('network') || value.includes('internet') ||
    value.includes('proxy') || value.includes('tunnel') ||
    value.includes('网络') || value.includes('断网') || value.includes('离线') ||
    value.includes('无法连接') || value.includes('连接失败')) {
    return LoadErrorKind.Offline;
  }

  return LoadErrorKind.Unknown;
}

export function formatServiceError(error: Object, isNetworkAvailable?: boolean): string {
  let code: number | undefined = undefined;
  let message: string = '';

  if (typeof error === 'string') {
    message = error.trim();
  } else if (typeof error === 'object' && error !== null) {
    const errObj: ErrorLike = error as ErrorLike;
    if (typeof errObj.code === 'number') {
      code = errObj.code;
    }
    if (typeof errObj.message === 'string') {
      message = errObj.message.trim();
    }
  }

  if (code === HUAWEI_ID_CANCEL_CODE) {
    return '已取消华为账号登录';
  }

  if (code === 2300005 || code === 2300006) {
    if (isNetworkAvailable === false) {
      return '当前设备似乎未连接到互联网，请检查网络后重试';
    }
    return '无法解析服务器地址，请检查网络或代理设置';
  }
  if (code === 2300007) {
    if (isNetworkAvailable === false) {
      return '当前设备似乎未连接到互联网，请检查网络后重试';
    }
    return '无法连接到服务器，请检查网络连接后重试';
  }
  if (code === 2300028) {
    if (isNetworkAvailable === false) {
      return '当前设备似乎未连接到互联网，请检查网络后重试';
    }
    return '请求超时，请检查当前网络状况后重试';
  }
  if (code === 2300035 || code === 2300052 || code === 2300056) {
    if (isNetworkAvailable === false) {
      return '当前设备似乎未连接到互联网，请检查网络后重试';
    }
    return '无法建立安全连接，请检查网络或代理设置后重试';
  }
  if (code === 2300060) {
    return '安全证书验证失败，请检查网络环境或系统时间';
  }

  const lower: string = message.toLowerCase();
  const looksLikeNetworkError: boolean = (code !== undefined && code >= 2300000) ||
    lower.includes('timeout') || lower.includes('timed out') ||
    lower.includes('resolve') || lower.includes('dns') ||
    lower.includes('ssl') || lower.includes('tls') ||
    lower.includes('offline') || lower.includes('network') ||
    lower.includes('connection') || lower.includes('socket');

  if (isNetworkAvailable === false && looksLikeNetworkError) {
    return '当前设备似乎未连接到互联网，请检查网络后重试';
  }

  if (message.length > 0 && message !== '[object Object]') {
    if (lower.includes('timed out') || lower.includes('timeout')) {
      return '请求超时，请检查当前网络状况后重试';
    }
    if (lower.includes('could not resolve') || lower.includes('couldn\'t resolve') || lower.includes('dns')) {
      return '无法解析服务器地址，请检查网络设置后重试';
    }
    if (lower.includes('ssl') || lower.includes('tls')) {
      return '无法建立安全连接，请检查网络或代理设置后重试';
    }
    if (lower.includes('offline') || lower.includes('network') || lower.includes('connection')) {
      return '网络连接异常，请检查网络后重试';
    }
    return message;
  }

  if (code !== undefined && code !== 0) {
    return `网络请求失败，请稍后重试 (${code})`;
  }
  return '网络请求失败，请稍后重试';
}
