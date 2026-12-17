import {
  escapeHtml,
  formatBytes,
  formatNumber,
  formatDate,
  formatPercent,
  CATEGORY_META,
  getCategoryMeta,
  isImageFile,
  assessPathSafety,
} from './format.js';
import { ICONS, getItemIconSvg } from './icons.js';
import { renderDonutChart, renderTreemap } from './charts.js';

// ============================================================================
// APPLICATION STATE
// ============================================================================
const state = {
  isAdmin: false,
  machineName: '',
  userName: '',
  drives: [],
  recycleBin: { bytes: 0, items: 0 },
  smartJunk: [],

  scanning: false,
  scanSummary: null,
  currentNode: null,       // Active directory node in Folder Explorer
  currentItems: [],        // Items currently displayed in main list/grid

  view: 'overview',        // overview | explorer | largest-files | largest-folders | cleanup | category | search
  activeCategory: null,
  activeFilter: 'all',
  sortBy: 'size-desc',
  layoutMode: localStorage.getItem('redpc_layout') || 'list', // list | grid
  driveSidebarMode: localStorage.getItem('redpc_drive_view') || 'list',
  showTreemap: localStorage.getItem('redpc_treemap') !== '0',
  selectionMode: false,

  searchQuery: '',
  selectedPaths: new Set(),
  inspectedItem: null,

  freedSessionBytes: 0,
  activityLog: [],
  pendingDeleteItems: [],

  appInfo: null,
  updateCheck: null,
  isUpdating: false,
};

// ============================================================================
// DOM REFS
// ============================================================================
const $ = (id) => document.getElementById(id);

const els = {
  notifyStack: $('notify-stack'),
  multiBar: $('multi-action-bar'),
  multiCount: $('multi-count'),
  contextMenu: $('context-menu'),
  sidebar: $('main-sidebar'),
  sidebarOverlay: $('mobile-sidebar-overlay'),
  sidebarDrives: $('sidebar-drives'),
  sidebarJunkBadge: $('sidebar-junk-badge'),
  sidebarFreedTag: $('sidebar-freed-tag'),
  badgeLargestFiles: $('badge-largest-files'),
  badgeLargestFolders: $('badge-largest-folders'),
  donutContainer: $('storage-donut-container'),
  connPill: $('connection-pill'),
  connStatus: $('connection-status'),

  btnQuickScan: $('btn-quick-scan'),
  btnQuickScanLabel: $('btn-quick-scan-label'),
  btnPickFolder: $('btn-pick-folder'),
  btnDriveGrid: $('btn-drive-view-grid'),
  btnDriveList: $('btn-drive-view-list'),
  btnRefreshDrives: $('btn-refresh-drives'),

  searchInput: $('main-search'),
  searchClearBtn: $('search-clear-btn'),
  btnSelectionMode: $('btn-selection-mode'),
  btnTreemapToggle: $('btn-treemap-toggle'),
  btnHeaderCleanup: $('btn-header-cleanup'),
  junkBadgeCount: $('junk-badge-count'),
  activityToggle: $('activity-toggle'),
  activityBadge: $('activity-badge'),
  viewToggle: $('view-toggle'),
  viewIconGrid: $('view-icon-grid'),
  viewIconList: $('view-icon-list'),
  themeToggle: $('theme-toggle'),
  themeSun: $('theme-icon-sun'),
  themeMoon: $('theme-icon-moon'),

  scanBanner: $('scan-banner'),
  scanBannerTitle: $('scan-banner-title'),
  scanBannerPath: $('scan-banner-path'),
  scanStatBytes: $('scan-stat-bytes'),
  scanStatFiles: $('scan-stat-files'),
  scanStatDirs: $('scan-stat-dirs'),
  btnCancelScan: $('btn-cancel-scan'),

  pageTitle: $('page-title'),
  pageSubtitle: $('page-subtitle'),
  btnOpenCurrentExplorer: $('btn-open-current-explorer'),
  sortPillWrap: $('sort-pill-wrap'),
  sortSelect: $('sort-select'),
  btnRefresh: $('btn-refresh'),
  refreshIcon: $('refresh-icon'),

  breadcrumbBar: $('breadcrumb-bar'),
  filterBar: $('filter-chips-bar'),
  treemapSection: $('treemap-section'),
  treemapSub: $('treemap-sub'),
  treemapHoverInfo: $('treemap-hover-info'),
  treemapCanvas: $('treemap-canvas'),
  overviewSection: $('overview-section'),
  fileGrid: $('fileGrid'),
  cleanupSection: $('cleanup-section'),
  emptyState: $('empty-state'),
  emptyTitle: $('empty-title'),
  emptyDesc: $('empty-desc'),

  infoSidebar: $('info-sidebar'),
  infoClose: $('info-close'),
  infoPreview: $('info-preview'),
  infoFilename: $('info-filename'),
  infoSafetyPill: $('info-safety-pill'),
  infoExplorerBtn: $('info-explorer-btn'),
  infoType: $('info-type'),
  infoSize: $('info-size'),
  infoShare: $('info-share'),
  infoCountRow: $('info-count-row'),
  infoCount: $('info-count'),
  infoDate: $('info-date'),
  infoPath: $('info-path'),
  infoOpenBtn: $('info-open-btn'),
  infoCopyBtn: $('info-copy-btn'),
  infoScanBtn: $('info-scan-btn'),
  infoRecycleBtn: $('info-recycle-btn'),
  infoDeleteBtn: $('info-delete-btn'),

  activityDrawer: $('activity-drawer'),
  activityClose: $('activity-close'),
  activityList: $('activity-list'),
  activityFreedSummary: $('activity-freed-summary'),

  deleteModal: $('delete-modal'),
  deleteModalTitle: $('delete-modal-title'),
  deleteModalSub: $('delete-modal-sub'),
  deleteSystemWarning: $('delete-system-warning'),
  deleteSystemWarningText: $('delete-system-warning-text'),
  deleteItemsPreview: $('delete-items-preview'),
  radioDeleteRecycle: $('radio-delete-recycle'),
  radioDeletePermanent: $('radio-delete-permanent'),
  deleteModalConfirm: $('delete-modal-confirm'),

  analyticsModal: $('analytics-modal'),
  analyticsSubtitle: $('analytics-subtitle'),
  analyticsBody: $('analytics-body'),

  brandVersionPill: $('brand-version-pill'),
  btnUpdateCenter: $('btn-update-center'),
  updateBadgeDot: $('update-badge-dot'),
  updateModal: $('update-modal'),
  updCurrentVer: $('upd-current-ver'),
  updAdminMode: $('upd-admin-mode'),
  updEngineInfo: $('upd-engine-info'),
  updInstallDir: $('upd-install-dir'),
  updStatusCard: $('upd-status-card'),
  updStatusTitle: $('upd-status-title'),
  updStatusDesc: $('upd-status-desc'),
  updStatusPill: $('upd-status-pill'),
  updReleaseNotes: $('upd-release-notes'),
  updProgressWrap: $('upd-progress-wrap'),
  updProgressMsg: $('upd-progress-msg'),
  updProgressPct: $('upd-progress-pct'),
  updProgressBar: $('upd-progress-bar'),
  btnUpdCheck: $('btn-upd-check'),
  btnUpdInstallOnline: $('btn-upd-install-online'),
  btnUpdPickLocal: $('btn-upd-pick-local'),
  updSourceInput: $('upd-source-input'),
  updAutoCheck: $('upd-autocheck'),
  updAutoInstall: $('upd-autoinstall'),
  btnUpdSaveCfg: $('btn-upd-save-cfg'),

  updatePromptModal: $('update-prompt-modal'),
  updPromptSub: $('upd-prompt-sub'),
  updPromptOld: $('upd-prompt-old'),
  updPromptNew: $('upd-prompt-new'),
  updPromptSize: $('upd-prompt-size'),
  updPromptNotes: $('upd-prompt-notes'),
  updPromptAutoInstall: $('upd-prompt-autoinstall'),
  btnUpdPromptLater: $('btn-upd-prompt-later'),
  btnUpdPromptNow: $('btn-upd-prompt-now'),
};

// ============================================================================
// API HELPER & NOTIFICATIONS
// ============================================================================
async function api(url, options = {}) {
  const res = await fetch(url, {
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
    ...options,
  });
  const data = await res.json().catch(() => ({ ok: false, error: 'Yanıt ayrıştırılamadı' }));
  if (!res.ok && data.ok !== true) {
    throw new Error(data.error || `HTTP ${res.status}`);
  }
  return data;
}

function notify(message, type = 'info') {
  const toast = document.createElement('div');
  toast.className = `notify-toast is-${type}`;
  const dotColor = type === 'success' ? 'var(--emerald)' : type === 'error' ? 'var(--red)' : type === 'warn' ? 'var(--amber)' : 'var(--accent)';
  toast.innerHTML = `<span style="width:8px;height:8px;border-radius:999px;background:${dotColor};flex-shrink:0;"></span><span>${escapeHtml(message)}</span>`;
  els.notifyStack.appendChild(toast);
  setTimeout(() => {
    toast.style.opacity = '0';
    toast.style.transform = 'translateY(-6px)';
    toast.style.transition = 'all 0.2s ease';
    setTimeout(() => toast.remove(), 220);
  }, 3600);
}

function logActivity(title, detail, freedBytes = 0, type = 'info') {
  if (freedBytes > 0) {
    state.freedSessionBytes += freedBytes;
    els.sidebarFreedTag.textContent = `${formatBytes(state.freedSessionBytes)} Açıldı`;
    els.activityFreedSummary.textContent = `Bu oturumda ${formatBytes(state.freedSessionBytes)} alan açıldı`;
  }
  state.activityLog.unshift({
    title,
    detail,
    freedBytes,
    type,
    time: new Date().toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit', second: '2-digit' }),
  });
  if (state.activityLog.length > 80) state.activityLog.pop();
  els.activityBadge.classList.remove('hidden');
  renderActivityDrawer();
}

function renderActivityDrawer() {
  if (!state.activityLog.length) {
    els.activityList.innerHTML = `<div class="activity-empty">Henüz bir temizlik veya silme işlemi yapılmadı.</div>`;
    return;
  }
  els.activityList.innerHTML = state.activityLog
    .map((item) => `
      <div class="activity-item">
        <div class="activity-icon" style="color:${item.type === 'success' ? 'var(--emerald)' : item.type === 'error' ? 'var(--red)' : 'var(--accent-text)'};">
          ${item.type === 'success' ? ICONS.trash : ICONS.info}
        </div>
        <div style="min-width:0;flex:1;">
          <div style="display:flex;justify-content:space-between;gap:8px;align-items:center;">
            <span style="font-size:12.5px;font-weight:700;color:var(--text-main);">${escapeHtml(item.title)}</span>
            <span class="mono" style="font-size:10px;color:var(--text-muted);">${escapeHtml(item.time)}</span>
          </div>
          <div style="font-size:11.5px;color:var(--text-muted);margin-top:2px;word-break:break-word;">${escapeHtml(item.detail)}</div>
          ${item.freedBytes > 0 ? `<div class="mono" style="font-size:11px;font-weight:700;color:var(--emerald);margin-top:4px;">+${formatBytes(item.freedBytes)} alan açıldı</div>` : ''}
        </div>
      </div>`)
    .join('');
}

// ============================================================================
// THEME & LAYOUT CONTROLS
// ============================================================================
function initTheme() {
  const saved = localStorage.getItem('redpc_theme') || 'dark';
  applyTheme(saved);
}

function applyTheme(mode) {
  const isDark = mode !== 'light';
  document.documentElement.classList.toggle('dark', isDark);
  localStorage.setItem('redpc_theme', isDark ? 'dark' : 'light');
  els.themeSun.classList.toggle('hidden', !isDark);
  els.themeMoon.classList.toggle('hidden', isDark);
  fetch('/api/ui/theme', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ dark: isDark }),
  }).catch(() => {});
}

