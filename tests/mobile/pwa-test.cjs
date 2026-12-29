'use strict';

// End-to-end verification of mobile/ (iOS Safari PWA) against a local mock GitHub Gist API
// using Chrome DevTools Protocol in iPhone 15 Pro viewport (393x852 @3x, dark & light modes).
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const cp = require('node:child_process');
const os = require('node:os');

const root = path.resolve(__dirname, '../..');
const mobileDir = path.join(root, 'mobile');
const checksDir = path.join(root, 'dist', 'checks');
fs.mkdirSync(checksDir, { recursive: true });

const TOKEN = 'gho_' + 'a'.repeat(36);
const GIST_ID = '0123456789abcdef0123456789abcdef';
const USER = 'e-laniakea';

function loadSampleHtml() {
  const demo = path.join(checksDir, 'Laniakea-demo.html');
  if (fs.existsSync(demo)) return fs.readFileSync(demo, 'utf8');
  return '<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="application-name" content="Laniakea"><title>Laniakea</title></head><body><div class="wrap"><article><h2>Claude</h2><p>5h 剩余 36%</p></article></div></body></html>';
}

function startMockServer() {
  let version = 1;
  let patchCount = 0;
  let lastRequested = 0;
  let gistContent = JSON.stringify({
    v: 2,
    online: true,
    busy: false,
    updatedAt: Date.now() - 60_000,
    heartbeatAt: Date.now(),
    requested: 0,
    done: 0,
    result: 'ok',
    html: loadSampleHtml()
  });

  const mime = {
    '.html': 'text/html; charset=utf-8',
    '.json': 'application/json; charset=utf-8',
    '.js': 'application/javascript; charset=utf-8',
    '.png': 'image/png'
  };

  const server = http.createServer((req, res) => {
    const u = new URL(req.url, 'http://127.0.0.1');
    // CORS headers matching real GitHub API
    res.setHeader('Access-Control-Allow-Origin', '*');
    res.setHeader('Access-Control-Allow-Headers', 'Authorization, Accept, Content-Type, If-None-Match, X-GitHub-Api-Version');
    res.setHeader('Access-Control-Allow-Methods', 'GET, POST, PATCH, OPTIONS');
    res.setHeader('Access-Control-Expose-Headers', 'ETag');
    if (req.method === 'OPTIONS') { res.writeHead(204); res.end(); return; }

    // Mock GitHub API endpoints
    if (u.pathname === '/user' || u.pathname.startsWith('/gists')) {
      if (req.headers.authorization !== 'Bearer ' + TOKEN) {
        res.writeHead(401, { 'Content-Type': 'application/json' });
        res.end('{"message":"Bad credentials"}');
        return;
      }
      const etag = `"v${version}"`;
      if (req.method === 'GET' && u.pathname === '/user') {
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ login: USER }));
        return;
      }
      if (req.method === 'GET' && u.pathname === '/gists') {
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify([{ id: GIST_ID, files: { 'laniakea-sync.json': { filename: 'laniakea-sync.json' } } }]));
        return;
      }
      if (req.method === 'GET' && u.pathname === '/gists/' + GIST_ID) {
        if (req.headers['if-none-match'] === etag) {
          res.writeHead(304, { ETag: etag });
          res.end();
          return;
        }
        res.writeHead(200, { 'Content-Type': 'application/json', ETag: etag });
        res.end(JSON.stringify({ id: GIST_ID, files: { 'laniakea-sync.json': { content: gistContent } } }));
        return;
      }
      if (req.method === 'PATCH' && u.pathname === '/gists/' + GIST_ID) {
        let body = '';
        req.on('data', c => body += c);
        req.on('end', () => {
          const parsed = JSON.parse(body);
          gistContent = parsed.files['laniakea-sync.json'].content;
          const inner = JSON.parse(gistContent);
          lastRequested = inner.requested || 0;
          patchCount++;
          version++;
          res.writeHead(200, { 'Content-Type': 'application/json', ETag: `"v${version}"` });
          res.end(JSON.stringify({ id: GIST_ID, files: { 'laniakea-sync.json': { content: gistContent } } }));
        });
        return;
      }
      res.writeHead(404); res.end('{}'); return;
    }

    // Static mobile/ files
    const rel = u.pathname === '/' ? 'index.html' : u.pathname.replace(/^\/+/, '');
    const file = path.join(mobileDir, rel);
    if (!file.startsWith(mobileDir) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
      res.writeHead(404); res.end('Not found'); return;
    }
    res.writeHead(200, { 'Content-Type': mime[path.extname(file)] || 'application/octet-stream' });
    fs.createReadStream(file).pipe(res);
  });

  return new Promise(resolve => {
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address();
      resolve({
        base: `http://127.0.0.1:${port}`,
        stats: () => ({ patchCount, lastRequested }),
        close: () => new Promise(r => server.close(r))
      });
    });
  });
}

