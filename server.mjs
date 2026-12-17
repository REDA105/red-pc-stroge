import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { spawn, execFile } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const PORT = Number(process.env.RED_PC_PORT || 47891);
const HOST = '127.0.0.1';
const PUBLIC_DIR = path.join(__dirname, 'public');
const HELPER_EXE = path.join(__dirname, 'native', 'redpc-helper.exe');
const SCAN_CACHE_FILE = path.join(os.tmpdir(), 'red_pc_stroge_scan_cache.json');

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.mjs': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.gif': 'image/gif',
  '.bmp': 'image/bmp',
  '.ico': 'image/x-icon',
};

const IMAGE_THUMB_EXTS = new Set(['.jpg', '.jpeg', '.png', '.webp', '.gif', '.bmp', '.svg', '.ico']);

// In-memory state for active scan & cached results
let activeScanProc = null;
let activeScanRoot = null;
let lastProgress = null;
let scanData = null; // Full parsed scan result
let dirLookupLower = new Map(); // normalized lowercase path -> node
const sseClients = new Set();

function broadcastSSE(event, payload) {
  const data = `event: ${event}\ndata: ${JSON.stringify(payload)}\n\n`;
  for (const res of sseClients) {
    try {
      res.write(data);
    } catch {
      sseClients.delete(res);
    }
  }
}

function runHelper(args, timeoutMs = 120000) {
  return new Promise((resolve, reject) => {
    execFile(HELPER_EXE, args, {
      encoding: 'utf8',
      maxBuffer: 64 * 1024 * 1024,
      timeout: timeoutMs,
      windowsHide: true,
    }, (err, stdout, stderr) => {
      const out = (stdout || '').trim();
      if (out) {
        const lines = out.split(/\r?\n/).filter(Boolean);
        const lastLine = lines[lines.length - 1];
        try {
          resolve(JSON.parse(lastLine));
          return;
        } catch {
          // fall through
        }
      }
      if (err) {
        reject(new Error(stderr?.trim() || err.message || 'Helper çalıştırılamadı'));
        return;
      }
      reject(new Error('Geçersiz yardımcı yanıtı'));
    });
  });
}