function applyLayoutMode(mode) {
  state.layoutMode = mode === 'grid' ? 'grid' : 'list';
  localStorage.setItem('redpc_layout', state.layoutMode);
  els.viewIconGrid.classList.toggle('hidden', state.layoutMode === 'grid');
  els.viewIconList.classList.toggle('hidden', state.layoutMode === 'list');
  els.fileGrid.className = state.layoutMode === 'grid' ? 'file-grid' : 'file-list';
  renderCurrentView();
}

function applyDriveSidebarMode(mode) {
  state.driveSidebarMode = mode === 'grid' ? 'grid' : 'list';
  localStorage.setItem('redpc_drive_view', state.driveSidebarMode);
  els.sidebarDrives.className = `sidebar-folders ${state.driveSidebarMode === 'grid' ? 'is-grid-view' : 'is-list-view'}`;
  els.btnDriveGrid.classList.toggle('is-active', state.driveSidebarMode === 'grid');
  els.btnDriveList.classList.toggle('is-active', state.driveSidebarMode === 'list');
}

// ============================================================================
// SIDEBAR & DONUT UPDATES
// ============================================================================
function updateAccessStatusPill() {
  els.connPill.classList.remove('is-connected', 'is-connecting', 'is-scanning');
  if (state.scanning) {
    els.connPill.classList.add('is-scanning');
    els.connStatus.textContent = 'DİSK TARANIYOR...';
  } else if (state.isAdmin) {
    els.connPill.classList.add('is-connected');
    els.connStatus.textContent = 'TAM ERİŞİM • YÖNETİCİ';
  } else {
    els.connPill.classList.add('is-connecting');
    els.connStatus.textContent = 'STANDART • YÖNETİCİ OL';
  }
}

function updateSidebarDonut() {
  if (state.scanSummary && state.scanSummary.categories) {
    const cats = state.scanSummary.categories;
    const segments = Object.entries(CATEGORY_META)
      .map(([key, meta]) => ({
        label: meta.label,
        value: Number(cats[key]?.bytes) || 0,
        color: meta.color,
      }))
      .filter((s) => s.value > 0);

    // Update category sizes in sidebar
    for (const key of Object.keys(CATEGORY_META)) {
      const el = $(`cat-size-${key}`);
      if (el) {
        const b = Number(cats[key]?.bytes) || 0;
        el.textContent = b > 0 ? formatBytes(b, 0) : '';
      }
    }

    renderDonutChart(els.donutContainer, segments, {
      size: 132,
      strokeWidth: 14,
      centerLabel: formatBytes(state.scanSummary.totalBytes),
      centerSublabel: state.scanSummary.rootPath.length <= 3 ? `${state.scanSummary.rootPath} Tarandı` : 'Taranan Alan',
      showLegend: false,
    });
    return;
  }

  // Before any scan: show total PC drives used vs free
  const totalUsed = state.drives.reduce((s, d) => s + (Number(d.usedBytes) || 0), 0);
  const totalFree = state.drives.reduce((s, d) => s + (Number(d.freeBytes) || 0), 0);
  const totalAll = totalUsed + totalFree;

  const segments = state.drives.map((d, idx) => ({
    label: `${d.name} Kullanılan`,
    value: d.usedBytes,
    color: d.usedPercent >= 85 ? '#ef4444' : idx === 0 ? '#3b82f6' : '#8b5cf6',
  }));
  if (totalFree > 0) {
    segments.push({ label: 'Boş Alan', value: totalFree, color: '#10b981' });
  }

  renderDonutChart(els.donutContainer, segments, {
    size: 132,
    strokeWidth: 14,
    centerLabel: formatBytes(totalUsed),
    centerSublabel: totalAll > 0 ? `${Math.round((totalUsed / totalAll) * 100)}% Dolu` : 'Sürücüler',
    showLegend: false,
  });
}

function renderSidebarDrives() {
  els.sidebarDrives.innerHTML = '';
  for (const d of state.drives) {
    const pctClass = d.usedPercent >= 85 ? 'is-danger' : d.usedPercent >= 70 ? 'is-warn' : 'is-ok';
    const isScanned = state.scanSummary && state.scanSummary.rootPath.toLowerCase() === d.name.toLowerCase();
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = `folder-row ${isScanned ? 'is-active' : ''}`;
    btn.title = `${d.label} (${d.name}) — ${formatBytes(d.usedBytes)} / ${formatBytes(d.totalBytes)} dolu — Taramak için tıklayın`;
    btn.innerHTML = `
      <div class="folder-row-main">
        <span class="folder-icon-badge">${escapeHtml(d.letter)}:</span>
        <span class="folder-row-name">${escapeHtml(d.label)}</span>
      </div>
      <span class="folder-row-count ${pctClass}">%${Math.round(d.usedPercent)}</span>`;
    btn.addEventListener('click', () => {
      closeMobileSidebar();
      if (isScanned) {
        openExplorerPath(d.name);
      } else {
        startDriveScan(d.name);
      }
    });
    els.sidebarDrives.appendChild(btn);
  }
}

function updateNavActiveState() {
  document.querySelectorAll('#category-nav .nav-item').forEach((btn) => {
    const v = btn.dataset.view;
    const c = btn.dataset.cat;
    const active = (v && state.view === v) || (c && state.view === 'category' && state.activeCategory === c);
    btn.classList.toggle('is-active', Boolean(active));
  });
}

// ============================================================================
// DATA LOADING & SSE LIVE SCAN
// ============================================================================
async function loadDrives() {
  try {
    const data = await api('/api/drives');
    if (data.ok) {
      state.isAdmin = Boolean(data.isAdmin);
      state.machineName = data.machineName || '';
      state.userName = data.userName || '';
      state.drives = data.drives || [];
      state.recycleBin = data.recycleBin || { bytes: 0, items: 0 };

      const firstDrive = state.drives[0]?.name || 'C:\\';
      els.btnQuickScanLabel.textContent = `${firstDrive} Tara`;
      renderSidebarDrives();
      updateAccessStatusPill();
      updateSidebarDonut();
      if (state.view === 'overview') renderCurrentView();
    }
  } catch (err) {
    notify('Sürücüler okunamadı: ' + err.message, 'error');
  }
}

async function loadSmartJunk() {
  try {
    const data = await api('/api/smart-junk');
    if (data.ok && Array.isArray(data.items)) {
      state.smartJunk = data.items;
      const totalJunk = state.smartJunk.reduce((s, it) => s + (Number(it.bytes) || 0), 0);
      els.sidebarJunkBadge.textContent = formatBytes(totalJunk, 1);
      const nonEmptyCount = state.smartJunk.filter((it) => it.bytes > 1024 * 1024).length;
      if (nonEmptyCount > 0) {
        els.junkBadgeCount.textContent = String(nonEmptyCount);
        els.junkBadgeCount.classList.remove('hidden');
      }
      if (state.view === 'cleanup' || state.view === 'overview') renderCurrentView();
    }
  } catch {
    els.sidebarJunkBadge.textContent = '0 B';
  }
}

async function loadExistingScanSummary() {
  try {
    const data = await api('/api/scan/summary');
    if (data.scanning) {
      showScanBanner(data.progress || { rootPath: 'Disk' });
    }
    if (data.summary) {
      applyScanSummary(data.summary, false);
    }
  } catch {}
}

function connectScanSSE() {
  const es = new EventSource('/api/scan/stream');

  es.addEventListener('scan-start', (e) => {
    const msg = JSON.parse(e.data);
    showScanBanner({ rootPath: msg.rootPath, files: 0, dirs: 0, bytes: 0, currentPath: msg.rootPath });
  });

  es.addEventListener('scan-progress', (e) => {
    const msg = JSON.parse(e.data);
    showScanBanner(msg);
  });

  es.addEventListener('scan-done', async (e) => {
    const summary = JSON.parse(e.data);
    hideScanBanner();
    applyScanSummary(summary, true);
    await loadDrives();
    notify(`Tarama tamamlandı: ${formatBytes(summary.totalBytes)} (${(summary.elapsedMs / 1000).toFixed(1)} sn)`, 'success');
  });

  es.addEventListener('scan-cancelled', () => {
    hideScanBanner();
    notify('Tarama durduruldu.', 'warn');
  });

  es.addEventListener('scan-error', (e) => {
    const msg = JSON.parse(e.data);
    hideScanBanner();
    notify(msg.error || 'Tarama sırasında hata oluştu.', 'error');
  });

  es.addEventListener('update-progress', (e) => {
    const msg = JSON.parse(e.data);
    handleUpdateProgressEvent(msg);
  });
}

function showScanBanner(prog) {
  state.scanning = true;
  updateAccessStatusPill();
  els.scanBanner.classList.remove('hidden');
  els.scanBannerTitle.textContent = `${prog.rootPath || 'Disk'} derinlemesine taranıyor...`;
  els.scanBannerPath.textContent = prog.currentPath || '';
  els.scanStatBytes.textContent = formatBytes(prog.bytes || 0);
  els.scanStatFiles.textContent = `${formatNumber(prog.files || 0)} dosya`;
  els.scanStatDirs.textContent = `${formatNumber(prog.dirs || 0)} klasör`;
}

function hideScanBanner() {
  state.scanning = false;
  updateAccessStatusPill();
  els.scanBanner.classList.add('hidden');
}

async function applyScanSummary(summary, autoNavigate = true) {
  state.scanSummary = summary;
  els.badgeLargestFiles.textContent = String((summary.largestFiles || []).length);
  els.badgeLargestFiles.classList.remove('hidden');
  els.badgeLargestFolders.textContent = String((summary.largestFolders || []).length);
  els.badgeLargestFolders.classList.remove('hidden');

  renderSidebarDrives();
  updateSidebarDonut();

  if (autoNavigate) {
    await openExplorerPath(summary.rootPath);
  } else if (state.view === 'overview') {
    renderCurrentView();
  }
}

async function startDriveScan(targetPath) {
  if (!targetPath) return;
  try {
    await api('/api/scan/start', {
      method: 'POST',
      body: JSON.stringify({ path: targetPath }),
    });
    notify(`${targetPath} taraması başlatıldı...`, 'info');
  } catch (err) {
    notify('Tarama başlatılamadı: ' + err.message, 'error');
  }
}

async function openExplorerPath(dirPath) {
  try {
    const data = await api(`/api/node?path=${encodeURIComponent(dirPath)}`);
    if (!data.ok || !data.node) {
      notify(data.error || 'Klasör içeriği yüklenemedi', 'error');
      return;
    }
    state.currentNode = data.node;
    state.view = 'explorer';
    state.activeCategory = null;
    state.activeFilter = 'all';
    clearSelection();
    renderCurrentView();
  } catch (err) {
    notify('Klasör açılamadı: ' + err.message, 'error');
  }
}

// ============================================================================
// WINDOWS EXPLORER, OPEN, DELETE & ADMIN ACTIONS
// ============================================================================
async function openInExplorer(targetPath, openDirectly = false) {
  try {
    await api('/api/explorer', {
      method: 'POST',
      body: JSON.stringify({ path: targetPath, openDirectly }),
    });
    notify('Windows Gezgini açıldı.', 'success');
  } catch (err) {
    notify('Windows Gezgini açılamadı: ' + err.message, 'error');
  }
}

async function openNativeFile(targetPath) {
  try {
    await api('/api/open-file', {
      method: 'POST',
      body: JSON.stringify({ path: targetPath }),
    });
  } catch (err) {
    notify('Dosya açılamadı: ' + err.message, 'error');
  }
}

async function copyPathToClipboard(targetPath) {
  try {
    await navigator.clipboard.writeText(targetPath);
    notify('Konum panoya kopyalandı.', 'success');
  } catch {
    notify(targetPath, 'info');
  }
}

async function pickCustomFolderAndScan() {
  try {
    notify('Windows klasör seçim penceresi açılıyor...', 'info');
    const data = await api('/api/pick-folder', { method: 'POST' });
    if (data.ok && !data.cancelled && data.path) {
      await startDriveScan(data.path);
    }
  } catch (err) {
    notify('Klasör seçilemedi: ' + err.message, 'error');
  }
}

