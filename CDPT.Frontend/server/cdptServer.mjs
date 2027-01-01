#!/usr/bin/env node
/**
 * Dependency-free production server for the built CDPT frontend.
 * Serves the SPA and proxies REST + SignalR websocket traffic to the two APIs.
 */
import http from 'node:http';
import net from 'node:net';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const serverDir = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(serverDir, '..');
const host = process.env.CDPT_FRONTEND_HOST || '127.0.0.1';
const port = Number(process.env.CDPT_FRONTEND_PORT || 5173);
const proxies = [
  { prefix: '/execution-api', target: process.env.CDPT_EXECUTION_API || 'http://127.0.0.1:5215' },
  { prefix: '/authoring-api', target: process.env.CDPT_AUTHORING_API || 'http://127.0.0.1:5225' }
];
const mime = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.ico': 'image/x-icon',
  '.woff': 'font/woff',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.map': 'application/json; charset=utf-8'
};

function proxyFor(url) {
  return proxies.find((proxy) => url.pathname === proxy.prefix || url.pathname.startsWith(proxy.prefix + '/'));
}
function targetUrl(proxy, url) {
  const relativePath = url.pathname.slice(proxy.prefix.length) || '/';
  return new URL(relativePath + url.search, proxy.target);
}

function serveStatic(req, res, pathname) {
  let decoded;
  try { decoded = decodeURIComponent(pathname); } catch { res.writeHead(400); res.end('Bad Request'); return; }
  const requested = decoded === '/' ? '/index.html' : decoded;
  let file = path.resolve(root, '.' + requested);
  if (file !== root && !file.startsWith(root + path.sep)) { res.writeHead(403); res.end('Forbidden'); return; }
  if (!fs.existsSync(file) || !fs.statSync(file).isFile()) file = path.join(root, 'index.html');
  if (!fs.existsSync(file)) { res.writeHead(404); res.end('Not Found'); return; }
  const headers = {
    'Content-Type': mime[path.extname(file).toLowerCase()] || 'application/octet-stream',
    'Content-Length': fs.statSync(file).size,
    'Cache-Control': path.basename(file) === 'index.html' ? 'no-cache' : 'public, max-age=31536000, immutable'
  };
  res.writeHead(200, headers);
  if (req.method === 'HEAD') { res.end(); return; }
  fs.createReadStream(file).on('error', () => res.destroy()).pipe(res);
}

const server = http.createServer((req, res) => {
  const url = new URL(req.url || '/', `http://${req.headers.host || 'localhost'}`);
  if (url.pathname === '/health' && (req.method === 'GET' || req.method === 'HEAD')) {
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ status: 'ok', service: 'cdpt-frontend' }));
    return;
  }
  const proxy = proxyFor(url);
  if (proxy) {
    const target = targetUrl(proxy, url);
    const headers = { ...req.headers, host: target.host };
    const upstream = http.request(target, { method: req.method, headers }, (response) => {
      res.writeHead(response.statusCode || 502, response.headers);
      response.pipe(res);
    });
    upstream.on('error', () => {
      if (!res.headersSent) res.writeHead(502, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ error: 'CDPT backend is unavailable.' }));
    });
    req.pipe(upstream);
    return;
  }
  if (req.method !== 'GET' && req.method !== 'HEAD') { res.writeHead(405); res.end('Method Not Allowed'); return; }
  serveStatic(req, res, url.pathname);
});

server.on('upgrade', (req, socket, head) => {
  let url;
  try { url = new URL(req.url || '/', `http://${req.headers.host || 'localhost'}`); } catch { socket.destroy(); return; }
  const proxy = proxyFor(url);
  if (!proxy) { socket.write('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n'); socket.destroy(); return; }
  const target = targetUrl(proxy, url);
  const upstream = net.connect({ host: target.hostname, port: Number(target.port || 80) });
  const reject = () => { if (!socket.destroyed) { socket.write('HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n'); socket.destroy(); } };
  upstream.on('connect', () => {
    const headers = [];
    for (let i = 0; i < req.rawHeaders.length; i += 2) {
      const name = req.rawHeaders[i];
      const value = req.rawHeaders[i + 1];
      if (name.toLowerCase() === 'host') headers.push(`${name}: ${target.host}`);
      else headers.push(`${name}: ${value}`);
    }
    upstream.write(`${req.method} ${target.pathname}${target.search} HTTP/${req.httpVersion}\r\n${headers.join('\r\n')}\r\n\r\n`);
    if (head?.length) upstream.write(head);
    upstream.pipe(socket);
    socket.pipe(upstream);
  });
  upstream.on('error', reject);
  socket.on('error', () => upstream.destroy());
});

server.listen(port, host, () => {
  console.log(`[CDPT frontend] http://${host}:${port} serving ${root}`);
  for (const proxy of proxies) console.log(`[CDPT frontend] ${proxy.prefix} -> ${proxy.target}`);
});
for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => server.close(() => process.exit(0)));
}
