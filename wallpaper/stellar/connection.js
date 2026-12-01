/* Same-origin, read-only connection. No credentials in JS files or localStorage. */
(() => {
  'use strict';
  if (location.origin !== 'http://127.0.0.1:18765' || !location.pathname.startsWith('/wallpaper/')) return;
  let delay = 5000;
  async function poll() {
    let timer;
    try {
      const abort = new AbortController();
      timer = setTimeout(() => abort.abort(), 4000);
      const response = await fetch('/wallpaper/telemetry', {credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      if (!response.ok) {
        if (response.status === 401) window.STELLAR_BRIDGE?.disconnect();
        throw Error('Unavailable');
      }
      window.STELLAR_BRIDGE?.applyMonitoringFrame(await response.json());
      delay = 5000;
    } catch (_) {
      // No fabricated quota or reset. Renderer independently expires stale frames.
      delay = Math.min(10000, delay + 1000);
    } finally {
      clearTimeout(timer);
      setTimeout(poll, delay);
    }
  }
  poll();
})();