function promptDelete(items, defaultPermanent = false) {
  const list = (Array.isArray(items) ? items : [items]).filter(Boolean);
  if (!list.length) return;
  state.pendingDeleteItems = list;

  const totalSize = list.reduce((s, it) => s + (Number(it.size) || 0), 0);
  els.deleteModalTitle.textContent = list.length === 1 ? 'Öğeyi Sil' : `${list.length} Öğeyi Sil`;
  els.deleteModalSub.textContent = `Yaklaşık ${formatBytes(totalSize)} alan açılacak`;

  const risky = list.filter((it) => {
    const s = assessPathSafety(it.path);
    return s.level === 'danger' || s.level === 'warn';
  });
  if (risky.length > 0) {
    els.deleteSystemWarning.classList.remove('hidden');
    els.deleteSystemWarningText.textContent = `${risky.length} öğe Windows sistem veya kurulu program klasörleri içinde yer alıyor. Sistemin kararlılığı için ne sildiğinizden emin olun.`;
  } else {
    els.deleteSystemWarning.classList.add('hidden');
  }

  els.deleteItemsPreview.innerHTML = list
    .slice(0, 30)
    .map((it) => `
      <div class="delete-preview-row">
        <span class="delete-preview-path" title="${escapeHtml(it.path)}">${it.isDir ? '📁' : '📄'} ${escapeHtml(it.path)}</span>
        <span class="delete-preview-size">${formatBytes(it.size)}</span>
      </div>`)
    .join('') + (list.length > 30 ? `<div style="font-size:11px;color:var(--text-muted);text-align:center;">+${list.length - 30} öğe daha...</div>` : '');

  els.radioDeletePermanent.checked = Boolean(defaultPermanent);
  els.radioDeleteRecycle.checked = !defaultPermanent;
  els.deleteModal.classList.remove('hidden');
}

async function executePendingDelete() {
  const items = state.pendingDeleteItems;
  if (!items.length) return;
  const permanent = els.radioDeletePermanent.checked;

  els.deleteModalConfirm.disabled = true;
  els.deleteModalConfirm.textContent = 'Siliniyor...';

  try {
    const paths = items.map((it) => it.path);
    const data = await api('/api/delete', {
      method: 'POST',
      body: JSON.stringify({ paths, permanent }),
    });

    const succeeded = (data.results || []).filter((r) => r.ok);
    const failed = (data.results || []).filter((r) => !r.ok);
    const freed = Number(data.freedBytes) || 0;

    if (succeeded.length > 0) {
      const modeLabel = permanent ? 'Kalıcı silindi' : 'Geri Dönüşüm Kutusuna gönderildi';
      notify(`${succeeded.length} öğe ${modeLabel} (+${formatBytes(freed)})`, 'success');
      logActivity(
        `${succeeded.length} öğe ${permanent ? 'kalıcı silindi' : 'Geri Dönüşüm\'e atıldı'}`,
        succeeded.length === 1 ? succeeded[0].path : `${succeeded[0].path} ve ${succeeded.length - 1} öğe daha`,
        freed,
        'success'
      );
    }

    if (failed.length > 0) {
      notify(`${failed.length} öğe silinemedi: ${failed[0].error}`, 'error');
      logActivity('Silinemedi (Kilitli veya İzin Gerekli)', `${failed[0].path} — ${failed[0].error}`, 0, 'error');
    }

    closeDeleteModal();
    clearSelection();

    // Refresh inspector, current view, summary & drives
    if (state.inspectedItem && succeeded.some((s) => s.path.toLowerCase() === state.inspectedItem.path.toLowerCase())) {
      closeInspector();
    }

    const sumRes = await api('/api/scan/summary');
    if (sumRes.summary) {
      state.scanSummary = sumRes.summary;
      updateSidebarDonut();
    }
    if (state.view === 'explorer' && state.currentNode) {
      await openExplorerPath(state.currentNode.path);
    } else {
      renderCurrentView();
    }
    await Promise.all([loadDrives(), loadSmartJunk()]);
  } catch (err) {
    notify('Silme hatası: ' + err.message, 'error');
  } finally {
    els.deleteModalConfirm.disabled = false;
    els.deleteModalConfirm.textContent = 'Sil ve Alan Aç';
  }
}

function closeDeleteModal() {
  els.deleteModal.classList.add('hidden');
  state.pendingDeleteItems = [];
}

async function cleanFolderContents(item) {
  if (!confirm(`"${item.title}" klasörünün içeriği temizlensin mi?\n\nKonum: ${item.path}\nBoyut: ${formatBytes(item.bytes)}\n\nNot: Kullanımda olan sistem dosyaları otomatik olarak atlanır.`)) {
    return;
  }
  try {
    notify(`${item.title} temizleniyor...`, 'info');
    const data = await api('/api/clean-contents', {
      method: 'POST',
      body: JSON.stringify({ path: item.path }),
    });
    if (data.ok) {
      const msg = `${formatBytes(data.freedBytes)} temizlendi (${data.deletedCount} öğe${data.skippedLocked ? `, ${data.skippedLocked} kullanımda atlandı` : ''})`;
      notify(msg, 'success');
      logActivity(item.title + ' temizlendi', msg, data.freedBytes, 'success');
      await Promise.all([loadDrives(), loadSmartJunk()]);
    }
  } catch (err) {
    notify('Temizlik başarısız: ' + err.message, 'error');
  }
}

async function emptyRecycleBin() {
  if (!confirm('Windows Geri Dönüşüm Kutusu kalıcı olarak boşaltılsın mı?')) return;
  try {
    const before = state.recycleBin.bytes || 0;
    await api('/api/empty-recycle', { method: 'POST' });
    notify('Geri Dönüşüm Kutusu boşaltıldı.', 'success');
    logActivity('Geri Dönüşüm Kutusu boşaltıldı', 'Silinmiş öğeler kalıcı olarak kaldırıldı', before, 'success');
    await Promise.all([loadDrives(), loadSmartJunk()]);
  } catch (err) {
    notify('Geri Dönüşüm Kutusu boşaltılamadı: ' + err.message, 'error');
  }
}

async function requestAdminMode() {
  if (state.isAdmin) {
    notify('RED Pc Stroge zaten Yönetici (Tam Erişim) modunda çalışıyor.', 'success');
    return;
  }
  if (!confirm('RED Pc Stroge uygulamasını tam bilgisayar erişimi (Yönetici / UAC) ile yeniden başlatmak istiyor musunuz?\n\nBu sayede kilitli Windows sistem klasörleri de eksiksiz ölçülür ve temizlenebilir.')) {
    return;
  }
  try {
    await api('/api/relaunch-admin', { method: 'POST' });
    notify('Yönetici onayı bekleniyor... Sayfa birkaç saniye içinde otomatik yenilenecek.', 'info');
    setTimeout(() => location.reload(), 3200);
  } catch (err) {
    notify('Yönetici modu başlatılamadı: ' + err.message, 'error');
  }
}

// ============================================================================
// MULTI-SELECTION
// ============================================================================
function toggleSelectPath(itemPath) {
  if (state.selectedPaths.has(itemPath)) {
    state.selectedPaths.delete(itemPath);
  } else {
    state.selectedPaths.add(itemPath);
  }
  updateMultiActionBar();
  updateSelectionVisuals();
}

function clearSelection() {
  state.selectedPaths.clear();
  state.selectionMode = false;
  document.body.classList.remove('is-selection-mode');
  els.btnSelectionMode.classList.remove('is-active');
  updateMultiActionBar();
  updateSelectionVisuals();
}

function getSelectedItems() {
  return state.currentItems.filter((it) => state.selectedPaths.has(it.path));
}

function updateMultiActionBar() {
  const sel = getSelectedItems();
  if (sel.length === 0) {
    els.multiBar.classList.add('hidden');
    return;
  }
  const sum = sel.reduce((acc, it) => acc + (Number(it.size) || 0), 0);
  els.multiCount.textContent = `${sel.length} öğe (${formatBytes(sum)})`;
  els.multiBar.classList.remove('hidden');
}

function updateSelectionVisuals() {
  document.querySelectorAll('[data-item-path]').forEach((el) => {
    const p = el.dataset.itemPath;
    el.classList.toggle('is-selected', state.selectedPaths.has(p));
  });
}

// ============================================================================
// RIGHT INSPECTOR PANEL
// ============================================================================
function inspectItem(item, parentTotalBytes = 0) {
  state.inspectedItem = item;
  els.infoSidebar.classList.remove('hidden');
  document.body.classList.add('has-inspector');

  const isImg = !item.isDir && isImageFile(item.name);
  const accent = item.isDir ? 'accent-folder' : getCategoryMeta(item.category).accent;

  if (isImg) {
    els.infoPreview.innerHTML = `<img src="/api/thumb?path=${encodeURIComponent(item.path)}" alt="${escapeHtml(item.name)}" onerror="this.remove()">`;
  } else {
    els.infoPreview.innerHTML = `<div class="${accent}" style="transform:scale(1.8);">${getItemIconSvg(item)}</div>`;
  }

  els.infoFilename.textContent = item.name;
  els.infoType.textContent = item.isDir ? 'Klasör' : `${getCategoryMeta(item.category).label}${item.ext ? ` (${item.ext})` : ''}`;
  els.infoSize.textContent = formatBytes(item.size);

  const denom = parentTotalBytes || state.scanSummary?.totalBytes || item.size || 1;
  els.infoShare.textContent = formatPercent(item.size, denom);

  if (item.isDir) {
    els.infoCountRow.classList.remove('hidden');
    els.infoCount.textContent = `${formatNumber(item.fileCount || 0)} dosya, ${formatNumber(item.dirCount || 0)} klasör`;
    els.infoOpenBtn.textContent = 'Klasöre Gir';
    els.infoScanBtn.classList.remove('hidden');
  } else {
    els.infoCountRow.classList.add('hidden');
    els.infoOpenBtn.textContent = 'Dosyayı Aç';
    els.infoScanBtn.classList.add('hidden');
  }

  els.infoDate.textContent = formatDate(item.modifiedMs);
  els.infoPath.textContent = item.path;

  const safety = assessPathSafety(item.path);
  els.infoSafetyPill.className = 'info-cache-pill';
  if (safety.level === 'danger') {
    els.infoSafetyPill.classList.add('is-danger');
    els.infoSafetyPill.textContent = safety.label;
  } else if (safety.level === 'warn') {
    els.infoSafetyPill.classList.add('is-warn');
    els.infoSafetyPill.textContent = safety.label;
  } else {
    els.infoSafetyPill.textContent = safety.label;
  }
}

function closeInspector() {
  state.inspectedItem = null;
  els.infoSidebar.classList.add('hidden');
  document.body.classList.remove('has-inspector');
}

// ============================================================================
// CONTEXT MENU
// ============================================================================
function showContextMenu(e, item) {
  e.preventDefault();
  e.stopPropagation();

  els.contextMenu.innerHTML = `
    <button type="button" class="ctx-item" data-act="open">${item.isDir ? ICONS.folder : ICONS.info}<span>${item.isDir ? 'Klasörün İçine Gir' : 'Dosyayı Aç'}</span></button>
    <button type="button" class="ctx-item" data-act="explorer">${ICONS.explorer}<span>Windows Gezgini'nde Göster</span></button>
    ${item.isDir ? `<button type="button" class="ctx-item" data-act="scan">${ICONS.scan}<span>Sadece Bu Klasörü Tara</span></button>` : ''}
    <button type="button" class="ctx-item" data-act="copy">${ICONS.copy}<span>Tam Yolu Kopyala</span></button>
    <div class="ctx-sep"></div>
    <button type="button" class="ctx-item" data-act="recycle" style="color:var(--amber);">${ICONS.trash}<span>Geri Dönüşüme Gönder</span></button>
    <button type="button" class="ctx-item is-danger" data-act="delete">${ICONS.trash}<span>Kalıcı Olarak Sil</span></button>
  `;

  els.contextMenu.classList.remove('hidden');
  const rect = els.contextMenu.getBoundingClientRect();
  const x = Math.min(e.clientX, window.innerWidth - rect.width - 12);
  const y = Math.min(e.clientY, window.innerHeight - rect.height - 12);
  els.contextMenu.style.left = `${Math.max(8, x)}px`;
  els.contextMenu.style.top = `${Math.max(8, y)}px`;

  els.contextMenu.querySelectorAll('.ctx-item').forEach((btn) => {
    btn.addEventListener('click', () => {
      const act = btn.dataset.act;
      hideContextMenu();
      if (act === 'open') {
        if (item.isDir) openExplorerPath(item.path);
        else openNativeFile(item.path);
      } else if (act === 'explorer') {
        openInExplorer(item.path, false);
      } else if (act === 'scan') {
        startDriveScan(item.path);
      } else if (act === 'copy') {
        copyPathToClipboard(item.path);
      } else if (act === 'recycle') {
        promptDelete([item], false);
      } else if (act === 'delete') {
        promptDelete([item], true);
      }
    });
  });
}

