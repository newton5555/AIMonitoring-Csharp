/* Thin Lively adapter. Do not fork the STELLAR renderer.
 * Maps livelyPropertyListener / livelyWallpaperPlaybackChanged onto
 * wallpaperPropertyListener.applyUserProperties / applyGeneralProperties / setPaused.
 */
(function (global) {
  'use strict';

  const SLOT_ITEMS = ['none', 'codex', 'claude', 'antigravity', 'qoder'];
  const MOUSE_ITEMS = ['attract', 'repel', 'off'];
  const QUALITY_ITEMS = ['low', 'high', 'ultra'];
  const PERCENT_PROPS = {
    starscale: true,
    offsety: true,
    particledensity: true,
    animspeed: true
  };

  function optionFromIndex(items, val, fallback) {
    if (typeof val === 'string' && items.indexOf(val) !== -1) return val;
    const i = Number(val);
    if (Number.isInteger(i) && i >= 0 && i < items.length) return items[i];
    return fallback;
  }

  function toPercent(name, val) {
    const n = Number(val);
    if (!Number.isFinite(n)) return val;
    // Lively sliders are documented as integers. WE uses 0.xx–1.xx (offsety is signed).
    if (Math.abs(n) > 2 || Number.isInteger(n)) return n / 100;
    return n;
  }

  function toUserValue(name, val) {
    if (name === 'slot1' || name === 'slot2' || name === 'slot3' || name === 'slot4') {
      return optionFromIndex(SLOT_ITEMS, val, 'none');
    }
    if (name === 'mousemode') return optionFromIndex(MOUSE_ITEMS, val, 'attract');
    if (name === 'quality') return optionFromIndex(QUALITY_ITEMS, val, 'high');
    if (PERCENT_PROPS[name]) return toPercent(name, val);
    return val;
  }

  function applyOne(name, val) {
    if (typeof name !== 'string' || name.indexOf('label') === 0) return;
    const listener = global.wallpaperPropertyListener;
    if (!listener) return;
    if (name === 'fps') {
      if (typeof listener.applyGeneralProperties === 'function') {
        listener.applyGeneralProperties({ fps: { value: Number(val) } });
      }
      return;
    }
    if (typeof listener.applyUserProperties === 'function') {
      const props = {};
      props[name] = { value: toUserValue(name, val) };
      listener.applyUserProperties(props);
    }
  }

  // file:// default in renderer.js is autoConnect=false; match project.json so the
  // first Host probe can redirect when STELLAR Host is already running.
  // Lively WebView2 serves local packs as https://<hash>.localhost/, not file://.
  if (global.document && global.document.body) {
    if (location.protocol === 'https:' && /\.localhost$/i.test(location.hostname)) {
      global.document.body.dataset.localPack = 'true';
    }
    if (global.document.body.dataset.autoConnect !== 'true') {
      global.document.body.dataset.autoConnect = 'true';
    }
  }

  global.livelyPropertyListener = function (name, val) {
    applyOne(name, val);
  };

  global.livelyWallpaperPlaybackChanged = function (data) {
    try {
      const obj = typeof data === 'string' ? JSON.parse(data) : (data || {});
      if (global.wallpaperPropertyListener && typeof global.wallpaperPropertyListener.setPaused === 'function') {
        global.wallpaperPropertyListener.setPaused(Boolean(obj.IsPaused));
      }
    } catch (err) {
      // Ignore malformed pause payloads.
    }
  };
})(window);
