import { createServer } from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize, sep } from 'node:path';

const types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.bin': 'application/octet-stream',
  '.32bit': 'application/octet-stream',
  '.gefs': 'application/octet-stream',
};

/** Serve a directory on an ephemeral loopback port. */
export async function startServer(root) {
  const server = createServer(async (request, response) => {
    try {
      const url = new URL(request.url ?? '/', 'http://127.0.0.1');
      let path = decodeURIComponent(url.pathname);
      if (path.endsWith('/')) path += 'index.html';
      const full = normalize(join(root, path));
      if (full !== root && !full.startsWith(root + sep)) {
        response.writeHead(403).end('forbidden');
        return;
      }
      if (await stat(full).then((s) => s.isDirectory(), () => false)) {
        response.writeHead(302, { location: path.replace(/\/?$/, '/') }).end();
        return;
      }
      const body = await readFile(full);
      response.writeHead(200, {
        'content-type': types[extname(full)] ?? 'application/octet-stream',
        'content-length': body.length,
        'cache-control': 'no-store',
      });
      response.end(body);
    } catch {
      response.writeHead(404).end('not found');
    }
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  return {
    url: `http://127.0.0.1:${address.port}/`,
    close: () => new Promise((resolve) => server.close(resolve)),
  };
}