function hideContextMenu() {
  els.contextMenu.classList.add('hidden');
}

// ============================================================================
// RENDERING VIEWS
// ============================================================================
function renderBreadcrumbs(dirPath) {
  if (!dirPath) {
    els.breadcrumbBar.classList.add('hidden');
    return;
  }
  els.breadcrumbBar.classList.remove('hidden');

  const normalized = dirPath.replace(/\//g, '\\');
  const parts = normalized.split('\\').filter(Boolean);
  const crumbs = [];

  let acc = '';
  parts.forEach((part, idx) => {
    if (idx === 0 && part.endsWith(':')) {
      acc = part + '\\';
    } else {
      acc = acc.endsWith('\\') ? acc + part : acc + '\\' + part;
    }
    crumbs.push({ label: idx === 0 ? `${part}\\` : part, path: acc });
  });

  els.breadcrumbBar.innerHTML = '';

  const homeBtn = document.createElement('button');
  homeBtn.type = 'button';
  homeBtn.className = 'crumb-btn';
  homeBtn.textContent = 'Bu Bilgisayar';
  homeBtn.addEventListener('click', () => {
    state.view = 'overview';
    renderCurrentView();
  });
  els.breadcrumbBar.appendChild(homeBtn);

  crumbs.forEach((c, idx) => {
    const sep = document.createElement('span');
    sep.className = 'crumb-sep';
    sep.textContent = '›';
    els.breadcrumbBar.appendChild(sep);

    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = `crumb-btn ${idx === crumbs.length - 1 ? 'is-current' : ''}`;
    btn.textContent = c.label;
    btn.addEventListener('click', () => openExplorerPath(c.path));
    els.breadcrumbBar.appendChild(btn);
  });
}

function filterAndSortItems(rawItems) {
  let items = [...(rawItems || [])];

  if (state.activeFilter === 'folders') items = items.filter((it) => it.isDir);
  else if (state.activeFilter === 'files') items = items.filter((it) => !it.isDir);
  else if (state.activeFilter === 'gt1gb') items = items.filter((it) => (Number(it.size) || 0) >= 1024 ** 3);
  else if (state.activeFilter === 'gt100mb') items = items.filter((it) => (Number(it.size) || 0) >= 100 * 1024 ** 2);
  else if (['video', 'archive', 'app'].includes(state.activeFilter)) {
    items = items.filter((it) => !it.isDir && it.category === state.activeFilter);
  }

  const cmp = {
    'size-desc': (a, b) => (b.size || 0) - (a.size || 0),
    'size-asc': (a, b) => (a.size || 0) - (b.size || 0),
    'name-asc': (a, b) => String(a.name).localeCompare(String(b.name), 'tr'),
    'name-desc': (a, b) => String(b.name).localeCompare(String(a.name), 'tr'),
    'date-desc': (a, b) => (b.modifiedMs || 0) - (a.modifiedMs || 0),
    'count-desc': (a, b) => (b.fileCount || 0) - (a.fileCount || 0),
  }[state.sortBy] || ((a, b) => (b.size || 0) - (a.size || 0));

  items.sort(cmp);
  return items;
}

function renderItemCollection(items, parentTotalBytes, options = {}) {
  const { showParentRow = false, parentPath = null, showFullPathSub = false } = options;
  state.currentItems = items;

  els.fileGrid.classList.remove('hidden');
  els.fileGrid.className = state.layoutMode === 'grid' ? 'file-grid' : 'file-list';
  els.fileGrid.innerHTML = '';

  const denom = Math.max(parentTotalBytes || 0, items.reduce((s, it) => s + (Number(it.size) || 0), 0), 1);

  if (state.showTreemap && items.length > 0 && state.view !== 'overview' && state.view !== 'cleanup') {
    els.treemapSection.classList.remove('hidden');
    els.treemapSub.textContent = `${items.length} öğeden en büyükleri — klasöre girmek veya incelemek için tıklayın`;
    renderTreemap(els.treemapCanvas, els.treemapHoverInfo, items, denom, (it) => {
      if (it.isDir) openExplorerPath(it.path);
      else inspectItem(it, denom);
    });
  } else {
    els.treemapSection.classList.add('hidden');
  }

  if (items.length === 0 && !showParentRow) {
    els.fileGrid.classList.add('hidden');
    els.emptyState.classList.remove('hidden');
    els.emptyTitle.textContent = 'Bu Filtrede Öğe Bulunamadı';
    els.emptyDesc.textContent = 'Filtreyi "Tümü" olarak değiştirebilir veya başka bir klasör/sürücü tarayabilirsiniz.';
    return;
  }
  els.emptyState.classList.add('hidden');

  if (state.layoutMode === 'list') {
    const header = document.createElement('div');
    header.className = 'list-header-row';
    header.innerHTML = `
      <span>Ad / Konum</span>
      <span>Alan Payı</span>
      <span>Boyut</span>
      <span class="list-col-date">Değişiklik</span>
      <span style="text-align:right;">İşlemler</span>`;
    els.fileGrid.appendChild(header);

    if (showParentRow && parentPath) {
      const upRow = document.createElement('div');
      upRow.className = 'file-row';
      upRow.innerHTML = `
        <div class="row-main">
          <div class="row-thumb-box accent-folder">${ICONS.up}</div>
          <div class="row-title-wrap">
            <div class="row-title">.. (Üst Klasöre Çık)</div>
            <div class="row-path-sub mono">${escapeHtml(parentPath)}</div>
          </div>
        </div>
        <div></div><div></div><div class="row-col-date"></div><div></div>`;
      upRow.addEventListener('click', () => openExplorerPath(parentPath));
      els.fileGrid.appendChild(upRow);
    }

    for (const item of items) {
      const pct = Math.min(100, Math.max(0, ((Number(item.size) || 0) / denom) * 100));
      const pctText = formatPercent(item.size, denom);
      const isSelected = state.selectedPaths.has(item.path);
      const accent = item.isDir ? 'accent-folder' : getCategoryMeta(item.category).accent;
      const safety = assessPathSafety(item.path);
      const isImg = !item.isDir && isImageFile(item.name);

      const row = document.createElement('div');
      row.className = `file-row ${isSelected ? 'is-selected' : ''}`;
      row.dataset.itemPath = item.path;

      const subInfo = showFullPathSub
        ? escapeHtml(item.parent || item.path)
        : item.isDir
          ? `${formatNumber(item.fileCount || 0)} dosya • ${formatNumber(item.dirCount || 0)} alt klasör`
          : `${getCategoryMeta(item.category).label}${item.ext ? ` (${item.ext})` : ''}`;

      row.innerHTML = `
        <div class="row-main">
          <button type="button" class="row-check" title="Seç">${ICONS.check}</button>
          <div class="row-thumb-box ${accent}">
            ${isImg ? `<img src="/api/thumb?path=${encodeURIComponent(item.path)}" loading="lazy" onerror="this.remove()">` : ''}
            ${getItemIconSvg(item)}
          </div>
          <div class="row-title-wrap">
            <div class="row-title">
              <span style="overflow:hidden;text-overflow:ellipsis;">${escapeHtml(item.name)}</span>
              ${item.accessDenied ? `<span class="row-badge-mini">Erişim Kısıtlı</span>` : ''}
              ${safety.level === 'danger' ? `<span class="row-badge-mini is-sys">Sistem</span>` : ''}
            </div>
            <div class="row-path-sub ${showFullPathSub ? 'mono' : ''}">${subInfo}</div>
          </div>
        </div>
        <div class="row-col-bar">
          <div class="size-bar-track">
            <div class="size-bar-fill ${pct >= 35 ? 'is-high' : ''}" style="width:${pct.toFixed(1)}%"></div>
          </div>
          <span class="size-bar-pct">${pctText}</span>
        </div>
        <div class="row-col-size">${formatBytes(item.size)}</div>
        <div class="row-col-date">${formatDate(item.modifiedMs)}</div>
        <div class="row-actions">
          <button type="button" class="row-icon-btn is-explorer" data-btn="explorer" title="Windows Gezgini'nde Aç">${ICONS.explorer}</button>
          <button type="button" class="row-icon-btn is-danger" data-btn="delete" title="Sil / Geri Dönüşüm">${ICONS.trash}</button>
          <button type="button" class="row-icon-btn" data-btn="info" title="Detaylar">${ICONS.info}</button>
        </div>`;

      bindItemRowEvents(row, item, denom);
      els.fileGrid.appendChild(row);
    }
  } else {
    // GRID VIEW (REDA Cloud Unlimited Media Cards)
    for (const item of items) {
      const pct = Math.min(100, Math.max(0, ((Number(item.size) || 0) / denom) * 100));
      const pctText = formatPercent(item.size, denom);
      const isSelected = state.selectedPaths.has(item.path);
      const accent = item.isDir ? 'accent-folder' : getCategoryMeta(item.category).accent;
      const isImg = !item.isDir && isImageFile(item.name);

      const card = document.createElement('div');
      card.className = `file-card ${isSelected ? 'is-selected' : ''}`;
      card.dataset.itemPath = item.path;

      card.innerHTML = `
        <div class="card-stage ${accent}">
          ${isImg ? `<img class="card-thumb" src="/api/thumb?path=${encodeURIComponent(item.path)}" loading="lazy" onerror="this.remove()">` : `<div style="transform:scale(1.6);">${getItemIconSvg(item)}</div>`}
          <div class="card-overlay-top">
            <button type="button" class="card-check-btn" title="Seç">${ICONS.check}</button>
            <span class="card-pct-pill">${pctText}</span>
          </div>
          <div class="card-hover-actions">
            <button type="button" class="card-quick-btn" data-btn="explorer" title="Windows Gezgini'nde Aç">${ICONS.explorer}</button>
            <button type="button" class="card-quick-btn is-danger" data-btn="delete" title="Sil">${ICONS.trash}</button>
          </div>
          <span class="card-size-pill">${formatBytes(item.size)}</span>
        </div>
        <div class="card-usage-strip"><div class="card-usage-fill" style="width:${pct.toFixed(1)}%"></div></div>
        <div class="card-footer">
          <div class="card-meta">
            <div class="card-title" title="${escapeHtml(item.name)}">${escapeHtml(item.name)}</div>
            <div class="card-sub">${item.isDir ? `${formatNumber(item.fileCount || 0)} dosya` : escapeHtml(item.ext || getCategoryMeta(item.category).label)}</div>
          </div>
        </div>`;

      bindItemRowEvents(card, item, denom);
      els.fileGrid.appendChild(card);
    }
  }
}

function bindItemRowEvents(el, item, denom) {
  const checkBtn = el.querySelector('.row-check, .card-check-btn');
  if (checkBtn) {
    checkBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      toggleSelectPath(item.path);
    });
  }

  const expBtn = el.querySelector('[data-btn="explorer"]');
  if (expBtn) {
    expBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      openInExplorer(item.path, false);
    });
  }

  const delBtn = el.querySelector('[data-btn="delete"]');
  if (delBtn) {
    delBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      promptDelete([item], false);
    });
  }

  const infoBtn = el.querySelector('[data-btn="info"]');
  if (infoBtn) {
    infoBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      inspectItem(item, denom);
    });
  }

  el.addEventListener('click', (e) => {
    if (e.ctrlKey || e.metaKey || state.selectionMode) {
      toggleSelectPath(item.path);
      return;
    }
    inspectItem(item, denom);
  });

  el.addEventListener('dblclick', () => {
    if (item.isDir) openExplorerPath(item.path);
    else openNativeFile(item.path);
  });

  el.addEventListener('contextmenu', (e) => showContextMenu(e, item));
}

