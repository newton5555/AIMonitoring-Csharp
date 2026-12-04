const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const script = fs.readFileSync(path.join(__dirname, 'diagnostics.js'), 'utf8');

function load({ hash = '', search = '', storage = null, bodyReady = true } = {}) {
  const store = new Map();
  if (storage != null) store.set('stellar_diag', storage);
  const listeners = new Map();
  const canvas = { id: 'gl', addEventListener() {}, removeEventListener() {} };
  const head = { appendChild(node) { this.child = node; return node; } };
  const created = [];
  const body = {
    appendChild(node) {
      created.push(node);
      this.panel = node;
      return node;
    }
  };
  const elements = { gl: canvas };
  const documentRef = {
    body,
    documentElement: body,
    head,
    readyState: bodyReady ? 'complete' : 'loading',
    hidden: false,
    visibilityState: 'visible',
    hasFocus: () => false,
    getElementById(id) {
      if (id === 'gl') return canvas;
      if (id === 'stellar-mouse-diag') return body.panel || null;
      if (id === 'stellar-mouse-diag-pulse') return this.pulse;
      if (id === 'stellar-mouse-diag-live') return this.live;
      if (id === 'stellar-mouse-diag-counters') return this.counters;
      if (id === 'stellar-mouse-diag-log') return this.log;
      return elements[id] || null;
    },
    createElement(tag) {
      const node = {
        tagName: tag.toUpperCase(),
        style: {},
        classList: {
          tokens: new Set(),
          add(name) { this.tokens.add(name); },
          remove(name) { this.tokens.delete(name); }
        },
        setAttribute() {},
        appendChild() {},
        get offsetWidth() { return 12; }
      };
      if (tag === 'style') documentRef.style = node;
      if (tag === 'aside') {
        Object.defineProperty(node, 'innerHTML', {
          set() {
            documentRef.pulse = { classList: node.classList, offsetWidth: 12 };
            documentRef.live = { textContent: '' };
            documentRef.counters = { textContent: '' };
            documentRef.log = { textContent: '' };
          }
        });
        documentRef.aside = node;
      }
      return node;
    },
    addEventListener(type, handler, capture) {
      const key = `document:${type}:${!!capture}`;
      listeners.set(key, handler);
    },
    removeEventListener(type, handler, capture) {
      listeners.delete(`document:${type}:${!!capture}`);
    }
  };
  const windowRef = {
    localStorage: {
      getItem(key) { return store.has(key) ? store.get(key) : null; },
      setItem(key, value) { store.set(key, String(value)); },
      removeItem(key) { store.delete(key); }
    },
    addEventListener(type, handler, capture) {
      listeners.set(`window:${type}:${!!capture}`, handler);
    },
    removeEventListener(type, handler, capture) {
      listeners.delete(`window:${type}:${!!capture}`);
    }
  };
  const context = {
    window: windowRef,
    document: documentRef,
    location: { hash, search, pathname: '/wallpaper/', href: 'http://127.0.0.1:18765/wallpaper/' + search + hash },
    history: { replaceState(_s, _t, url) {
      const idx = String(url).indexOf('#');
      context.location.hash = idx >= 0 ? String(url).slice(idx) : '';
    } },
    Date, URLSearchParams, Map, Set, Object, Number, String, Boolean, Array,
    setTimeout, clearTimeout, requestAnimationFrame: fn => { context.raf = fn; return 1; },
    cancelAnimationFrame() { context.raf = null; }
  };
  windowRef.window = windowRef;
  windowRef.document = documentRef;
  windowRef.location = context.location;
  windowRef.history = context.history;
  context.globalThis = windowRef;
  vm.runInNewContext(script, context);
  return {
    api: windowRef.STELLAR_DIAGNOSTICS,
    document: documentRef,
    body,
    store,
    listeners,
    location: context.location,
    dispatch(target, type, event) {
      const handler = listeners.get(`${target}:${type}:true`);
      assert.ok(handler, `missing listener ${target}:${type}`);
      handler(event);
    }
  };
}

test('diagnostic panel is temporarily on by default and is non-interactive', () => {
  const x = load();
  assert.equal(x.api.isEnabled(), true);
  const panel = x.document.getElementById('stellar-mouse-diag');
  assert.ok(panel);
  assert.equal(panel.hidden, false);
  assert.equal(panel.style.pointerEvents, 'none');
  assert.match(x.document.style.textContent, /pointer-events:\s*none/);
  assert.equal(x.listeners.has('window:pointermove:true'), true);
});

