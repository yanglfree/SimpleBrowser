import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, '..', '..', '..');

const read = (relative) => readFile(path.join(repoRoot, relative), 'utf8');

/**
 * The Worker and the shared spec must agree on the scoped-sync surface. These are source-level
 * contract checks: the Worker is deployed separately, so a silent scope removal here would make
 * every client's extension sync fail with a 400 only after deployment.
 */
test('sync v3 accepts the extensions scope', async () => {
  const source = await read('cloudflare/auth-service/src/sync-v3.ts');
  const match = source.match(/const VALID_SCOPES = new Set\(\[([^\]]*)\]\)/);
  assert.ok(match, 'VALID_SCOPES declaration is missing');

  const scopes = match[1]
    .split(',')
    .map((value) => value.trim().replace(/^['"]|['"]$/g, ''))
    .filter(Boolean);

  assert.deepEqual(scopes.sort(), ['articles_meta', 'bookmarks', 'extensions', 'settings', 'site_controls']);
});

test('pull defaults stay backwards compatible', async () => {
  const source = await read('cloudflare/auth-service/src/sync-v3.ts');
  assert.match(source, /bookmarks,settings,site_controls,device_tabs/);
});

test('the shared spec declares the extension sync contract', async () => {
  const spec = await read('core/spec/sync-models.ts');
  assert.match(spec, /\|\s*'extensions'/);
  for (const name of ['SyncExtensionRecord', 'SyncExtensionTombstone', 'SyncExtensionsScopePayload']) {
    assert.ok(spec.includes(`export interface ${name}`), `${name} is missing from the shared spec`);
  }

  // Both clients must be able to derive the same cross-device identity.
  const policy = await read('core/src/sync-policy.mjs');
  assert.match(policy, /export function extensionFingerprint/);
  assert.match(policy, /export function mergeExtensionSync/);
});
