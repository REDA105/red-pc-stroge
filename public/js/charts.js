import { escapeHtml, formatBytes, formatPercent } from './format.js';

export function renderDonutChart(containerEl, segments = [], options = {}) {
  if (!containerEl) return;

  const safeSegments = Array.isArray(segments) ? segments : [];
  const {
    size = 132,
    strokeWidth = 14,
    centerLabel = '0 GB',
    centerSublabel = 'Kullanılan',
    showLegend = false,
  } = options;

  const signature = JSON.stringify([
    size,
    strokeWidth,
    centerLabel,
    centerSublabel,
    showLegend,
    safeSegments.map((s) => [s?.label, Math.max(0, Number(s?.value) || 0), s?.color]),
  ]);

  if (containerEl.dataset.donutSig === signature) return;
  containerEl.dataset.donutSig = signature;

  const total = safeSegments.reduce((acc, s) => acc + Math.max(0, Number(s?.value) || 0), 0);
  const safeSize = Math.max(40, Number(size) || 132);
  const safeStroke = Math.max(2, Math.min(safeSize / 3, Number(strokeWidth) || 14));
  const center = safeSize / 2;
  const radius = Math.max(1, center - safeStroke / 2 - 2);
  const circumference = 2 * Math.PI * radius;

  const activeSegments = safeSegments.filter((s) => Number(s?.value) > 0);
  let arcsHtml = '';

  if (total > 0 && activeSegments.length === 1) {
    const seg = activeSegments[0];
    arcsHtml = `
      <circle class="donut-segment" cx="${center}" cy="${center}" r="${radius}" fill="none"
        stroke="${escapeHtml(seg.color)}" stroke-width="${safeStroke}" stroke-linecap="round"
        stroke-dasharray="${circumference.toFixed(2)} 0" stroke-dashoffset="0">
        <title>${escapeHtml(seg.label)}: ${escapeHtml(formatBytes(seg.value))} (%100)</title>
      </circle>`;
  } else if (total > 0 && activeSegments.length > 1) {
    const minArc = Math.min(...activeSegments.map((s) => (Number(s.value) / total) * circumference));
    const useRoundCaps = minArc > safeStroke + 6;
    const capPad = useRoundCaps ? safeStroke + 4 : 2.5;
    const linecap = useRoundCaps ? 'round' : 'butt';

    let cumulativeOffset = 0;
    arcsHtml = activeSegments
      .map((seg) => {
        const val = Math.max(0, Number(seg.value) || 0);
        const ratio = val / total;
        const rawArc = ratio * circumference;
        const dashLen = Math.max(1.5, rawArc - capPad);
        const dashGap = Math.max(0, circumference - dashLen);
        const offset = -(cumulativeOffset + capPad / 2);
        cumulativeOffset += rawArc;
        const pct = Math.round(ratio * 100);
        const pctLabel = val > 0 && pct === 0 ? '<1' : String(pct);
        return `
          <circle class="donut-segment" cx="${center}" cy="${center}" r="${radius}" fill="none"
            stroke="${escapeHtml(seg.color)}" stroke-width="${safeStroke}" stroke-linecap="${linecap}"
            stroke-dasharray="${dashLen.toFixed(2)} ${dashGap.toFixed(2)}" stroke-dashoffset="${offset.toFixed(2)}">
            <title>${escapeHtml(seg.label)}: ${escapeHtml(formatBytes(val))} (%${pctLabel})</title>
          </circle>`;
      })
      .join('');
  }

  const legendHtml = showLegend
    ? `
      <div class="donut-legend">
        ${safeSegments
          .map((seg) => {
            const val = Math.max(0, Number(seg?.value) || 0);
            const pctText = formatPercent(val, total);
            return `
              <div class="donut-legend-item">
                <div class="donut-legend-left">
                  <span class="donut-legend-dot" style="background:${escapeHtml(seg?.color)}"></span>
                  <span class="donut-legend-name">${escapeHtml(seg?.label)}</span>
                </div>
                <div class="donut-legend-right">
                  <span class="donut-legend-val">${escapeHtml(formatBytes(val))}</span>
                  <span class="donut-legend-pct">${pctText}</span>
                </div>
              </div>`;
          })
          .join('')}
      </div>`
    : '';

  containerEl.innerHTML = `
    <div class="donut-wrap ${showLegend ? 'has-legend' : ''}">
      <div class="donut-svg-box" style="width:${safeSize}px;height:${safeSize}px">
        <svg viewBox="0 0 ${safeSize} ${safeSize}" class="donut-svg" aria-label="Depolama Dağılımı">
          <circle cx="${center}" cy="${center}" r="${radius}" fill="none"
            stroke="var(--border-strong)" stroke-opacity="0.4" stroke-width="${safeStroke}" />
          <g transform="rotate(-90 ${center} ${center})">${arcsHtml}</g>
        </svg>
        <div class="donut-center">
          <span class="donut-total">${escapeHtml(centerLabel)}</span>
          <span class="donut-sub">${escapeHtml(centerSublabel)}</span>
        </div>
      </div>
      ${legendHtml}
    </div>`;
}