test('disables from #diag=0 and ?diag=0, and enables from explicit diag=1', () => {
  const hashOff = load({ hash: '#diag=0' });
  assert.equal(hashOff.api.isEnabled(), false);
  assert.equal(hashOff.document.getElementById('stellar-mouse-diag'), null);
  assert.equal(hashOff.listeners.has('window:pointermove:true'), false);

  const queryOff = load({ search: '?diag=0' });
  assert.equal(queryOff.api.isEnabled(), false);

  const hashOn = load({ hash: '#we=1&diag=1' });
  assert.equal(hashOn.api.isEnabled(), true);
  assert.equal(hashOn.document.getElementById('stellar-mouse-diag').hidden, false);
});

test('localStorage 0 disables, 1 enables, and unset falls back to default ON', () => {
  const storedOff = load({ storage: '0' });
  assert.equal(storedOff.api.isEnabled(), false);
  const storedOn = load({ storage: '1' });
  assert.equal(storedOn.api.isEnabled(), true);
  const ignored = load({ storage: 'maybe', hash: '#we=1' });
  assert.equal(ignored.api.isEnabled(), true);
});

test('explicit showmousediag=false disables, true enables', () => {
  const x = load();
  assert.equal(x.api.isEnabled(), true);
  x.api.onUserProperties({ showmousediag: { value: false } });
  assert.equal(x.api.isEnabled(), false);
  assert.equal(x.document.getElementById('stellar-mouse-diag').hidden, true);
  assert.equal(x.listeners.has('window:pointermove:true'), false);
  x.api.onUserProperties({ showmousediag: { value: true } });
  assert.equal(x.api.isEnabled(), true);
  assert.equal(x.document.getElementById('stellar-mouse-diag').hidden, false);
});

test('Ctrl+Shift+D toggles the panel and persists an explicit off flag', () => {
  const x = load();
  assert.equal(x.api.isEnabled(), true);
  x.dispatch('window', 'keydown', { repeat: false, ctrlKey: true, shiftKey: true, altKey: false, metaKey: false, key: 'D', code: 'KeyD', preventDefault() { this.prevented = true; } });
  assert.equal(x.api.isEnabled(), false);
  assert.equal(x.store.get('stellar_diag'), '0');
  assert.match(x.location.hash, /diag=0/);
  assert.equal(x.document.getElementById('stellar-mouse-diag').hidden, true);
  x.dispatch('window', 'keydown', { repeat: false, ctrlKey: true, shiftKey: true, altKey: false, metaKey: false, key: 'D', code: 'KeyD', preventDefault() {} });
  assert.equal(x.api.isEnabled(), true);
  assert.equal(x.store.get('stellar_diag'), '1');
  assert.match(x.location.hash, /diag=1/);
});

test('records setPaused, pointer bursts, and live renderer state', () => {
  const x = load();
  x.api.attach({
    getState: () => ({
      paused: false,
      mouseMode: 'attract',
      mouseTargetActive: 1,
      mouseActive: 0.42,
      mouseNDC: [0.25, -0.5],
      isDragging: false,
      hoveredAgentId: 'codex',
      focusedId: null
    })
  });
  x.api.onSetPaused(true);
  const move = { clientX: 12, clientY: 34, pointerType: 'mouse', buttons: 0, target: { tagName: 'CANVAS', id: 'gl' }, relatedTarget: null };
  x.dispatch('window', 'pointermove', move);
  x.dispatch('window', 'pointerleave', { ...move, clientX: 0, clientY: 1080 });
  x.api.attach({ getState: () => ({
    paused: true, mouseMode: 'attract', mouseTargetActive: 1, mouseActive: 0.42,
    mouseNDC: [0.25, -0.5], isDragging: false, hoveredAgentId: 'codex', focusedId: null
  }) });
  const live = x.document.live.textContent;
  assert.match(live, /mouseActive=0\.42/);
  assert.match(live, /mouseNDC=\[0\.250, -0\.500\]/);
  assert.match(live, /hoveredAgentId=codex/);
  assert.match(x.document.counters.textContent, /setPaused\s+1/);
  assert.match(x.document.counters.textContent, /pointerleave\(window\)\s+1/);
  assert.match(x.document.log.textContent, /setPaused/);
  assert.match(x.document.log.textContent, /pointermove start/);
  assert.match(x.document.log.textContent, /pointerleave\(window\)/);
});