function renderOverviewDashboard() {
  els.overviewSection.classList.remove('hidden');
  els.fileGrid.classList.add('hidden');
  els.cleanupSection.classList.add('hidden');
  els.treemapSection.classList.add('hidden');
  els.breadcrumbBar.classList.add('hidden');
  els.filterBar.classList.add('hidden');
  els.emptyState.classList.add('hidden');
  els.sortPillWrap.classList.add('hidden');
  els.btnOpenCurrentExplorer.classList.add('hidden');

  els.pageTitle.textContent = 'Genel Bakış & Sürücüler';
  els.pageSubtitle.textContent = `${state.machineName || 'Bilgisayar'} • Hangi klasörün ve dosyanın ne kadar yer kapladığını saniyeler içinde tespit edin`;

  const totalCap = state.drives.reduce((s, d) => s + (d.totalBytes || 0), 0);
  const totalUsed = state.drives.reduce((s, d) => s + (d.usedBytes || 0), 0);
  const totalFree = state.drives.reduce((s, d) => s + (d.freeBytes || 0), 0);
  const totalJunk = state.smartJunk.reduce((s, it) => s + (it.bytes || 0), 0);

  let html = `
    <div class="stats-ribbon">
      <div class="stat-card">
        <span class="stat-card-label">Toplam Kullanılan</span>
        <span class="stat-card-val">${formatBytes(totalUsed)}</span>
        <span class="stat-card-sub">Toplam ${formatBytes(totalCap)} kapasite</span>
      </div>
      <div class="stat-card">
        <span class="stat-card-label">Kalan Boş Alan</span>
        <span class="stat-card-val" style="color:${totalFree < 25 * 1024 ** 3 ? 'var(--red)' : 'var(--emerald)'};">${formatBytes(totalFree)}</span>
        <span class="stat-card-sub">${state.drives.length} yerel sürücü aktif</span>
      </div>
      <div class="stat-card" style="cursor:pointer;" id="ov-go-cleanup">
        <span class="stat-card-label">Tespit Edilen Önbellek / Temp</span>
        <span class="stat-card-val" style="color:var(--emerald);">${formatBytes(totalJunk)}</span>
        <span class="stat-card-sub">Akıllı Temizlik sekmesinde incele →</span>
      </div>
      <div class="stat-card">
        <span class="stat-card-label">Bu Oturumda Açılan</span>
        <span class="stat-card-val" style="color:var(--accent-text);">${formatBytes(state.freedSessionBytes)}</span>
        <span class="stat-card-sub">${state.isAdmin ? 'Tam Erişim (Yönetici)' : 'Standart Erişim Modu'}</span>
      </div>
    </div>

    <div>
      <div class="section-subhead">
        <h2>Bilgisayar Sürücüleri</h2>
        ${!state.isAdmin ? `<button type="button" class="btn btn-warning-outline btn-sm" id="ov-admin-btn">Yönetici Modu (Tam Erişim)</button>` : ''}
      </div>
      <div class="drives-grid">
        ${state.drives
          .map((d) => {
            const isCrit = d.usedPercent >= 85;
            const isScanned = state.scanSummary && state.scanSummary.rootPath.toLowerCase() === d.name.toLowerCase();
            return `
              <div class="drive-card ${isCrit ? 'is-critical' : ''}">
                <div class="drive-card-top">
                  <div class="drive-card-id">
                    <div class="drive-letter-box">${escapeHtml(d.letter)}:</div>
                    <div>
                      <div class="drive-title">${escapeHtml(d.label)} (${escapeHtml(d.name)})</div>
                      <div class="drive-meta">${escapeHtml(d.format)} • ${escapeHtml(d.type)} ${isCrit ? '• Alan Kritik Düzeyde Dolu!' : ''}</div>
                    </div>
                  </div>
                  <span class="drive-pct-pill">%${d.usedPercent.toFixed(1)}</span>
                </div>
                <div class="drive-bar-track">
                  <div class="drive-bar-fill" style="width:${Math.min(100, d.usedPercent)}%"></div>
                </div>
                <div class="drive-space-row">
                  <span>Kullanılan: <strong>${formatBytes(d.usedBytes)}</strong></span>
                  <span>Boş: <strong style="color:${isCrit ? 'var(--red)' : 'var(--emerald)'};">${formatBytes(d.freeBytes)}</strong></span>
                </div>
                <div class="drive-actions">
                  <button type="button" class="btn btn-primary btn-sm" data-scan-drive="${escapeHtml(d.name)}" style="flex:1;">
                    ${ICONS.scan}<span>${isScanned ? 'Tekrar Tara' : 'Derinlemesine Tara'}</span>
                  </button>
                  ${isScanned ? `<button type="button" class="btn btn-secondary btn-sm" data-browse-drive="${escapeHtml(d.name)}">Klasörlere Gir</button>` : ''}
                  <button type="button" class="btn btn-secondary btn-sm" data-exp-drive="${escapeHtml(d.name)}" title="Windows Gezgini'nde Aç">${ICONS.explorer}</button>
                </div>
              </div>`;
          })
          .join('')}
      </div>
    </div>`;

  // If a scan has completed, show a quick preview of the Top 8 biggest folders right on Overview!
  if (state.scanSummary && (state.scanSummary.largestFolders || []).length > 0) {
    const topF = state.scanSummary.largestFolders.slice(0, 8);
    html += `
      <div>
        <div class="section-subhead">
          <h2>${escapeHtml(state.scanSummary.rootPath)} — En Çok Yer Kaplayan Klasörler</h2>
          <button type="button" class="btn btn-secondary btn-sm" id="ov-see-all-folders">Tümünü Gör →</button>
        </div>
        <div class="file-list" id="ov-top-folders-list"></div>
      </div>`;
  }

  els.overviewSection.innerHTML = html;

  $('ov-go-cleanup')?.addEventListener('click', () => {
    state.view = 'cleanup';
    renderCurrentView();
  });
  $('ov-admin-btn')?.addEventListener('click', requestAdminMode);
  $('ov-see-all-folders')?.addEventListener('click', () => {
    state.view = 'largest-folders';
    renderCurrentView();
  });

  els.overviewSection.querySelectorAll('[data-scan-drive]').forEach((b) => {
    b.addEventListener('click', () => startDriveScan(b.dataset.scanDrive));
  });
  els.overviewSection.querySelectorAll('[data-browse-drive]').forEach((b) => {
    b.addEventListener('click', () => openExplorerPath(b.dataset.browseDrive));
  });
  els.overviewSection.querySelectorAll('[data-exp-drive]').forEach((b) => {
    b.addEventListener('click', () => openInExplorer(b.dataset.expDrive, true));
  });

  const topListEl = $('ov-top-folders-list');
  if (topListEl && state.scanSummary) {
    const denom = state.scanSummary.totalBytes || 1;
    state.scanSummary.largestFolders.slice(0, 8).forEach((d) => {
      const item = { ...d, isDir: true };
      const pct = Math.min(100, (d.size / denom) * 100);
      const row = document.createElement('div');
      row.className = 'file-row';
      row.innerHTML = `
        <div class="row-main">
          <div class="row-thumb-box accent-folder">${ICONS.folder}</div>
          <div class="row-title-wrap">
            <div class="row-title">${escapeHtml(d.name)}</div>
            <div class="row-path-sub mono">${escapeHtml(d.path)}</div>
          </div>
        </div>
        <div class="row-col-bar">
          <div class="size-bar-track"><div class="size-bar-fill ${pct >= 25 ? 'is-high' : ''}" style="width:${pct.toFixed(1)}%"></div></div>
          <span class="size-bar-pct">${formatPercent(d.size, denom)}</span>
        </div>
        <div class="row-col-size">${formatBytes(d.size)}</div>
        <div class="row-col-date">${formatNumber(d.fileCount)} dosya</div>
        <div class="row-actions">
          <button type="button" class="row-icon-btn is-explorer" data-btn="explorer" title="Windows Gezgini'nde Aç">${ICONS.explorer}</button>
          <button type="button" class="row-icon-btn is-danger" data-btn="delete" title="Sil">${ICONS.trash}</button>
        </div>`;
      bindItemRowEvents(row, item, denom);
      topListEl.appendChild(row);
    });
  }
}

