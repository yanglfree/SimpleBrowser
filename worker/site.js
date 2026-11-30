/**
 * Landing-site worker.
 *
 * The site itself is a static bundle in `web/`. Large desktop artifacts cannot live there:
 * Workers static assets reject any single file above 25 MiB, and a self-contained Windows build
 * is ~53 MiB. Those files are stored in the `zhuobrowser-desktop-artifacts` R2 bucket under a
 * `downloads/` key and streamed here, so the public URL stays `/<key>` on the site's own domain.
 *
 * Publishing a new artifact:
 *   npx wrangler r2 object put "zhuobrowser-desktop-artifacts/downloads/<file>" \
 *     --file <path> --content-type <mime> --cache-control "public, max-age=3600"
 * Anything not found in R2 falls through to the static assets, so small files can stay in `web/`.
 */

const DOWNLOAD_PREFIX = '/downloads/';

const CONTENT_TYPES = {
  '.zip': 'application/zip',
  '.dmg': 'application/x-apple-diskimage',
  '.exe': 'application/vnd.microsoft.portable-executable',
  '.msix': 'application/msix',
  '.pkg': 'application/octet-stream',
};

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if ((request.method === 'GET' || request.method === 'HEAD') && url.pathname.startsWith(DOWNLOAD_PREFIX)) {
      const object = await env.ARTIFACTS.get(url.pathname.slice(1));
      if (object) {
        const fileName = url.pathname.slice(url.pathname.lastIndexOf('/') + 1);
        const extension = fileName.slice(fileName.lastIndexOf('.')).toLowerCase();
        const headers = new Headers();
        object.writeHttpMetadata(headers);
        headers.set('etag', object.httpEtag);
        headers.set('content-length', String(object.size));
        headers.set('cache-control', 'public, max-age=3600');
        headers.set('x-content-type-options', 'nosniff');
        headers.set(
          'content-type',
          CONTENT_TYPES[extension] || headers.get('content-type') || 'application/octet-stream',
        );
        headers.set('content-disposition', `attachment; filename="${fileName}"`);
        return new Response(request.method === 'HEAD' ? null : object.body, { headers });
      }
    }

    return env.ASSETS.fetch(request);
  },
};