function normalizePathKey(p) {
  if (!p) return '';
  let s = String(p).trim().replace(/\//g, '\\');
  if (s.length === 2 && s[1] === ':') s += '\\';
  if (s.length > 3 && s.endsWith('\\')) s = s.slice(0, -1);
  return s.toLowerCase();
}

function rebuildDirLookup() {
  dirLookupLower = new Map();
  if (!scanData || !scanData.tree) return;
  for (const [k, node] of Object.entries(scanData.tree)) {
    dirLookupLower.set(normalizePathKey(k), node);
  }
}

function removeDeletedPathsFromScan(deletedItems) {
  if (!scanData || !Array.isArray(deletedItems) || deletedItems.length === 0) return;

  for (const item of deletedItems) {
    if (!item.ok) continue;
    const delKey = normalizePathKey(item.path);
    const freed = Number(item.freedBytes) || 0;

    // Remove from largestFiles, largestFolders, detectedCaches
    if (Array.isArray(scanData.largestFiles)) {
      scanData.largestFiles = scanData.largestFiles.filter((f) => {
        const fk = normalizePathKey(f.path);
        return fk !== delKey && !fk.startsWith(delKey + '\\');
      });
    }
    if (Array.isArray(scanData.largestFolders)) {
      scanData.largestFolders = scanData.largestFolders.filter((d) => {
        const dk = normalizePathKey(d.path);
        return dk !== delKey && !dk.startsWith(delKey + '\\');
      });
    }
    if (Array.isArray(scanData.detectedCaches)) {
      scanData.detectedCaches = scanData.detectedCaches.filter((c) => {
        const ck = normalizePathKey(c.path);
        return ck !== delKey && !ck.startsWith(delKey + '\\');
      });
    }

    // Remove node and any sub-nodes from dirLookupLower / tree
    for (const [k, node] of Array.from(dirLookupLower.entries())) {
      if (k === delKey || k.startsWith(delKey + '\\')) {
        dirLookupLower.delete(k);
        if (scanData.tree) delete scanData.tree[node.path];
      }
    }

    // Remove from direct parent's children and subtract freedBytes up the ancestor chain
    let parentPath = path.dirname(item.path);
    const parentKey = normalizePathKey(parentPath);
    const parentNode = dirLookupLower.get(parentKey);
    if (parentNode && Array.isArray(parentNode.children)) {
      parentNode.children = parentNode.children.filter((c) => normalizePathKey(c.path) !== delKey);
    }

    // Walk up ancestors and subtract size
    let cur = parentPath;
    const visited = new Set();
    while (cur && !visited.has(cur.toLowerCase())) {
      visited.add(cur.toLowerCase());
      const anc = dirLookupLower.get(normalizePathKey(cur));
      if (anc) {
        anc.size = Math.max(0, (Number(anc.size) || 0) - freed);
      }
      const next = path.dirname(cur);
      if (!next || next === cur) break;
      // Also update child entry size inside next
      const nextNode = dirLookupLower.get(normalizePathKey(next));
      if (nextNode && Array.isArray(nextNode.children)) {
        const childRef = nextNode.children.find((c) => normalizePathKey(c.path) === normalizePathKey(cur));
        if (childRef) {
          childRef.size = Math.max(0, (Number(childRef.size) || 0) - freed);
        }
      }
      cur = next;
    }

    scanData.totalBytes = Math.max(0, (Number(scanData.totalBytes) || 0) - freed);
  }
}

function getScanSummaryPayload() {
  if (!scanData) return null;
  return {
    rootPath: scanData.rootPath,
    isAdmin: scanData.isAdmin,
    elapsedMs: scanData.elapsedMs,
    totalBytes: scanData.totalBytes,
    totalFiles: scanData.totalFiles,
    totalDirs: scanData.totalDirs,
    accessDeniedCount: scanData.accessDeniedCount,
    categories: scanData.categories,
    extensions: scanData.extensions,
    largestFiles: scanData.largestFiles,
    largestFolders: scanData.largestFolders,
    detectedCaches: scanData.detectedCaches,
  };
}

function startScan(targetPath) {
  if (activeScanProc) {
    try { activeScanProc.kill(); } catch {}
    activeScanProc = null;
  }

  activeScanRoot = targetPath;
  lastProgress = {
    type: 'progress',
    rootPath: targetPath,
    files: 0,
    dirs: 0,
    bytes: 0,
    denied: 0,
    currentPath: targetPath,
    elapsedMs: 0,
  };

  broadcastSSE('scan-start', { rootPath: targetPath });

  const proc = spawn(HELPER_EXE, ['scan', targetPath, SCAN_CACHE_FILE], {
    windowsHide: true,
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  activeScanProc = proc;

  let buffer = '';
  let stderrText = '';

  proc.stdout.setEncoding('utf8');
  proc.stdout.on('data', (chunk) => {
    buffer += chunk;
    const lines = buffer.split(/\r?\n/);
    buffer = lines.pop() || '';
    for (const line of lines) {
      if (!line.trim()) continue;
      try {
        const msg = JSON.parse(line);
        if (msg.type === 'progress') {
          lastProgress = { ...msg, rootPath: targetPath };
          broadcastSSE('scan-progress', lastProgress);
        } else if (msg.type === 'done' && msg.ok) {
          try {
            const raw = fs.readFileSync(SCAN_CACHE_FILE, 'utf8');
            scanData = JSON.parse(raw);
            rebuildDirLookup();
            lastProgress = null;
            broadcastSSE('scan-done', getScanSummaryPayload());
          } catch (readErr) {
            broadcastSSE('scan-error', { error: 'Tarama sonucu okunamadı: ' + readErr.message });
          }
        } else if (msg.ok === false) {
          broadcastSSE('scan-error', { error: msg.error || 'Tarama hatası' });
        }
      } catch {
        // ignore partial non-json
      }
    }
  });

  proc.stderr.setEncoding('utf8');
  proc.stderr.on('data', (chunk) => { stderrText += chunk; });

  proc.on('close', (code, signal) => {
    if (activeScanProc === proc) {
      activeScanProc = null;
    }
    if (signal === 'SIGTERM' || signal === 'SIGKILL') {
      lastProgress = null;
      broadcastSSE('scan-cancelled', { rootPath: targetPath });
      return;
    }
    if (code !== 0 && !scanData) {
      lastProgress = null;
      broadcastSSE('scan-error', { error: stderrText.trim() || `Tarama beklenmedik şekilde sonlandı (kod ${code})` });
    }
  });
}

function sendJson(res, status, data) {
  const body = JSON.stringify(data);
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
  });
  res.end(body);
}

function readJsonBody(req) {
  return new Promise((resolve, reject) => {
    let raw = '';
    req.on('data', (chunk) => {
      raw += chunk;
      if (raw.length > 5 * 1024 * 1024) {
        reject(new Error('İstek gövdesi çok büyük'));
        req.destroy();
      }
    });
    req.on('end', () => {
      if (!raw.trim()) { resolve({}); return; }
      try {
        resolve(JSON.parse(raw));
      } catch {
        reject(new Error('Geçersiz JSON gövdesi'));
      }
    });
    req.on('error', reject);
  });
}

function searchScanTree(query, category, minBytes) {
  if (!scanData || !scanData.tree) return [];
  const q = (query || '').trim().toLowerCase();
  const results = [];
  const seen = new Set();

  for (const node of dirLookupLower.values()) {
    if (!Array.isArray(node.children)) continue;
    for (const child of node.children) {
      if (minBytes > 0 && (Number(child.size) || 0) < minBytes) continue;
      if (category && category !== 'all') {
        if (category === 'folders' && !child.isDir) continue;
        if (category === 'files' && child.isDir) continue;
        if (category !== 'folders' && category !== 'files') {
          if (child.isDir || child.category !== category) continue;
        }
      }
      if (q) {
        const hay = `${child.name} ${child.path}`.toLowerCase();
        if (!hay.includes(q)) continue;
      }
      const key = normalizePathKey(child.path);
      if (seen.has(key)) continue;
      seen.add(key);
      results.push(child);
      if (results.length >= 1500) break;
    }
    if (results.length >= 1500) break;
  }

  results.sort((a, b) => (Number(b.size) || 0) - (Number(a.size) || 0));
  return results.slice(0, 350);
}

const server = http.createServer(async (req, res) => {
  const reqUrl = new URL(req.url, `http://${HOST}:${PORT}`);
  const pathname = reqUrl.pathname;

  try {
    // --- API ROUTES ---
    if (pathname === '/api/health' && req.method === 'GET') {
      sendJson(res, 200, {
        ok: true,
        scanning: Boolean(activeScanProc),
        activeScanRoot,
        hasScan: Boolean(scanData),
      });
      return;
    }

    if (pathname === '/api/drives' && req.method === 'GET') {
      const data = await runHelper(['drives']);
      sendJson(res, 200, data);
      return;
    }

    if (pathname === '/api/smart-junk' && req.method === 'GET') {
      const data = await runHelper(['smart-junk']);
      sendJson(res, 200, data);
      return;
    }

    if (pathname === '/api/scan/stream' && req.method === 'GET') {
      res.writeHead(200, {
        'Content-Type': 'text/event-stream; charset=utf-8',
        'Cache-Control': 'no-cache, no-transform',
        Connection: 'keep-alive',
      });
      res.write(`event: connected\ndata: ${JSON.stringify({ scanning: Boolean(activeScanProc), progress: lastProgress })}\n\n`);
      sseClients.add(res);
      req.on('close', () => sseClients.delete(res));
      return;
    }

    if (pathname === '/api/scan/start' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const target = String(body.path || '').trim();
      if (!target) {
        sendJson(res, 400, { ok: false, error: 'Taranacak yol belirtilmedi' });
        return;
      }
      startScan(target);
      sendJson(res, 200, { ok: true, started: true, path: target });
      return;
    }

    if (pathname === '/api/scan/cancel' && req.method === 'POST') {
      if (activeScanProc) {
        try { activeScanProc.kill(); } catch {}
        activeScanProc = null;
        lastProgress = null;
      }
      sendJson(res, 200, { ok: true });
      return;
    }

    if (pathname === '/api/scan/summary' && req.method === 'GET') {
      sendJson(res, 200, {
        ok: true,
        scanning: Boolean(activeScanProc),
        progress: lastProgress,
        summary: getScanSummaryPayload(),
      });
      return;
    }

    if (pathname === '/api/node' && req.method === 'GET') {
      const target = reqUrl.searchParams.get('path') || (scanData ? scanData.rootPath : '');
      const key = normalizePathKey(target);
      const cached = dirLookupLower.get(key);
      if (cached) {
        sendJson(res, 200, { ok: true, cached: true, node: cached });
        return;
      }
      // Fallback: live directory listing via native helper
      if (target) {
        const live = await runHelper(['list-dir', target]);
        sendJson(res, 200, { ok: live.ok, cached: false, node: live.node, error: live.error });
        return;
      }
      sendJson(res, 404, { ok: false, error: 'Dizin bulunamadı' });
      return;
    }

    if (pathname === '/api/search' && req.method === 'GET') {
      const q = reqUrl.searchParams.get('q') || '';
      const category = reqUrl.searchParams.get('category') || 'all';
      const minBytes = Number(reqUrl.searchParams.get('minBytes') || 0);
      const items = searchScanTree(q, category, minBytes);
      sendJson(res, 200, { ok: true, items, total: items.length });
      return;
    }

    if (pathname === '/api/explorer' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const target = String(body.path || '').trim();
      if (!target) {
        sendJson(res, 400, { ok: false, error: 'Yol belirtilmedi' });
        return;
      }
      const args = ['explorer', target];
      if (body.openDirectly) args.push('--open');
      const result = await runHelper(args);
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/open-file' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const target = String(body.path || '').trim();
      if (!target) {
        sendJson(res, 400, { ok: false, error: 'Yol belirtilmedi' });
        return;
      }
      const result = await runHelper(['open-file', target]);
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/pick-folder' && req.method === 'POST') {
      const result = await runHelper(['pick-folder'], 300000);
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/delete' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const paths = Array.isArray(body.paths) ? body.paths.map(String).filter(Boolean) : [];
      if (paths.length === 0) {
        sendJson(res, 400, { ok: false, error: 'Silinecek öğe seçilmedi' });
        return;
      }
      const cmd = body.permanent ? 'delete' : 'recycle';
      const result = await runHelper([cmd, ...paths], 300000);
      if (result.ok && Array.isArray(result.results)) {
        removeDeletedPathsFromScan(result.results);
      }
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/clean-contents' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const target = String(body.path || '').trim();
      if (!target) {
        sendJson(res, 400, { ok: false, error: 'Klasör belirtilmedi' });
        return;
      }
      const result = await runHelper(['clean-contents', target], 300000);
      if (result.ok && result.freedBytes > 0) {
        // Update cached folder size if present
        const node = dirLookupLower.get(normalizePathKey(target));
        if (node) {
          node.size = Math.max(0, (Number(node.size) || 0) - result.freedBytes);
          node.children = [];
        }
      }
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/empty-recycle' && req.method === 'POST') {
      const result = await runHelper(['empty-recycle']);
      sendJson(res, 200, result);
      return;
    }

    if (pathname === '/api/relaunch-admin' && req.method === 'POST') {
      const adminBat = path.join(__dirname, 'RED Pc Stroge (Yönetici).bat');
      spawn('cmd.exe', ['/c', 'start', '""', adminBat], {
        detached: true,
        stdio: 'ignore',
        windowsHide: true,
      }).unref();
      sendJson(res, 200, { ok: true, message: 'Yönetici izni (UAC) isteniyor...' });
      // Release port shortly so elevated server can bind cleanly
      setTimeout(() => {
        try { server.close(); } catch {}
        process.exit(0);
      }, 650);
      return;
    }

    if (pathname === '/api/thumb' && req.method === 'GET') {
      const target = reqUrl.searchParams.get('path') || '';
      const ext = path.extname(target).toLowerCase();
      if (!target || !IMAGE_THUMB_EXTS.has(ext) || !fs.existsSync(target)) {
        res.writeHead(404);
        res.end();
        return;
      }
      const st = fs.statSync(target);
      if (!st.isFile() || st.size > 25 * 1024 * 1024) {
        res.writeHead(413);
        res.end();
        return;
      }
      res.writeHead(200, {
        'Content-Type': MIME_TYPES[ext] || 'application/octet-stream',
        'Cache-Control': 'private, max-age=300',
      });
      fs.createReadStream(target).pipe(res);
      return;
    }

    // --- STATIC FRONTEND FILES ---
    let relPath = pathname === '/' ? '/index.html' : pathname;
    relPath = decodeURIComponent(relPath).replace(/^\/+/, '');
    const safePath = path.normalize(path.join(PUBLIC_DIR, relPath));
    if (!safePath.startsWith(PUBLIC_DIR)) {
      res.writeHead(403);
      res.end('Forbidden');
      return;
    }

    if (fs.existsSync(safePath) && fs.statSync(safePath).isFile()) {
      const ext = path.extname(safePath).toLowerCase();
      res.writeHead(200, {
        'Content-Type': MIME_TYPES[ext] || 'application/octet-stream',
        'Cache-Control': 'no-cache',
      });
      fs.createReadStream(safePath).pipe(res);
      return;
    }

    res.writeHead(404);
    res.end('Not Found');
  } catch (err) {
    console.error('[RED Pc Stroge API Error]', err);
    sendJson(res, 500, { ok: false, error: err?.message || 'Sunucu hatası' });
  }
});

server.on('error', (err) => {
  if (err.code === 'EADDRINUSE') {
    console.log(`[RED Pc Stroge] Port ${PORT} zaten kullanımda (mevcut oturum aktif).`);
    process.exit(0);
  }
  console.error(err);
  process.exit(1);
});

server.listen(PORT, HOST, () => {
  console.log(`[RED Pc Stroge] Sunucu hazır -> http://${HOST}:${PORT}`);
});