function renderCleanupView() {
  els.overviewSection.classList.add('hidden');
  els.fileGrid.classList.add('hidden');
  els.treemapSection.classList.add('hidden');
  els.breadcrumbBar.classList.add('hidden');
  els.filterBar.classList.add('hidden');
  els.emptyState.classList.add('hidden');
  els.sortPillWrap.classList.add('hidden');
  els.btnOpenCurrentExplorer.classList.add('hidden');
  els.cleanupSection.classList.remove('hidden');

  els.pageTitle.textContent = 'Akıllı Temizlik & Önbellekler';
  els.pageSubtitle.textContent = 'Geçici dosyalar, geliştirici önbellekleri, indirmeler ve Geri Dönüşüm Kutusu';

  const totalJunk = state.smartJunk.reduce((s, it) => s + (Number(it.bytes) || 0), 0);
  const discovered = state.scanSummary?.detectedCaches || [];
  const totalDiscovered = discovered.reduce((s, it) => s + (Number(it.size) || 0), 0);

  let html = `
    <div class="cleanup-hero">
      <div>
        <div style="font-size:12px;font-weight:700;text-transform:uppercase;letter-spacing:0.06em;color:var(--emerald);">Hızlı Kazanılabilir Alan</div>
        <div class="mono" style="font-size:26px;font-weight:800;margin-top:4px;">${formatBytes(totalJunk)}</div>
        <div style="font-size:12.5px;color:var(--text-secondary);margin-top:3px;">Her klasörü önce Windows Gezgini'nde görebilir veya tek tıkla güvenle temizleyebilirsiniz.</div>
      </div>
      <div style="display:flex;gap:8px;flex-wrap:wrap;">
        <button type="button" class="btn btn-secondary" id="btn-cleanup-rescan">Önbellekleri Yeniden Ölç</button>
        <button type="button" class="btn btn-emerald" id="btn-cleanup-empty-rb">Geri Dönüşümü Boşalt</button>
      </div>
    </div>

    <div class="cleanup-grid">
      ${state.smartJunk
        .map((item) => {
          const safetyLabel = item.safety === 'safe' ? 'Güvenle Temizlenebilir' : item.safety === 'review' ? 'İnceleyerek Silin' : 'Dikkatli Temizleyin';
          return `
            <div class="cleanup-card">
              <div class="cleanup-card-head">
                <div class="cleanup-card-title">${escapeHtml(item.title)}</div>
                <div class="cleanup-card-size">${formatBytes(item.bytes)}</div>
              </div>
              <div class="cleanup-card-desc">${escapeHtml(item.desc)}</div>
              <div class="cleanup-card-path" title="${escapeHtml(item.path)}">${escapeHtml(item.path)}</div>
              <div class="cleanup-card-foot">
                <span class="safety-pill ${escapeHtml(item.safety)}">${safetyLabel}</span>
                <div style="display:flex;gap:6px;">
                  ${item.isRecycleBin
                    ? `<button type="button" class="btn btn-danger-outline btn-sm" data-empty-rb="1" ${item.bytes <= 0 ? 'disabled' : ''}>Boşalt</button>`
                    : `
                      <button type="button" class="btn btn-secondary btn-sm" data-junk-exp="${escapeHtml(item.path)}" title="Windows Gezgini'nde Aç">${ICONS.explorer}<span>Gezgin</span></button>
                      <button type="button" class="btn btn-secondary btn-sm" data-junk-browse="${escapeHtml(item.path)}">İncele</button>
                      ${item.safety !== 'review' ? `<button type="button" class="btn btn-danger-outline btn-sm" data-junk-clean="${escapeHtml(item.id)}" ${item.bytes <= 0 ? 'disabled' : ''}>Temizle</button>` : ''}
                    `}
                </div>
              </div>
            </div>`;
        })
        .join('')}
    </div>`;

  if (discovered.length > 0) {
    html += `
      <div style="margin-top:8px;">
        <div class="section-subhead">
          <h2>Tarama Sırasında Bulunan Büyük Önbellek / node_modules Klasörleri (${formatBytes(totalDiscovered)})</h2>
        </div>
        <div class="file-list" id="discovered-caches-list"></div>
      </div>`;
  }

  els.cleanupSection.innerHTML = html;

  $('btn-cleanup-rescan')?.addEventListener('click', loadSmartJunk);
  $('btn-cleanup-empty-rb')?.addEventListener('click', emptyRecycleBin);

  els.cleanupSection.querySelectorAll('[data-empty-rb]').forEach((b) => b.addEventListener('click', emptyRecycleBin));
  els.cleanupSection.querySelectorAll('[data-junk-exp]').forEach((b) => b.addEventListener('click', () => openInExplorer(b.dataset.junkExp, true)));
  els.cleanupSection.querySelectorAll('[data-junk-browse]').forEach((b) => b.addEventListener('click', () => openExplorerPath(b.dataset.junkBrowse)));
  els.cleanupSection.querySelectorAll('[data-junk-clean]').forEach((b) => {
    b.addEventListener('click', () => {
      const target = state.smartJunk.find((x) => x.id === b.dataset.junkClean);
      if (target) cleanFolderContents(target);
    });
  });

  const discList = $('discovered-caches-list');
  if (discList && discovered.length > 0) {
    const denom = totalDiscovered || 1;
    discovered.slice(0, 60).forEach((c) => {
      const item = { ...c, isDir: true };
      const pct = Math.min(100, (c.size / denom) * 100);
      const row = document.createElement('div');
      row.className = 'file-row';
      row.innerHTML = `
        <div class="row-main">
          <div class="row-thumb-box accent-code">${ICONS.folder}</div>
          <div class="row-title-wrap">
            <div class="row-title">${escapeHtml(c.name)} <span class="row-badge-mini">${escapeHtml(c.reason)}</span></div>
            <div class="row-path-sub mono">${escapeHtml(c.path)}</div>
          </div>
        </div>
        <div class="row-col-bar">
          <div class="size-bar-track"><div class="size-bar-fill" style="width:${pct.toFixed(1)}%"></div></div>
          <span class="size-bar-pct">${formatPercent(c.size, denom)}</span>
        </div>
        <div class="row-col-size">${formatBytes(c.size)}</div>
        <div class="row-col-date">${formatNumber(c.fileCount)} dosya</div>
        <div class="row-actions">
          <button type="button" class="row-icon-btn is-explorer" data-btn="explorer" title="Windows Gezgini'nde Aç">${ICONS.explorer}</button>
          <button type="button" class="row-icon-btn is-danger" data-btn="delete" title="Sil">${ICONS.trash}</button>
        </div>`;
      bindItemRowEvents(row, item, denom);
      discList.appendChild(row);
    });
  }
}

async function renderCurrentView() {
  updateNavActiveState();

  if (state.view === 'overview') {
    renderOverviewDashboard();
    return;
  }

  if (state.view === 'cleanup') {
    renderCleanupView();
    return;
  }

  els.overviewSection.classList.add('hidden');
  els.cleanupSection.classList.add('hidden');
  els.sortPillWrap.classList.remove('hidden');

  // Search View
  if (state.view === 'search') {
    els.breadcrumbBar.classList.add('hidden');
    els.filterBar.classList.remove('hidden');
    els.btnOpenCurrentExplorer.classList.add('hidden');
    els.pageTitle.textContent = `Arama: "${state.searchQuery}"`;

    if (!state.scanSummary) {
      els.fileGrid.classList.add('hidden');
      els.treemapSection.classList.add('hidden');
      els.emptyState.classList.remove('hidden');
      els.emptyTitle.textContent = 'Arama İçin Önce Bir Disk Tarayın';
      els.emptyDesc.textContent = 'C:\\ Tara butonuna basarak tüm disk indeksini saniyeler içinde oluşturun.';
      return;
    }

    const res = await api(`/api/search?q=${encodeURIComponent(state.searchQuery)}`);
    const items = filterAndSortItems(res.items || []);
    els.pageSubtitle.textContent = `${items.length} eşleşen öğe bulundu (${state.scanSummary.rootPath})`;
    renderItemCollection(items, state.scanSummary.totalBytes, { showFullPathSub: true });
    return;
  }

  // Category View
  if (state.view === 'category' && state.activeCategory) {
    els.breadcrumbBar.classList.add('hidden');
    els.filterBar.classList.add('hidden');
    els.btnOpenCurrentExplorer.classList.add('hidden');
    const meta = getCategoryMeta(state.activeCategory);
    els.pageTitle.textContent = meta.label;

    if (!state.scanSummary) {
      els.fileGrid.classList.add('hidden');
      els.treemapSection.classList.add('hidden');
      els.emptyState.classList.remove('hidden');
      els.emptyTitle.textContent = 'Kategori Analizi İçin Tarama Gerekli';
      els.emptyDesc.textContent = `Bilgisayarınızdaki en büyük ${meta.label.toLowerCase()} dosyalarını görmek için önce bir sürücü tarayın.`;
      return;
    }

    const res = await api(`/api/search?category=${encodeURIComponent(state.activeCategory)}`);
    const items = filterAndSortItems(res.items || []);
    const catTotal = state.scanSummary.categories?.[state.activeCategory]?.bytes || 0;
    els.pageSubtitle.textContent = `${state.scanSummary.rootPath} içinde toplam ${formatBytes(catTotal)} (${formatNumber(state.scanSummary.categories?.[state.activeCategory]?.count || 0)} dosya) — en büyükleri gösteriliyor`;
    renderItemCollection(items, catTotal, { showFullPathSub: true });
    return;
  }

  // Largest Files View
  if (state.view === 'largest-files') {
    els.breadcrumbBar.classList.add('hidden');
    els.filterBar.classList.remove('hidden');
    els.btnOpenCurrentExplorer.classList.add('hidden');
    els.pageTitle.textContent = 'En Büyük Dosyalar';

    if (!state.scanSummary) {
      els.fileGrid.classList.add('hidden');
      els.treemapSection.classList.add('hidden');
      els.emptyState.classList.remove('hidden');
      els.emptyTitle.textContent = 'Henüz Sürücü Taranmadı';
      els.emptyDesc.textContent = 'Bilgisayarınızdaki en büyük dosyaları tespit etmek için C:\\ Tara butonuna basın.';
      return;
    }

    const raw = (state.scanSummary.largestFiles || []).map((f) => ({ ...f, isDir: false }));
    const items = filterAndSortItems(raw);
    els.pageSubtitle.textContent = `${state.scanSummary.rootPath} içindeki en büyük ${items.length} dosya (> 10 MB)`;
    renderItemCollection(items, state.scanSummary.totalBytes, { showFullPathSub: true });
    return;
  }

  // Largest Folders View
  if (state.view === 'largest-folders') {
    els.breadcrumbBar.classList.add('hidden');
    els.filterBar.classList.add('hidden');
    els.btnOpenCurrentExplorer.classList.add('hidden');
    els.pageTitle.textContent = 'En Çok Yer Kaplayan Klasörler';

    if (!state.scanSummary) {
      els.fileGrid.classList.add('hidden');
      els.treemapSection.classList.add('hidden');
      els.emptyState.classList.remove('hidden');
      els.emptyTitle.textContent = 'Henüz Sürücü Taranmadı';
      els.emptyDesc.textContent = 'En büyük klasörleri görmek için önce bir sürücü tarayın.';
      return;
    }

    const raw = (state.scanSummary.largestFolders || []).map((d) => ({ ...d, isDir: true }));
    const items = filterAndSortItems(raw);
    els.pageSubtitle.textContent = `${state.scanSummary.rootPath} içindeki en büyük ${items.length} klasör (> 50 MB) — içine girmek için çift tıklayın`;
    renderItemCollection(items, state.scanSummary.totalBytes, { showFullPathSub: true });
    return;
  }

  // Folder Explorer View
  if (state.view === 'explorer') {
    if (!state.currentNode) {
      if (state.scanSummary) {
        await openExplorerPath(state.scanSummary.rootPath);
        return;
      }
      els.breadcrumbBar.classList.add('hidden');
      els.filterBar.classList.add('hidden');
      els.fileGrid.classList.add('hidden');
      els.treemapSection.classList.add('hidden');
      els.btnOpenCurrentExplorer.classList.add('hidden');
      els.emptyState.classList.remove('hidden');
      els.pageTitle.textContent = 'Klasör Gezgini';
      els.pageSubtitle.textContent = 'Klasör boyutlarını incelemek için bir sürücü tarayın';
      els.emptyTitle.textContent = 'Klasör Gezgini Hazır';
      els.emptyDesc.textContent = 'Tüm klasörlerin gerçek boyutlarını görmek için sol üstten C:\\ Tara veya Klasör Seç butonuna basın.';
      return;
    }

    const node = state.currentNode;
    els.pageTitle.textContent = node.name || node.path;
    els.pageSubtitle.textContent = `${formatBytes(node.size)} • ${formatNumber(node.fileCount || 0)} dosya, ${formatNumber(node.dirCount || 0)} klasör${node.accessDenied ? ' • Bazı alt öğeler için Yönetici izni gerekli' : ''}`;
    els.btnOpenCurrentExplorer.classList.remove('hidden');
    els.filterBar.classList.remove('hidden');
    renderBreadcrumbs(node.path);

    const isRootDrive = node.path.length <= 3;
    const parentPath = isRootDrive ? null : node.path.replace(/\\[^\\]+$/, '') || null;
    const fixedParent = parentPath && parentPath.length === 2 && parentPath[1] === ':' ? parentPath + '\\' : parentPath;

    const items = filterAndSortItems(node.children || []);
    renderItemCollection(items, node.size, {
      showParentRow: Boolean(fixedParent),
      parentPath: fixedParent,
      showFullPathSub: false,
    });
  }
}

