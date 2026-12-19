import { spawn } from 'node:child_process';
import { createReadStream, existsSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { fileURLToPath } from 'node:url';
import { handleModelRequest } from './model-proxy.mjs';

const file = (path) => fileURLToPath(new URL(path, import.meta.url));
function asset(primary, legacy) {
  return [file(primary), file(legacy)].find(existsSync);
}

const chibi = (name) => asset(`../Assets/Characters/sparxie/Portraits/Chibi/${name}.png`, `../Assets/${name}.png`);
const png = 'image/png';
const index = [file('./index.html'), 'text/html; charset=utf-8'];
const routes = new Map([
  ['/', index], ['/index.html', index], ['/styles.css', [file('./styles.css'), 'text/css; charset=utf-8']],
  ['/progress.html', [file('./progress.html'), 'text/html; charset=utf-8']],
  ['/progress.css', [file('./progress.css'), 'text/css; charset=utf-8']],
  ['/app.mjs', [file('./app.mjs'), 'text/javascript; charset=utf-8']],
  ['/folder-connection.mjs', [file('./folder-connection.mjs'), 'text/javascript; charset=utf-8']],
  ['/sync-pack.mjs', [file('./sync-pack.mjs'), 'text/javascript; charset=utf-8']],
  ['/web-outbox.mjs', [file('./web-outbox.mjs'), 'text/javascript; charset=utf-8']],
  ['/assets/icon.png', [asset('../Assets/Shared/AppIcon.png', '../Assets/AppIcon.png'), png]],
  ['/assets/happy.png', [chibi('ChibiHappy'), png]], ['/assets/grumpy.png', [chibi('ChibiAngry'), png]],
  ['/assets/uneasy.png', [chibi('ChibiUneasy'), png]], ['/assets/hello.png', [chibi('ChibiStanding'), png]]
]);

const host = '127.0.0.1';
const arguments_ = process.argv.slice(2);
const portIndex = arguments_.indexOf('--port');
const port = portIndex < 0 ? 17642 : Number(arguments_[portIndex + 1]);
if (!Number.isInteger(port) || port < 0 || port > 65535) throw new Error('端口号无效。');

const headers = {
  'Cache-Control': 'no-store',
  'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' blob:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
  'Referrer-Policy': 'no-referrer',
  'X-Content-Type-Options': 'nosniff'
};
const server = createServer((request, response) => {
  if (request.headers.host !== `${host}:${server.address().port}`) {
    response.writeHead(403, headers).end();
    return;
  }
  if (request.method === 'POST' && request.url === '/api/model-reply') {
    void handleModelRequest(request, response, headers, `http://${host}:${server.address().port}`, server.address().port);
    return;
  }
  if (request.method !== 'GET' && request.method !== 'HEAD') {
    response.writeHead(405, { ...headers, Allow: 'GET, HEAD' }).end();
    return;
  }
  const route = routes.get(request.url.split('?')[0]);
  if (!route?.[0]) { response.writeHead(404, headers).end(); return; }
  const [path, type] = route;
  let length;
  try { length = statSync(path).size; }
  catch { response.writeHead(404, headers).end(); return; }
  response.writeHead(200, { ...headers, 'Content-Type': type, 'Content-Length': length });
  if (request.method === 'HEAD') { response.end(); return; }
  const stream = createReadStream(path);
  stream.on('error', () => response.destroy());
  response.on('close', () => stream.destroy());
  stream.pipe(response);
});

server.on('error', (error) => { console.error('无法启动网页预览。', error.message); process.exitCode = 1; });
server.listen(port, host, () => {
  const url = `http://${host}:${server.address().port}/`;
  console.log(`Local: ${url}`);
  if (arguments_.includes('--open')) {
    const command = process.platform === 'win32' ? 'explorer.exe' : process.platform === 'darwin' ? 'open' : 'xdg-open';
    const browser = spawn(command, [url], { detached: true, stdio: 'ignore' });
    browser.on('error', () => console.error('请在浏览器中打开上方地址。'));
    browser.unref();
  }
});

process.once('SIGINT', () => server.close());
process.once('SIGTERM', () => server.close());
