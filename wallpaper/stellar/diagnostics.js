/* Temporary Phase 1 mouse-occlusion diagnostics for STELLAR.
 * TEMPORARY DEFAULT ON for Wallpaper Engine verification: reloading the
 * wallpaper against the rebuilt Host shows the overlay even if the local
 * WE project.json was not updated. Revert this default to OFF and remove
 * the module before Phase 2 completion.
 * Explicit off: ?diag=0, #diag=0, showmousediag=false, or Ctrl+Shift+D.
 * Does not change wallpaper interaction. */
(() => {
  'use strict';

  const STORAGE_KEY = 'stellar_diag';
  const MOVE_IDLE_MS = 300;
  const LOG_LIMIT = 12;
  const api = {
    isEnabled: () => false,
    attach() {},
    onUserProperties() {},
    onSetPaused() {}
  };
  window.STELLAR_DIAGNOSTICS = api;

  const sources = { url: null, storage: null, property: null, session: null };
  let attachedGetState = null;
  let overlay = null;
  let pulseEl = null;
  let liveEl = null;
  let countersEl = null;
  let logEl = null;
  let pulseTimer = 0;
  let rafId = 0;
  let moveIdleTimer = 0;
  let moveBurst = null;
  let lastSetPaused = { value: null, at: null };
  const watchers = [];

  const events = {
    pointermove: emptyEvent('pointermove'),
    pointerdown: emptyEvent('pointerdown'),
    pointerup: emptyEvent('pointerup'),
    'pointerleave(window)': emptyEvent('pointerleave(window)'),
    'pointerleave(canvas)': emptyEvent('pointerleave(canvas)'),
    pointercancel: emptyEvent('pointercancel'),
    mousedown: emptyEvent('mousedown'),
    mouseup: emptyEvent('mouseup'),
    blur: emptyEvent('blur'),
    focus: emptyEvent('focus'),
    visibilitychange: emptyEvent('visibilitychange'),
    setPaused: emptyEvent('setPaused')
  };
  const log = [];

  function emptyEvent(name) {
    return { name, count: 0, at: null, detail: '' };
  }

  function now() {
    return Date.now();
  }

  function formatTime(ts) {
    if (ts == null) return '—';
    const d = new Date(ts);
    if (Number.isNaN(d.getTime())) return '—';
    const pad = (n, w = 2) => String(n).padStart(w, '0');
    return `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}.${pad(d.getMilliseconds(), 3)}`;
  }

  function formatNum(value, digits) {
    const n = Number(value);
    return Number.isFinite(n) ? n.toFixed(digits) : String(value);
  }

  function nodeLabel(node) {
    if (node == null) return 'null';
    if (node === window) return 'window';
    if (node === document) return 'document';
    if (node === document.documentElement) return 'html';
    if (node === document.body) return 'body';
    const tag = (node.tagName || node.nodeName || '').toString().toLowerCase();
    if (!tag) return String(node);
    const id = node.id ? `#${node.id}` : '';
    const cls = typeof node.className === 'string' && node.className.trim()
      ? '.' + node.className.trim().split(/\s+/).slice(0, 2).join('.')
      : '';
    return tag + id + cls;
  }

  function readTriState(value) {
    if (value === '1') return true;
    if (value === '0') return false;
    return null;
  }

  function readUrlFlag() {
    try {
      const hash = new URLSearchParams((location.hash || '').replace(/^#/, ''));
      const query = new URLSearchParams(location.search || '');
      return readTriState(hash.get('diag') ?? query.get('diag'));
    } catch {
      return null;
    }
  }

  function readStorageFlag() {
    try {
      return readTriState(window.localStorage?.getItem(STORAGE_KEY));
    } catch {
      return null;
    }
  }

  function writeStorageFlag(on) {
    try {
      // Persist an explicit 0 so a later reload does not fall back to default ON.
      window.localStorage?.setItem(STORAGE_KEY, on ? '1' : '0');
    } catch {
      // Wallpaper Engine origins may reject localStorage.
    }
  }

  function writeHashFlag(on) {
    try {
      if (typeof history === 'undefined' || !history.replaceState) return;
      const params = new URLSearchParams((location.hash || '').replace(/^#/, ''));
      params.set('diag', on ? '1' : '0');
      const next = params.toString();
      const hash = next ? '#' + next : '';
      if (hash === (location.hash || '')) return;
      history.replaceState(null, '', location.pathname + (location.search || '') + hash);
    } catch {
      // replaceState is not always available in the CEF wallpaper preview.
    }
  }

  function requested() {
    // Precedence: this-page toggle, URL, localStorage, WE property, then default ON.
    if (sources.session != null) return sources.session;
    if (sources.url != null) return sources.url;
    if (sources.storage != null) return sources.storage;
    if (sources.property != null) return sources.property;
    return true; // temporary Phase 1 default ON; revert to false before Phase 2 completion
  }

  api.isEnabled = requested;

  function syncSourcesFromEnvironment() {
    sources.url = readUrlFlag();
    sources.storage = readStorageFlag();
  }

  function setEnabled(on, persist) {
    sources.session = on === true;
    if (persist) {
      writeStorageFlag(on);
      writeHashFlag(on);
      sources.storage = on === true;
      sources.url = readUrlFlag();
    }
    applyEnabled();
  }

  function applyEnabled() {
    if (requested()) startPanel();
    else stopPanel();
  }

  api.onUserProperties = function onUserProperties(props) {
    if (!props || !props.showmousediag) return;
    sources.property = props.showmousediag.value === true;
    applyEnabled();
  };

  api.onSetPaused = function onSetPaused(isPaused) {
    const value = Boolean(isPaused);
    lastSetPaused = { value, at: now() };
    record('setPaused', { detail: `isPaused=${value}` });
  };

  api.attach = function attach(adapter) {
    if (adapter && typeof adapter.getState === 'function') attachedGetState = adapter.getState;
    if (requested()) startPanel();
  };

  function eventDetail(event) {
    if (!event) return '';
    const parts = [];
    if (event.clientX != null && event.clientY != null) parts.push(`x=${event.clientX} y=${event.clientY}`);
    if (event.pointerType) parts.push(`type=${event.pointerType}`);
    if (event.buttons != null) parts.push(`buttons=${event.buttons}`);
    if (event.target) parts.push(`target=${nodeLabel(event.target)}`);
    if (Object.prototype.hasOwnProperty.call(event, 'relatedTarget')) {
      parts.push(`related=${nodeLabel(event.relatedTarget)}`);
    }
    return parts.join(' ');
  }

  function record(name, { event, detail, logNow } = {}) {
    const slot = events[name] || emptyEvent(name);
    if (!events[name]) events[name] = slot;
    slot.count += 1;
    slot.at = now();
    slot.detail = detail || eventDetail(event);
    if (logNow !== false && name !== 'pointermove') pushLog(name, slot.detail);
  }

  function pushLog(name, detail) {
    log.unshift({ at: now(), name, detail: detail || '' });
    if (log.length > LOG_LIMIT) log.length = LOG_LIMIT;
    renderLog();
  }

  function onPointerMove(event) {
    const idle = !moveBurst || (now() - moveBurst.lastAt) > MOVE_IDLE_MS;
    if (idle) {
      moveBurst = { startAt: now(), lastAt: now(), count: 0 };
      pushLog('pointermove start', eventDetail(event));
    }
    moveBurst.lastAt = now();
    moveBurst.count += 1;
    record('pointermove', { event, logNow: false });
    flashPulse();
    if (moveIdleTimer) clearTimeout(moveIdleTimer);
    moveIdleTimer = setTimeout(() => {
      if (!moveBurst) return;
      pushLog('pointermove stop', `n=${moveBurst.count} ${eventDetail(event)}`);
      moveBurst = null;
    }, MOVE_IDLE_MS);
  }

  function flashPulse() {
    if (!pulseEl) return;
    pulseEl.classList.remove('on');
    // Force a restart so consecutive moves still flash.
    void pulseEl.offsetWidth;
    pulseEl.classList.add('on');
    if (pulseTimer) clearTimeout(pulseTimer);
    pulseTimer = setTimeout(() => pulseEl && pulseEl.classList.remove('on'), 140);
  }

  function startWatching() {
    if (watchers.length) return;
    const canvas = document.getElementById('gl');
    addWatch(window, 'pointermove', onPointerMove, true);
    addWatch(window, 'pointerdown', event => record('pointerdown', { event }), true);
    addWatch(window, 'pointerup', event => record('pointerup', { event }), true);
    addWatch(window, 'pointerleave', event => record('pointerleave(window)', { event }), true);
    addWatch(window, 'pointercancel', event => record('pointercancel', { event }), true);
    addWatch(window, 'mousedown', event => record('mousedown', { event }), true);
    addWatch(window, 'mouseup', event => record('mouseup', { event }), true);
    addWatch(window, 'blur', () => record('blur', { detail: `hasFocus=${document.hasFocus()}` }), true);
    addWatch(window, 'focus', () => record('focus', { detail: `hasFocus=${document.hasFocus()}` }), true);
    addWatch(document, 'visibilitychange', () => {
      record('visibilitychange', { detail: `hidden=${document.hidden} visibility=${document.visibilityState}` });
    }, true);
    if (canvas) {
      addWatch(canvas, 'pointerleave', event => record('pointerleave(canvas)', { event }), true);
    }
  }

  function addWatch(target, type, handler, capture) {
    target.addEventListener(type, handler, capture);
    watchers.push(() => target.removeEventListener(type, handler, capture));
  }

  function stopWatching() {
    while (watchers.length) watchers.pop()();
    if (moveIdleTimer) {
      clearTimeout(moveIdleTimer);
      moveIdleTimer = 0;
    }
    moveBurst = null;
  }

  function ensureOverlay() {
    if (overlay) return;
    const style = document.createElement('style');
    style.id = 'stellar-mouse-diag-style';
    style.textContent = `
      #stellar-mouse-diag{position:fixed;top:10px;left:10px;z-index:2147483646;width:min(390px,calc(100vw - 20px));
        max-height:calc(100vh - 20px);overflow:auto;pointer-events:none!important;user-select:none;
        background:rgba(4,8,16,.82);color:#d7e6ff;border:1px solid rgba(130,200,255,.28);border-radius:8px;
        padding:8px 10px;font:11px/1.35 ui-monospace,SFMono-Regular,Menlo,Consolas,monospace;
        text-shadow:0 1px 2px rgba(0,0,0,.7);box-shadow:0 8px 24px rgba(0,0,0,.35)}
      #stellar-mouse-diag *{pointer-events:none!important}
      #stellar-mouse-diag .diag-head{display:flex;align-items:center;gap:8px;margin-bottom:6px;color:#9fd6ff}
      #stellar-mouse-diag .diag-pulse{width:12px;height:12px;border-radius:50%;background:#1b3a55;border:1px solid #7ecbff;
        box-shadow:none;flex:0 0 12px}
      #stellar-mouse-diag .diag-pulse.on{background:#6cf0ff;box-shadow:0 0 10px #6cf0ff}
      #stellar-mouse-diag .diag-title{font-weight:700;letter-spacing:.02em}
      #stellar-mouse-diag .diag-hint{opacity:.7;font-size:10px;margin-left:auto}
      #stellar-mouse-diag pre{margin:0;white-space:pre-wrap;word-break:break-word}
      #stellar-mouse-diag .diag-sec{margin-top:6px;padding-top:6px;border-top:1px solid rgba(130,200,255,.18)}
      #stellar-mouse-diag .k{color:#8eb4d8}
    `;
    const panel = document.createElement('aside');
    panel.id = 'stellar-mouse-diag';
    panel.setAttribute('role', 'status');
    panel.setAttribute('aria-live', 'polite');
    panel.innerHTML = `
      <div class="diag-head">
        <span class="diag-pulse" id="stellar-mouse-diag-pulse"></span>
        <span class="diag-title">STELLAR 鼠标诊断（临时）</span>
        <span class="diag-hint">Ctrl+Shift+D</span>
      </div>
      <pre id="stellar-mouse-diag-live"></pre>
      <div class="diag-sec"><pre id="stellar-mouse-diag-counters"></pre></div>
      <div class="diag-sec"><pre id="stellar-mouse-diag-log"></pre></div>
    `;
    const root = document.documentElement || document.body;
    if (!root) return;
    (document.head || root).appendChild(style);
    (document.body || root).appendChild(panel);
    overlay = panel;
    pulseEl = document.getElementById('stellar-mouse-diag-pulse');
    liveEl = document.getElementById('stellar-mouse-diag-live');
    countersEl = document.getElementById('stellar-mouse-diag-counters');
    logEl = document.getElementById('stellar-mouse-diag-log');
    panel.style.pointerEvents = 'none';
  }

  function startPanel() {
    ensureOverlay();
    if (!overlay) return;
    overlay.hidden = false;
    startWatching();
    if (!rafId) rafId = requestAnimationFrame(tick);
    renderAll();
  }

  function stopPanel() {
    stopWatching();
    if (rafId) {
      cancelAnimationFrame(rafId);
      rafId = 0;
    }
    if (pulseTimer) {
      clearTimeout(pulseTimer);
      pulseTimer = 0;
    }
    if (overlay) overlay.hidden = true;
  }

  function tick() {
    rafId = 0;
    if (!requested()) return;
    renderLive();
    rafId = requestAnimationFrame(tick);
  }

  function stateSnapshot() {
    const state = attachedGetState ? attachedGetState() || {} : {};
    const ndc = Array.isArray(state.mouseNDC) ? state.mouseNDC : [null, null];
    return {
      hasFocus: typeof document.hasFocus === 'function' ? document.hasFocus() : null,
      visibilityState: document.visibilityState,
      hidden: document.hidden,
      paused: state.paused,
      mouseMode: state.mouseMode,
      mouseTargetActive: state.mouseTargetActive,
      mouseActive: state.mouseActive,
      mouseNDC: ndc,
      isDragging: state.isDragging,
      hoveredAgentId: state.hoveredAgentId ?? null,
      focusedId: state.focusedId ?? null
    };
  }

  function renderLive() {
    if (!liveEl) return;
    const s = stateSnapshot();
    const pausedAt = lastSetPaused.at == null ? 'never' : `${lastSetPaused.value} @ ${formatTime(lastSetPaused.at)}`;
    liveEl.textContent = [
      `hasFocus=${s.hasFocus}  visibility=${s.visibilityState}  hidden=${s.hidden}`,
      `paused=${s.paused}  mouseMode=${s.mouseMode}`,
      `mouseTargetActive=${s.mouseTargetActive}  mouseActive=${formatNum(s.mouseActive, 2)}`,
      `mouseNDC=[${formatNum(s.mouseNDC[0], 3)}, ${formatNum(s.mouseNDC[1], 3)}]`,
      `isDragging=${s.isDragging}  hoveredAgentId=${s.hoveredAgentId}  focusedId=${s.focusedId}`,
      `setPaused last=${pausedAt}`
    ].join('\n');
  }

  function renderCounters() {
    if (!countersEl) return;
    const names = [
      'pointermove', 'pointerdown', 'pointerup', 'pointerleave(window)', 'pointerleave(canvas)',
      'pointercancel', 'mousedown', 'mouseup', 'blur', 'focus', 'visibilitychange', 'setPaused'
    ];
    countersEl.textContent = names.map(name => {
      const ev = events[name];
      const stamp = ev.count ? formatTime(ev.at) : '—';
      const extra = ev.detail ? `  ${ev.detail}` : '';
      return `${name.padEnd(22)} ${String(ev.count).padStart(5)}  ${stamp}${extra}`;
    }).join('\n');
  }

  function renderLog() {
    if (!logEl) return;
    logEl.textContent = log.length
      ? log.map(item => `${formatTime(item.at)}  ${item.name}${item.detail ? '  ' + item.detail : ''}`).join('\n')
      : 'log: (empty)';
  }

  function renderAll() {
    renderLive();
    renderCounters();
    renderLog();
  }

  function onKeyDown(event) {
    if (event.repeat || !event.ctrlKey || !event.shiftKey || event.altKey || event.metaKey) return;
    if (event.key !== 'D' && event.key !== 'd' && event.code !== 'KeyD') return;
    event.preventDefault();
    const next = !requested();
    setEnabled(next, true);
  }

  syncSourcesFromEnvironment();
  window.addEventListener('keydown', onKeyDown, true);
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', applyEnabled, { once: true });
  } else {
    applyEnabled();
  }
})();