// Crisp slice-and-dice proportional Treemap for visual disk space discovery
const TREEMAP_PALETTE = [
  'linear-gradient(135deg, #2563eb, #4f46e5)',
  'linear-gradient(135deg, #7c3aed, #6366f1)',
  'linear-gradient(135deg, #0ea5e9, #2563eb)',
  'linear-gradient(135deg, #ec4899, #f43f5e)',
  'linear-gradient(135deg, #f59e0b, #ea580c)',
  'linear-gradient(135deg, #10b981, #059669)',
  'linear-gradient(135deg, #8b5cf6, #a855f7)',
  'linear-gradient(135deg, #3b82f6, #1d4ed8)',
  'linear-gradient(135deg, #14b8a6, #0d9488)',
  'linear-gradient(135deg, #f97316, #dc2626)',
];

function layoutTreemap(items, x, y, w, h, out) {
  if (!items.length || w <= 1 || h <= 1) return;
  if (items.length === 1) {
    out.push({ item: items[0], x, y, w, h });
    return;
  }

  const total = items.reduce((s, it) => s + it._val, 0);
  if (total <= 0) return;

  // Split into two balanced halves
  let half = 0;
  let splitIdx = 1;
  for (let i = 0; i < items.length - 1; i++) {
    half += items[i]._val;
    splitIdx = i + 1;
    if (half >= total * 0.45) break;
  }

  const first = items.slice(0, splitIdx);
  const rest = items.slice(splitIdx);
  const firstSum = first.reduce((s, it) => s + it._val, 0);
  const ratio = Math.max(0.08, Math.min(0.92, firstSum / total));

  if (w >= h) {
    const w1 = w * ratio;
    layoutTreemap(first, x, y, w1, h, out);
    layoutTreemap(rest, x + w1, y, w - w1, h, out);
  } else {
    const h1 = h * ratio;
    layoutTreemap(first, x, y, w, h1, out);
    layoutTreemap(rest, x, y + h1, w, h - h1, out);
  }
}

export function renderTreemap(containerEl, hoverInfoEl, items, totalBytes, onTileClick) {
  if (!containerEl) return;
  const top = (items || [])
    .filter((it) => (Number(it.size) || 0) > 0)
    .slice(0, 18)
    .map((it) => ({ ...it, _val: Number(it.size) || 0 }));

  if (!top.length) {
    containerEl.innerHTML = `<div style="display:flex;align-items:center;justify-content:center;height:100%;font-size:12px;color:var(--text-muted);">Görselleştirilecek öğe yok</div>`;
    return;
  }

  const rects = [];
  layoutTreemap(top, 0, 0, 100, 100, rects);
  const denom = Math.max(totalBytes || 0, top.reduce((s, it) => s + it._val, 0));

  containerEl.innerHTML = '';
  rects.forEach((r, idx) => {
    const tile = document.createElement('div');
    tile.className = 'tm-tile';
    const gap = 0.45;
    tile.style.left = `calc(${r.x.toFixed(3)}% + 2px)`;
    tile.style.top = `calc(${r.y.toFixed(3)}% + 2px)`;
    tile.style.width = `calc(${Math.max(0, r.w).toFixed(3)}% - 4px)`;
    tile.style.height = `calc(${Math.max(0, r.h).toFixed(3)}% - 4px)`;
    tile.style.background = TREEMAP_PALETTE[idx % TREEMAP_PALETTE.length];

    const pct = formatPercent(r.item.size, denom);
    const showText = r.w > 7 && r.h > 18;
    const showSub = r.w > 10 && r.h > 26;

    tile.innerHTML = showText
      ? `<div class="tm-tile-name">${r.item.isDir ? '📁 ' : ''}${escapeHtml(r.item.name)}</div>
         ${showSub ? `<div class="tm-tile-size">${escapeHtml(formatBytes(r.item.size))} • ${pct}</div>` : ''}`
      : '';

    tile.title = `${r.item.path}\nBoyut: ${formatBytes(r.item.size)} (${pct})`;
    tile.addEventListener('mouseenter', () => {
      if (hoverInfoEl) {
        hoverInfoEl.textContent = `${r.item.name} — ${formatBytes(r.item.size)} (${pct})`;
      }
    });
    tile.addEventListener('mouseleave', () => {
      if (hoverInfoEl) hoverInfoEl.textContent = '';
    });
    tile.addEventListener('click', () => onTileClick(r.item));
    containerEl.appendChild(tile);
  });
}