function findChrome() {
  const candidates = [
    process.env.CHROME,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'
  ].filter(Boolean);
  return candidates.find(p => fs.existsSync(p));
}

async function waitForWsUrl(port) {
  for (let i = 0; i < 120; i++) {
    try {
      const list = await fetch(`http://127.0.0.1:${port}/json/list`).then(r => r.json());
      const page = list.find(t => t.type === 'page' && t.webSocketDebuggerUrl);
      if (page) return page.webSocketDebuggerUrl;
    } catch {}
    await new Promise(r => setTimeout(r, 250));
  }
  throw new Error('Chrome DevTools websocket did not appear');
}

function connectCdp(wsUrl) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(wsUrl);
    let nextId = 1;
    const pending = new Map();
    const errors = [];
    ws.addEventListener('open', () => resolve({
      send(method, params = {}) {
        const id = nextId++;
        return new Promise((res, rej) => {
          pending.set(id, { res, rej });
          ws.send(JSON.stringify({ id, method, params }));
        });
      },
      errors,
      close() { ws.close(); }
    }));
    ws.addEventListener('error', reject);
    ws.addEventListener('message', ev => {
      const msg = JSON.parse(String(ev.data));
      if (msg.id && pending.has(msg.id)) {
        const { res, rej } = pending.get(msg.id);
        pending.delete(msg.id);
        if (msg.error) rej(new Error(msg.error.message));
        else res(msg.result);
      } else if (msg.method === 'Runtime.exceptionThrown') {
        errors.push(msg.params.exceptionDetails?.text || 'Runtime error');
      }
    });
  });
}

