export function escapeHtml(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export function formatBytes(bytes, decimals = 1) {
  const n = Math.max(0, Number(bytes) || 0);
  if (n === 0) return '0 B';
  const k = 1024;
  const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'];
  const i = Math.min(units.length - 1, Math.floor(Math.log(n) / Math.log(k)));
  const val = n / Math.pow(k, i);
  const d = i <= 1 ? 0 : (val >= 100 ? 0 : decimals);
  return `${val.toFixed(d)} ${units[i]}`;
}

export function formatNumber(n) {
  return new Intl.NumberFormat('tr-TR').format(Math.max(0, Number(n) || 0));
}

export function formatDate(ms) {
  const n = Number(ms) || 0;
  if (!n) return '-';
  try {
    return new Intl.DateTimeFormat('tr-TR', {
      day: '2-digit',
      month: 'short',
      year: 'numeric',
    }).format(new Date(n));
  } catch {
    return '-';
  }
}

export function formatPercent(part, total) {
  const p = Number(part) || 0;
  const t = Number(total) || 0;
  if (t <= 0 || p <= 0) return '0%';
  const pct = (p / t) * 100;
  if (pct < 0.1) return '<0.1%';
  if (pct < 10) return `${pct.toFixed(1)}%`;
  return `${Math.round(pct)}%`;
}

export const CATEGORY_META = {
  video:    { label: 'Videolar',        color: '#8b5cf6', accent: 'accent-video' },
  image:    { label: 'Resimler',        color: '#f43f5e', accent: 'accent-image' },
  archive:  { label: 'Arşivler & ISO',  color: '#f97316', accent: 'accent-archive' },
  app:      { label: 'Uygulama & Veri', color: '#3b82f6', accent: 'accent-app' },
  audio:    { label: 'Müzikler',        color: '#f59e0b', accent: 'accent-audio' },
  document: { label: 'Belgeler',        color: '#60a5fa', accent: 'accent-doc' },
  code:     { label: 'Kod & Projeler',  color: '#10b981', accent: 'accent-code' },
  other:    { label: 'Diğer Dosyalar',  color: '#64748b', accent: 'accent-other' },
};

export function getCategoryMeta(cat) {
  return CATEGORY_META[cat] || CATEGORY_META.other;
}

export function isImageFile(nameOrPath = '') {
  const lower = String(nameOrPath).toLowerCase();
  return /\.(jpg|jpeg|png|webp|gif|bmp|svg|ico)$/.test(lower);
}

export function assessPathSafety(fullPath = '') {
  const p = String(fullPath || '').toLowerCase();
  const base = p.split('\\').pop() || '';
  if (
    base === 'pagefile.sys' ||
    base === 'hiberfil.sys' ||
    base === 'swapfile.sys' ||
    p.startsWith('c:\\windows\\system32') ||
    p.startsWith('c:\\windows\\syswow64') ||
    p.startsWith('c:\\windows\\winsxs') ||
    p === 'c:\\windows' ||
    p === 'c:\\program files' ||
    p === 'c:\\program files (x86)' ||
    p === 'c:\\users'
  ) {
    return { level: 'danger', label: 'Kritik Windows Sistem Öğesi' };
  }
  if (
    p.startsWith('c:\\windows\\') ||
    p.startsWith('c:\\program files\\') ||
    p.startsWith('c:\\program files (x86)\\') ||
    p.startsWith('c:\\programdata\\')
  ) {
    if (p.includes('\\temp') || p.includes('\\softwaredistribution\\download')) {
      return { level: 'safe', label: 'Önbellek / Geçici Konum' };
    }
    return { level: 'warn', label: 'Sistem / Kurulu Program Alanı' };
  }
  if (
    base === 'node_modules' ||
    base === 'temp' ||
    base === 'tmp' ||
    base === 'cache' ||
    base === '.cache' ||
    p.includes('\\appdata\\local\\temp') ||
    p.includes('\\npm-cache') ||
    p.includes('\\crashdumps')
  ) {
    return { level: 'safe', label: 'Önbellek / Geçici — Temizlenebilir' };
  }
  return { level: 'normal', label: 'Kullanıcı Verisi' };
}
