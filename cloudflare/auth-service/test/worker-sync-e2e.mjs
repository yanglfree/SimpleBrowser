#!/usr/bin/env node
/**
 * End-to-end check of the scoped-sync Worker against a *running local instance*.
 *
 * Prereqs (from this folder):
 *   npm install --legacy-peer-deps
 *   npx wrangler d1 migrations apply zhuobrowser-auth-db --local
 *   npx wrangler dev --local --ip 127.0.0.1 --port 8787 --compatibility-date 2026-05-03
 *   node test/worker-sync-e2e.mjs
 *
 * The compatibility-date override is only needed while the bundled workerd binary is older than
 * the repo's configured date; production deploys use wrangler.jsonc as-is.
 *
 * This complements test/sync-scopes.test.mjs (static allow-list check): it registers a user,
 * pushes/pulls the `extensions` scope through the real handler + local D1, exercises the CAS
 * conflict path, and proves another device observes both records.
 */
const base = process.env.WORKER_BASE || 'http://127.0.0.1:8787';
const email = `sync-e2e-${Date.now()}@example.com`;
const password = 'Smoke!Pass123';

async function request(method, path, body, token) {
  const response = await fetch(base + path, {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await response.text();
  let json;
  try {
    json = JSON.parse(text);
  } catch {
    json = text;
  }
  return { status: response.status, json };
}

const checks = [];
function check(name, ok, detail) {
  checks.push({ name, ok, detail });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' — ' + detail : ''}`);
}

const record = {
  id: 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa',
  name: 'Dark Reader',
  version: '4.9.1',
  source: 'unpacked',
  enabled: true,
  pinnedToToolbar: true,
  allowInPrivate: false,
  hostAccess: 'on_all_sites',
  allowedHosts: [],
  blockedHosts: [],
  fingerprint: '6de57237a53d1341',
  installedAt: 1760000000000,
  updatedAt: 1760000100000,
};

const payload = { extensions: [record], tombstones: [], updatedAt: 1760000100000 };

const register = await request('POST', '/api/auth/register', {
  email,
  password,
  displayName: 'Sync E2E',
});
check(
  'register',
  (register.status === 200 || register.status === 201) && Boolean(register.json?.token),
  `status ${register.status}`
);
const token = register.json?.token;
if (!token) {
  console.log(JSON.stringify(register.json));
  process.exit(1);
}

const push1 = await request(
  'POST',
  '/api/sync/v3/push',
  {
    deviceId: 'e2e-windows',
    deviceName: 'Windows E2E',
    platform: 'windows',
    scopes: { extensions: { baseVersion: 0, encryptionMode: 'none', payload } },
  },
  token
);
check(
  'push extensions v1',
  push1.status === 200 && push1.json?.appliedScopes?.extensions?.version === 1,
  `status ${push1.status} ${JSON.stringify(push1.json?.appliedScopes)}`
);

const pull = await request('GET', '/api/sync/v3/pull?scopes=extensions&excludeDeviceId=e2e-mac', undefined, token);
const pulled = pull.json?.scopes?.extensions;
check(
  'pull returns the extension record',
  pull.status === 200 &&
    pulled?.version === 1 &&
    pulled?.payload?.extensions?.[0]?.id === record.id &&
    pulled?.payload?.extensions?.[0]?.fingerprint === record.fingerprint,
  `status ${pull.status} version ${pulled?.version}`
);
check(
  'pull echoes the payload unchanged',
  JSON.stringify(pulled?.payload) === JSON.stringify(payload),
  JSON.stringify(pulled?.payload)?.slice(0, 120)
);

const conflict = await request(
  'POST',
  '/api/sync/v3/push',
  {
    deviceId: 'e2e-windows',
    deviceName: 'Windows E2E',
    platform: 'windows',
    scopes: { extensions: { baseVersion: 0, encryptionMode: 'none', payload } },
  },
  token
);
check(
  'stale baseVersion conflicts with current payload',
  conflict.status === 409 &&
    conflict.json?.conflicts?.[0]?.scope === 'extensions' &&
    conflict.json?.conflicts?.[0]?.currentVersion === 1 &&
    conflict.json?.conflicts?.[0]?.currentPayload?.extensions?.[0]?.id === record.id,
  `status ${conflict.status}`
);

const second = {
  ...record,
  id: 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb',
  name: 'Only On Mac',
  version: '1.0.0',
  fingerprint: 'aaaa1111bbbb2222',
  updatedAt: 1760000200000,
};
const push2 = await request(
  'POST',
  '/api/sync/v3/push',
  {
    deviceId: 'e2e-mac',
    deviceName: 'Mac E2E',
    platform: 'macos',
    scopes: {
      extensions: {
        baseVersion: 1,
        encryptionMode: 'none',
        payload: { extensions: [record, second], tombstones: [], updatedAt: 1760000200000 },
      },
    },
  },
  token
);
check(
  'second device pushes merged payload as v2',
  push2.status === 200 && push2.json?.appliedScopes?.extensions?.version === 2,
  `status ${push2.status} version ${push2.json?.appliedScopes?.extensions?.version}`
);

const pull2 = await request('GET', '/api/sync/v3/pull?scopes=extensions', undefined, token);
check(
  'both records are visible to a third device',
  pull2.json?.scopes?.extensions?.version === 2 &&
    pull2.json?.scopes?.extensions?.payload?.extensions?.length === 2,
  `count ${pull2.json?.scopes?.extensions?.payload?.extensions?.length}`
);

const unknown = await request(
  'POST',
  '/api/sync/v3/push',
  {
    deviceId: 'e2e-windows',
    deviceName: 'Windows E2E',
    platform: 'windows',
    scopes: { warehouse: { baseVersion: 0, encryptionMode: 'none', payload: { x: 1 } } },
  },
  token
);
check(
  'unknown scopes are ignored without failing the request',
  unknown.status === 200 && !unknown.json?.appliedScopes?.warehouse,
  `status ${unknown.status}`
);

const failed = checks.filter((item) => !item.ok);
console.log(`\n${checks.length - failed.length}/${checks.length} checks passed`);
process.exit(failed.length === 0 ? 0 : 1);
