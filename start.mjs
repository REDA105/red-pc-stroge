import fs from 'node:fs';
import path from 'node:path';
import http from 'node:http';
import { spawn, execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const PORT = Number(process.env.RED_PC_PORT || 47891);
const URL = `http://127.0.0.1:${PORT}`;
const HELPER_EXE = path.join(__dirname, 'native', 'redpc-helper.exe');
const BUILD_SCRIPT = path.join(__dirname, 'build-native.ps1');
const SERVER_FILE = path.join(__dirname, 'server.mjs');

function checkHealth() {
  return new Promise((resolve) => {
    const req = http.get(`${URL}/api/health`, { timeout: 1000 }, (res) => {
      res.resume();
      resolve(res.statusCode === 200);
    });
    req.on('error', () => resolve(false));
    req.on('timeout', () => { req.destroy(); resolve(false); });
  });
}

async function waitForServer(maxMs = 10000) {
  const start = Date.now();
  while (Date.now() - start < maxMs) {
    if (await checkHealth()) return true;
    await new Promise((r) => setTimeout(r, 150));
  }
  return false;
}

function findAppBrowser() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
  ];
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  return null;
}

async function main() {
  // Ensure native helper exists
  if (!fs.existsSync(HELPER_EXE)) {
    console.log('[RED Pc Stroge] Yerel tarama motoru derleniyor...');
    execFileSync('powershell.exe', ['-ExecutionPolicy', 'Bypass', '-File', BUILD_SCRIPT], {
      stdio: 'inherit',
      windowsHide: true,
    });
  }

  // Start server if not already up
  const alreadyRunning = await checkHealth();
  if (!alreadyRunning) {
    const child = spawn(process.execPath, [SERVER_FILE], {
      cwd: __dirname,
      detached: true,
      stdio: 'ignore',
      windowsHide: true,
    });
    child.unref();

    const ready = await waitForServer(10000);
    if (!ready) {
      console.error('[RED Pc Stroge] Sunucu başlatılamadı.');
      process.exit(1);
    }
  }

  // Open as standalone desktop app window (no tabs / no URL bar)
  const browser = findAppBrowser();
  if (browser) {
    const profileDir = path.join(process.env.LOCALAPPDATA || __dirname, 'RedPcStrogeProfile');
    const appProc = spawn(browser, [
      `--app=${URL}`,
      '--window-size=1380,860',
      `--user-data-dir=${profileDir}`,
    ], {
      detached: true,
      stdio: 'ignore',
    });
    appProc.unref();
  } else {
    spawn('cmd.exe', ['/c', 'start', '""', URL], {
      detached: true,
      stdio: 'ignore',
      windowsHide: true,
    }).unref();
  }
}

main();