// ============================================================================
// ADVANCED ANALYTICS MODAL
// ============================================================================
function openAnalyticsModal() {
  els.analyticsModal.classList.remove('hidden');
  const s = state.scanSummary;

  if (!s) {
    els.analyticsSubtitle.textContent = 'Genel sürücü durumu (detaylı uzantı analizi için bir disk tarayın)';
    const totalUsed = state.drives.reduce((acc, d) => acc + d.usedBytes, 0);
    const totalFree = state.drives.reduce((acc, d) => acc + d.freeBytes, 0);
    els.analyticsBody.innerHTML = `<div id="analytics-donut-slot"></div>`;
    renderDonutChart($('analytics-donut-slot'), [
      ...state.drives.map((d, i) => ({ label: `${d.name} Kullanılan`, value: d.usedBytes, color: i === 0 ? '#3b82f6' : '#8b5cf6' })),
      { label: 'Toplam Boş Alan', value: totalFree, color: '#10b981' },
    ], {
      size: 190,
      strokeWidth: 20,
      centerLabel: formatBytes(totalUsed),
      centerSublabel: 'Kullanılan',
      showLegend: true,
    });
    return;
  }

  els.analyticsSubtitle.textContent = `${s.rootPath} • ${formatBytes(s.totalBytes)} • ${formatNumber(s.totalFiles)} dosya, ${formatNumber(s.totalDirs)} klasör (${(s.elapsedMs / 1000).toFixed(1)} sn)`;

  const catSegs = Object.entries(CATEGORY_META)
    .map(([key, meta]) => ({
      label: meta.label,
      value: Number(s.categories?.[key]?.bytes) || 0,
      color: meta.color,
    }))
    .filter((x) => x.value > 0)
    .sort((a, b) => b.value - a.value);

  const topExtMax = Math.max(...(s.extensions || []).map((e) => e.bytes), 1);

  els.analyticsBody.innerHTML = `
    <div id="analytics-donut-slot"></div>
    ${s.accessDeniedCount > 0 ? `<div class="system-warning-box" style="margin-top:16px;"><div><strong>${formatNumber(s.accessDeniedCount)} korumalı sistem klasörü</strong> standart izinlerle ölçülemedi. Tam ölçüm için sol alttan Yönetici Moduna geçebilirsiniz.</div></div>` : ''}
    <div style="margin-top:20px;">
      <div class="nav-section-label" style="margin-bottom:10px;">En Çok Yer Kaplayan Dosya Uzantıları</div>
      <div class="ext-bars-list">
        ${(s.extensions || []).slice(0, 14).map((e) => {
          const pct = Math.max(2, (e.bytes / topExtMax) * 100);
          return `
            <div class="ext-bar-row">
              <span class="mono" style="font-weight:700;color:var(--accent-text);">${escapeHtml(e.ext)}</span>
              <div class="size-bar-track"><div class="size-bar-fill" style="width:${pct.toFixed(1)}%"></div></div>
              <span class="mono" style="text-align:right;font-weight:700;">${formatBytes(e.bytes)}</span>
            </div>`;
        }).join('')}
      </div>
    </div>`;

    const shortLabel = s.rootPath.length <= 3 ? s.rootPath : (s.rootPath.replace(/\\+$/, '').split('\\').pop() || s.rootPath);
    renderDonutChart($('analytics-donut-slot'), catSegs, {
    size: 190,
    strokeWidth: 20,
    centerLabel: formatBytes(s.totalBytes),
    centerSublabel: shortLabel,
    showLegend: true,
  });
}

function closeMobileSidebar() {
  els.sidebar.classList.remove('is-open');
  els.sidebarOverlay.classList.add('hidden');
}

// ============================================================================
// BUILT-IN AUTO-UPDATER CENTER
// ============================================================================
async function loadAppInfoAndAutoCheck() {
  try {
    const info = await api('/api/app/info');
    if (!info.ok) return;
    state.appInfo = info;

    const verLabel = `v${info.version || '2.0.0'}`;
    if (els.brandVersionPill) els.brandVersionPill.textContent = verLabel;
    if (els.updCurrentVer) els.updCurrentVer.textContent = verLabel;
    if (els.updAdminMode) {
      els.updAdminMode.textContent = info.isAdmin ? 'Otomatik Yönetici (Aktif)' : 'Standart Mod';
      els.updAdminMode.style.color = info.isAdmin ? 'var(--emerald)' : 'var(--amber)';
    }
    if (els.updEngineInfo) {
      els.updEngineInfo.textContent = info.webView2Version
        ? `WebView2 ${info.webView2Version}`
        : 'Yerleşik WebView2';
    }
    if (els.updInstallDir) els.updInstallDir.textContent = info.installDir || '-';

    if (info.update) {
      els.updSourceInput.value = info.update.sourceUrl || 'REDA105/red-pc-stroge';
      els.updAutoCheck.checked = info.update.autoCheckOnStart !== false;
      const autoInst = Boolean(info.update.autoInstallUpdates);
      if (els.updAutoInstall) els.updAutoInstall.checked = autoInst;
      if (els.updPromptAutoInstall) els.updPromptAutoInstall.checked = autoInst;
    }

    if (info.justUpdatedVersion) {
      notify(`RED Pc Stroge v${info.version} sürümüne başarıyla güncellendi!`, 'success');
      logActivity('Uygulama Güncellendi', `Yeni sürüm: v${info.version}`, 0, 'success');
    }

    // Automatic GitHub update check on every startup
    if (!info.update || info.update.autoCheckOnStart !== false) {
      setTimeout(() => checkUpdates(true, true), 1000);
    }
  } catch {}
}

function openUpdateModal() {
  els.updateModal.classList.remove('hidden');
  if (!state.appInfo) loadAppInfoAndAutoCheck();
}

function closeUpdateModal() {
  if (state.isUpdating) return;
  els.updateModal.classList.add('hidden');
}

function setUpdateStatusUI(title, desc, pillText, pillClass = '', isAvailable = false) {
  els.updStatusTitle.textContent = title;
  els.updStatusDesc.textContent = desc;
  els.updStatusPill.textContent = pillText;
  els.updStatusPill.className = 'update-status-pill' + (pillClass ? ' ' + pillClass : '');
  els.updStatusCard.classList.toggle('is-available', isAvailable);
}

function openUpdatePromptModal(res) {
  if (!res || !res.hasUpdate || state.isUpdating) return;
  if (!els.updateModal.classList.contains('hidden')) return;
  els.updPromptOld.textContent = `v${res.currentVersion}`;
  els.updPromptNew.textContent = `v${res.latestVersion}`;
  els.updPromptSize.textContent = res.fileSize > 0 ? formatBytes(res.fileSize) : '';
  els.updPromptSub.textContent = `REDA105/red-pc-stroge üzerinde v${res.latestVersion} sürümü hazır.`;
  if (res.notes) {
    els.updPromptNotes.textContent = res.notes;
    els.updPromptNotes.classList.remove('hidden');
  } else {
    els.updPromptNotes.classList.add('hidden');
  }
  els.updatePromptModal.classList.remove('hidden');
}

function closeUpdatePromptModal() {
  els.updatePromptModal.classList.add('hidden');
}

async function checkUpdates(silent = false, fromStartup = false) {
  if (state.isUpdating) return;
  if (!silent) {
    els.btnUpdCheck.disabled = true;
    els.btnUpdCheck.textContent = 'Kontrol ediliyor...';
    setUpdateStatusUI('Güncellemeler denetleniyor...', 'Yapılandırılan güncelleme kaynağı kontrol ediliyor.', 'Kontrol...', '');
  }
  try {
    const sourceUrl = els.updSourceInput.value.trim();
    const res = await api('/api/update/check', {
      method: 'POST',
      body: JSON.stringify(sourceUrl ? { sourceUrl } : {}),
    });
    state.updateCheck = res;

    if (!res.configured) {
      els.btnUpdInstallOnline.classList.add('hidden');
      els.updReleaseNotes.classList.add('hidden');
      if (!silent) {
        setUpdateStatusUI('Çevrimiçi kaynak tanımlı değil', res.message, 'Yapılandırılmadı', '');
      }
      return;
    }

    if (res.hasUpdate) {
      els.updateBadgeDot.classList.remove('hidden');
      els.brandVersionPill.classList.add('has-update');
      els.brandVersionPill.textContent = `v${res.latestVersion} hazır`;
      els.btnUpdInstallOnline.classList.remove('hidden');
      els.btnUpdInstallOnline.disabled = !res.downloadUrl;

      const sizeTxt = res.fileSize > 0 ? ` (${formatBytes(res.fileSize)})` : '';
      setUpdateStatusUI(
        `Yeni Sürüm Mevcut: v${res.latestVersion}`,
        `Mevcut: v${res.currentVersion} → Yeni: v${res.latestVersion}${sizeTxt}. Tek tıkla yerinde güncellenebilir.`,
        'Yeni Sürüm',
        'is-new',
        true
      );
      if (res.notes) {
        els.updReleaseNotes.textContent = res.notes;
        els.updReleaseNotes.classList.remove('hidden');
      } else {
        els.updReleaseNotes.classList.add('hidden');
      }
      if (silent) {
        const autoInst = Boolean(els.updAutoInstall && els.updAutoInstall.checked);
        if (fromStartup && autoInst && res.downloadUrl) {
          notify(`Yeni sürüm (v${res.latestVersion}) otomatik indiriliyor...`, 'info');
          openUpdateModal();
          triggerInstallUpdate(res.downloadUrl, res.sha256, res.latestVersion);
        } else if (fromStartup) {
          openUpdatePromptModal(res);
        } else {
          notify(`Yeni RED Pc Stroge sürümü hazır: v${res.latestVersion}`, 'info');
        }
      }
    } else {
      els.updateBadgeDot.classList.add('hidden');
      els.brandVersionPill.classList.remove('has-update');
      els.brandVersionPill.textContent = `v${res.currentVersion}`;
      els.btnUpdInstallOnline.classList.add('hidden');
      els.updReleaseNotes.classList.add('hidden');
      if (!silent) {
        setUpdateStatusUI(
          'Uygulamanız Güncel',
          `En son sürümü kullanıyorsunuz (v${res.currentVersion}).`,
          'Güncel',
          'is-ok',
          false
        );
      }
    }
  } catch (err) {
    if (!silent) {
      setUpdateStatusUI('Kontrol başarısız', err.message, 'Hata', 'is-err', false);
      notify('Güncelleme kontrolü başarısız: ' + err.message, 'error');
    }
  } finally {
    if (!silent) {
      els.btnUpdCheck.disabled = false;
      els.btnUpdCheck.textContent = 'Güncellemeleri Denetle';
    }
  }
}

async function saveUpdateConfig(silentToast = false, recheck = true) {
  try {
    const sourceUrl = els.updSourceInput.value.trim() || 'REDA105/red-pc-stroge';
    const autoCheckOnStart = Boolean(els.updAutoCheck.checked);
    const autoInstallUpdates = Boolean(els.updAutoInstall && els.updAutoInstall.checked);
    await api('/api/update/config', {
      method: 'POST',
      body: JSON.stringify({ sourceUrl, autoCheckOnStart, autoInstallUpdates }),
    });
    if (!silentToast) notify('Güncelleme ayarları kaydedildi.', 'success');
    if (recheck && sourceUrl) {
      await checkUpdates(false);
    }
  } catch (err) {
    notify('Ayar kaydedilemedi: ' + err.message, 'error');
  }
}

async function triggerInstallUpdate(downloadUrl, sha256, version) {
  if (!downloadUrl || state.isUpdating) return;
  state.isUpdating = true;
  els.btnUpdCheck.disabled = true;
  els.btnUpdInstallOnline.disabled = true;
  els.btnUpdPickLocal.disabled = true;
  els.updProgressWrap.classList.remove('hidden');
  els.updProgressBar.style.width = '5%';
  els.updProgressPct.textContent = '5%';
  els.updProgressMsg.textContent = 'Güncelleme başlatılıyor...';

  try {
    const res = await api('/api/update/install', {
      method: 'POST',
      body: JSON.stringify({ downloadUrl, sha256: sha256 || '', version: version || '' }),
    });
    if (!res.ok) throw new Error(res.error || 'Güncelleme başlatılamadı');
  } catch (err) {
    state.isUpdating = false;
    els.btnUpdCheck.disabled = false;
    els.btnUpdInstallOnline.disabled = false;
    els.btnUpdPickLocal.disabled = false;
    setUpdateStatusUI('Güncelleme Hatası', err.message, 'Hata', 'is-err', false);
    notify('Güncelleme hatası: ' + err.message, 'error');
  }
}

function handleUpdateProgressEvent(msg) {
  els.updProgressWrap.classList.remove('hidden');
  const pct = Math.max(0, Math.min(100, Number(msg.percent) || 0));
  els.updProgressBar.style.width = `${pct}%`;
  els.updProgressPct.textContent = `${pct}%`;
  els.updProgressMsg.textContent = msg.message || '';

  if (msg.stage === 'error') {
    state.isUpdating = false;
    els.btnUpdCheck.disabled = false;
    els.btnUpdInstallOnline.disabled = false;
    els.btnUpdPickLocal.disabled = false;
    setUpdateStatusUI('Güncelleme Başarısız', msg.message || 'Bilinmeyen hata', 'Hata', 'is-err', false);
    notify(msg.message || 'Güncelleme başarısız', 'error');
  } else if (msg.stage === 'restarting') {
    setUpdateStatusUI('Güncelleme Hazır — Yeniden Başlatılıyor', 'Yeni sürüm uygulanıyor, pencere birkaç saniye içinde otomatik açılacak...', 'Uygulanıyor', 'is-ok', true);
  }
}