async function main() {
  // 1. Always validate static files & manifest offline
  const html = fs.readFileSync(path.join(mobileDir, 'index.html'), 'utf8');
  const manifest = JSON.parse(fs.readFileSync(path.join(mobileDir, 'manifest.json'), 'utf8'));
  assert.equal(manifest.display, 'standalone');
  assert.ok(html.includes('apple-mobile-web-app-capable'));
  assert.ok(html.includes('attachShadow'));
  assert.ok(fs.existsSync(path.join(mobileDir, 'icon.png')));
  assert.ok(fs.existsSync(path.join(mobileDir, 'sw.js')));

  const chrome = findChrome();
  if (!chrome) {
    console.log('OK  iOS PWA static files & manifest verified (Chrome not found for live render)');
    return;
  }

  const mock = await startMockServer();
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'laniakea-iphone-'));
  const dbgPort = 19222 + Math.floor(Math.random() * 500);
  const proc = cp.spawn(chrome, [
    '--headless=new', '--no-sandbox', '--disable-gpu', '--disable-extensions',
    '--no-first-run', '--no-default-browser-check',
    `--remote-debugging-port=${dbgPort}`,
    `--user-data-dir=${profile}`,
    'about:blank'
  ], { stdio: 'ignore', windowsHide: true });

  let cdp = null;
  try {
    const wsUrl = await waitForWsUrl(dbgPort);
    cdp = await connectCdp(wsUrl);
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Emulation.setDeviceMetricsOverride', {
      width: 393, height: 852, deviceScaleFactor: 3, mobile: true
    });
    await cdp.send('Emulation.setUserAgentOverride', {
      userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.2 Mobile/15E148 Safari/604.1',
      platform: 'iPhone'
    });

    async function evalJs(expr) {
      const r = await cdp.send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
      if (r.exceptionDetails) throw new Error('JS exception: ' + JSON.stringify(r.exceptionDetails));
      return r.result.value;
    }
    async function shot(name) {
      const { data } = await cdp.send('Page.captureScreenshot', { format: 'png' });
      fs.writeFileSync(path.join(checksDir, name), Buffer.from(data, 'base64'));
    }

    // 2. Test Login screen (iPhone 15 Pro Dark & Light)
    const loginUrl = `${mock.base}/?api=${encodeURIComponent(mock.base)}`;
    await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: 'dark' }] });
    await cdp.send('Page.navigate', { url: loginUrl });
    await new Promise(r => setTimeout(r, 450));
    assert.equal(await evalJs('!document.getElementById("loginView").classList.contains("hidden")'), true, 'Login view visible');
    await shot('iphone-login-dark.png');

    await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: 'light' }] });
    await new Promise(r => setTimeout(r, 200));
    await shot('iphone-login-light.png');

    // 3. Test QR Quick-Link (#gh=<gistId>.<token>) auto-login + URL hash strip + live render
    const quickUrl = `${mock.base}/?api=${encodeURIComponent(mock.base)}#gh=${GIST_ID}.${TOKEN}`;
    await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: 'dark' }] });
    await cdp.send('Page.navigate', { url: quickUrl });
    await new Promise(r => setTimeout(r, 900));

    const state = await evalJs(`({
      hash: location.hash,
      appVisible: !document.getElementById("appView").classList.contains("hidden"),
      user: document.getElementById("userBadge").textContent,
      status: document.getElementById("statusText").textContent,
      iosHintVisible: !document.getElementById("iosHint").classList.contains("hidden"),
      boardVisible: !document.getElementById("boardHost").classList.contains("hidden"),
      shadowArticles: document.getElementById("boardHost").shadowRoot.querySelectorAll("article").length,
      hasScript: document.getElementById("boardHost").shadowRoot.querySelectorAll("script").length,
      rect: (() => { const r = document.getElementById("boardHost").getBoundingClientRect(); return { w: Math.round(r.width), h: Math.round(r.height) }; })()
    })`);
    assert.equal(state.hash, '', 'Token hash must be stripped from URL bar');
    assert.equal(state.appVisible, true, 'App view must open after QR quick-link');
    assert.ok(state.user.includes('@' + USER), 'Username badge rendered');
    assert.ok(state.status.includes('电脑在线'), 'Online status rendered');
    assert.equal(state.iosHintVisible, true, 'iOS Safari Add-to-Home-Screen hint rendered');
    assert.equal(state.boardVisible, true, 'Sanitized shadow board visible');
    assert.ok(state.shadowArticles >= 3, 'Expected multi-platform cards rendered, got ' + state.shadowArticles);
    assert.equal(state.hasScript, 0, 'Zero script tags inside rendered board');
    assert.ok(state.rect.w >= 390 && state.rect.h >= 500, 'Board host must fill viewport, got ' + JSON.stringify(state.rect));
    await shot('iphone-board-dark.png');

    // Light mode dashboard on iPhone 15 Pro
    await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: 'light' }] });
    await new Promise(r => setTimeout(r, 350));
    await shot('iphone-board-light.png');

    // 4. Click "刷新" button -> verify real GitHub Gist PATCH with requested > 0
    await evalJs('document.getElementById("refreshBtn").click()');
    await new Promise(r => setTimeout(r, 600));
    const st = mock.stats();
    assert.equal(st.patchCount, 1, 'Clicking refresh must issue PATCH /gists/{id}');
    assert.ok(st.lastRequested > 0, 'PATCH payload must include requested timestamp');
    const afterStatus = await evalJs('document.getElementById("statusText").textContent');
    assert.ok(afterStatus.includes('已请求刷新'), 'UI must reflect pending remote refresh');
    assert.equal(cdp.errors.length, 0, 'Zero runtime JS errors: ' + cdp.errors.join('; '));

    console.log('OK  iPhone 15 Pro (iOS Safari PWA): login, QR hash-strip, dark/light render, sandboxed board & PATCH remote refresh');
  } finally {
    if (cdp) cdp.close();
    try { proc.kill(); } catch {}
    await mock.close();
    setTimeout(() => { try { fs.rmSync(profile, { recursive: true, force: true }); } catch {} }, 400);
  }
}

main().catch(err => { console.error(err); process.exit(1); });