async function pickAndInstallLocalPackage() {
  if (state.isUpdating) return;
  try {
    const pick = await api('/api/update/pick-package', { method: 'POST' });
    if (!pick.ok || pick.cancelled || !pick.path) return;
    setUpdateStatusUI(
      'Yerel Paket Seçildi',
      `${pick.fileName} kurulum klasörüne yerinde uygulanıyor...`,
      'Yükleniyor',
      'is-new',
      true
    );
    await triggerInstallUpdate(pick.path, '', 'yerel');
  } catch (err) {
    notify('Paket seçilemedi: ' + err.message, 'error');
  }
}

// ============================================================================
// EVENT LISTENERS & BOOTSTRAP
// ============================================================================
function bindEvents() {
  // Primary sidebar actions
  els.btnQuickScan.addEventListener('click', () => {
    const firstDrive = state.drives[0]?.name || 'C:\\';
    startDriveScan(firstDrive);
  });
  els.btnPickFolder.addEventListener('click', pickCustomFolderAndScan);
  $('btn-empty-scan').addEventListener('click', () => startDriveScan(state.drives[0]?.name || 'C:\\'));
  $('btn-empty-pick').addEventListener('click', pickCustomFolderAndScan);

  // Drive view toggle
  els.btnDriveGrid.addEventListener('click', () => applyDriveSidebarMode('grid'));
  els.btnDriveList.addEventListener('click', () => applyDriveSidebarMode('list'));
  els.btnRefreshDrives.addEventListener('click', loadDrives);

  // Sidebar navigation
  document.querySelectorAll('#category-nav .nav-item').forEach((btn) => {
    btn.addEventListener('click', () => {
      closeMobileSidebar();
      if (btn.dataset.view) {
        state.view = btn.dataset.view;
        state.activeCategory = null;
        if (state.view === 'overview' || state.view === 'cleanup') closeInspector();
        renderCurrentView();
      } else if (btn.dataset.cat) {
        state.view = 'category';
        state.activeCategory = btn.dataset.cat;
        renderCurrentView();
      }
    });
  });

  // Search box
  let searchTimer = null;
  els.searchInput.addEventListener('input', () => {
    const q = els.searchInput.value.trim();
    els.searchClearBtn.classList.toggle('hidden', !q);
    clearTimeout(searchTimer);
    searchTimer = setTimeout(() => {
      state.searchQuery = q;
      if (q) {
        state.view = 'search';
      } else if (state.view === 'search') {
        state.view = state.currentNode ? 'explorer' : 'overview';
      }
      renderCurrentView();
    }, 220);
  });

  els.searchClearBtn.addEventListener('click', () => {
    els.searchInput.value = '';
    els.searchClearBtn.classList.add('hidden');
    state.searchQuery = '';
    if (state.view === 'search') {
      state.view = state.currentNode ? 'explorer' : 'overview';
      renderCurrentView();
    }
  });

  // Header action buttons
  els.btnSelectionMode.addEventListener('click', () => {
    state.selectionMode = !state.selectionMode;
    document.body.classList.toggle('is-selection-mode', state.selectionMode);
    els.btnSelectionMode.classList.toggle('is-active', state.selectionMode);
    if (!state.selectionMode) clearSelection();
  });

  els.btnTreemapToggle.classList.toggle('is-active', state.showTreemap);
  els.btnTreemapToggle.addEventListener('click', () => {
    state.showTreemap = !state.showTreemap;
    localStorage.setItem('redpc_treemap', state.showTreemap ? '1' : '0');
    els.btnTreemapToggle.classList.toggle('is-active', state.showTreemap);
    renderCurrentView();
  });

  els.btnHeaderCleanup.addEventListener('click', () => {
    state.view = 'cleanup';
    renderCurrentView();
  });

  els.activityToggle.addEventListener('click', () => {
    els.activityDrawer.classList.toggle('is-open');
    els.activityBadge.classList.add('hidden');
  });
  els.sidebarFreedTag.addEventListener('click', () => els.activityDrawer.classList.add('is-open'));
  els.activityClose.addEventListener('click', () => els.activityDrawer.classList.remove('is-open'));

  els.viewToggle.addEventListener('click', () => {
    applyLayoutMode(state.layoutMode === 'list' ? 'grid' : 'list');
  });

  els.themeToggle.addEventListener('click', () => {
    const isDark = document.documentElement.classList.contains('dark');
    applyTheme(isDark ? 'light' : 'dark');
  });

  // Workspace controls
  els.sortSelect.addEventListener('change', () => {
    state.sortBy = els.sortSelect.value;
    renderCurrentView();
  });

  els.btnRefresh.addEventListener('click', async () => {
    els.refreshIcon.classList.add('is-spinning');
    try {
      if (state.view === 'explorer' && state.currentNode) {
        await startDriveScan(state.currentNode.path);
      } else if (state.view === 'cleanup') {
        await loadSmartJunk();
      } else {
        await Promise.all([loadDrives(), loadSmartJunk()]);
      }
    } finally {
      setTimeout(() => els.refreshIcon.classList.remove('is-spinning'), 500);
    }
  });

  els.btnOpenCurrentExplorer.addEventListener('click', () => {
    if (state.currentNode) openInExplorer(state.currentNode.path, true);
  });

  els.btnCancelScan.addEventListener('click', async () => {
    await api('/api/scan/cancel', { method: 'POST' });
    hideScanBanner();
  });

  // Filter chips
  els.filterBar.querySelectorAll('.filter-chip').forEach((chip) => {
    chip.addEventListener('click', () => {
      state.activeFilter = chip.dataset.filter;
      els.filterBar.querySelectorAll('.filter-chip').forEach((c) => c.classList.toggle('is-active', c === chip));
      renderCurrentView();
    });
  });

  // Right Inspector buttons
  els.infoClose.addEventListener('click', closeInspector);
  els.infoExplorerBtn.addEventListener('click', () => {
    if (state.inspectedItem) openInExplorer(state.inspectedItem.path, false);
  });
  els.infoOpenBtn.addEventListener('click', () => {
    if (!state.inspectedItem) return;
    if (state.inspectedItem.isDir) openExplorerPath(state.inspectedItem.path);
    else openNativeFile(state.inspectedItem.path);
  });
  els.infoCopyBtn.addEventListener('click', () => {
    if (state.inspectedItem) copyPathToClipboard(state.inspectedItem.path);
  });
  els.infoScanBtn.addEventListener('click', () => {
    if (state.inspectedItem && state.inspectedItem.isDir) startDriveScan(state.inspectedItem.path);
  });
  els.infoRecycleBtn.addEventListener('click', () => {
    if (state.inspectedItem) promptDelete([state.inspectedItem], false);
  });
  els.infoDeleteBtn.addEventListener('click', () => {
    if (state.inspectedItem) promptDelete([state.inspectedItem], true);
  });

  // Multi-action bar
  $('multi-select-all').addEventListener('click', () => {
    state.currentItems.forEach((it) => state.selectedPaths.add(it.path));
    updateMultiActionBar();
    updateSelectionVisuals();
  });
  $('multi-explorer').addEventListener('click', () => {
    const sel = getSelectedItems();
    if (sel[0]) openInExplorer(sel[0].path, false);
  });
  $('multi-recycle').addEventListener('click', () => promptDelete(getSelectedItems(), false));
  $('multi-delete').addEventListener('click', () => promptDelete(getSelectedItems(), true));
  $('multi-clear').addEventListener('click', clearSelection);

  // Delete modal
  $('delete-modal-close').addEventListener('click', closeDeleteModal);
  $('delete-modal-cancel').addEventListener('click', closeDeleteModal);
  els.deleteModalConfirm.addEventListener('click', executePendingDelete);
  els.deleteModal.addEventListener('click', (e) => { if (e.target === els.deleteModal) closeDeleteModal(); });

  // Analytics modal
  $('btn-open-analytics').addEventListener('click', openAnalyticsModal);
  $('analytics-close').addEventListener('click', () => els.analyticsModal.classList.add('hidden'));
  $('analytics-ok').addEventListener('click', () => els.analyticsModal.classList.add('hidden'));
  els.analyticsModal.addEventListener('click', (e) => { if (e.target === els.analyticsModal) els.analyticsModal.classList.add('hidden'); });

  // Update Center modal
  els.btnUpdateCenter.addEventListener('click', openUpdateModal);
  els.brandVersionPill.addEventListener('click', openUpdateModal);
  $('update-modal-close').addEventListener('click', closeUpdateModal);
  $('update-modal-ok').addEventListener('click', closeUpdateModal);
  els.updateModal.addEventListener('click', (e) => { if (e.target === els.updateModal) closeUpdateModal(); });
  els.btnUpdCheck.addEventListener('click', () => checkUpdates(false));
  els.btnUpdSaveCfg.addEventListener('click', () => saveUpdateConfig(false, true));
  if (els.updAutoInstall) {
    els.updAutoInstall.addEventListener('change', () => {
      if (els.updPromptAutoInstall) els.updPromptAutoInstall.checked = els.updAutoInstall.checked;
      saveUpdateConfig(true, false);
    });
  }
  if (els.updAutoCheck) {
    els.updAutoCheck.addEventListener('change', () => saveUpdateConfig(true, false));
  }
  if (els.updPromptAutoInstall) {
    els.updPromptAutoInstall.addEventListener('change', () => {
      if (els.updAutoInstall) els.updAutoInstall.checked = els.updPromptAutoInstall.checked;
      saveUpdateConfig(true, false);
    });
  }
  els.btnUpdPromptLater.addEventListener('click', closeUpdatePromptModal);
  els.btnUpdPromptNow.addEventListener('click', () => {
    closeUpdatePromptModal();
    if (state.updateCheck && state.updateCheck.downloadUrl) {
      openUpdateModal();
      triggerInstallUpdate(state.updateCheck.downloadUrl, state.updateCheck.sha256, state.updateCheck.latestVersion);
    }
  });
  els.btnUpdPickLocal.addEventListener('click', pickAndInstallLocalPackage);
  els.btnUpdInstallOnline.addEventListener('click', () => {
    if (state.updateCheck && state.updateCheck.downloadUrl) {
      triggerInstallUpdate(state.updateCheck.downloadUrl, state.updateCheck.sha256, state.updateCheck.latestVersion);
    }
  });

  // Admin status pill
  els.connPill.addEventListener('click', requestAdminMode);

  // Mobile sidebar
  $('mobile-menu-btn').addEventListener('click', () => {
    els.sidebar.classList.add('is-open');
    els.sidebarOverlay.classList.remove('hidden');
  });
  $('sidebar-close-btn').addEventListener('click', closeMobileSidebar);
  els.sidebarOverlay.addEventListener('click', closeMobileSidebar);

  // Global keyboard shortcuts & click-outside
  document.addEventListener('click', hideContextMenu);
  document.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      els.searchInput.focus();
      els.searchInput.select();
    } else if (e.key === 'Escape') {
      hideContextMenu();
      closeDeleteModal();
      closeUpdateModal();
      closeUpdatePromptModal();
      els.analyticsModal.classList.add('hidden');
      els.activityDrawer.classList.remove('is-open');
    }
  });
}

async function init() {
  initTheme();
  applyDriveSidebarMode(state.driveSidebarMode);
  els.viewIconGrid.classList.toggle('hidden', state.layoutMode === 'grid');
  els.viewIconList.classList.toggle('hidden', state.layoutMode === 'list');
  bindEvents();
  connectScanSSE();

  await Promise.all([loadDrives(), loadSmartJunk(), loadExistingScanSummary(), loadAppInfoAndAutoCheck()]);
  renderCurrentView();
}

init();
