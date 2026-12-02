/* Same-origin, read-only connection. No credentials in JS files or localStorage. */
(() => {
  'use strict';
  // Some Wallpaper Engine previews deliver mouseup without mousedown or click.
  let leftButtonPressed = false;
  window.addEventListener('mousedown', event => {
    if (event.isTrusted && event.button === 0) leftButtonPressed = true;
  }, true);
  window.addEventListener('blur', () => { leftButtonPressed = false; });
  window.addEventListener('mouseup', event => {
    if (!event.isTrusted || event.button !== 0) return;
    const hadPress = leftButtonPressed;
    leftButtonPressed = false;
    if (hadPress) return;

    const target = event.target.closest('button, a.chip-btn, canvas');
    if (!target || target.disabled) return;
    target.dispatchEvent(new MouseEvent('click', {
      bubbles: true, cancelable: true, clientX: event.clientX, clientY: event.clientY
    }));
  }, true);
  const hostPage = 'http://127.0.0.1:18765/wallpaper/';
  const panel = document.getElementById('hostStatusPanel');
  const entry = new URLSearchParams(location.hash.slice(1));
  if (location.hash === '#host-status' || entry.get('status') === '1') panel.hidden = false;
  const managed = () => window.STELLAR_BRIDGE?.isManagedWallpaper() === true;
  const enabled = () => document.body.dataset.autoConnect === 'true';
  function status(message, pairing = false) {
    document.querySelectorAll('[data-host-reading]').forEach(el => { el.textContent = message; });
    document.querySelectorAll('[data-host-pair]').forEach(el => {
      el.hidden = !pairing;
      el.href = hostPage + 'setup' + (managed() ? window.STELLAR_BRIDGE.wallpaperFragment() : '');
    });
  }
  if (location.protocol === 'file:') {
    window.STELLAR_BRIDGE?.startOfflineDemo();
    async function probe() {
      const available = await new Promise(resolve => {
        const marker = new Image();
        const timer = setTimeout(() => finish(false), 3500);
        function finish(found) {
          clearTimeout(timer);
          marker.onload = marker.onerror = null;
          resolve(found);
        }
        marker.onload = () => finish(marker.naturalWidth === 7 && marker.naturalHeight === 3);
        marker.onerror = () => finish(false);
        marker.src = hostPage + 'presence.svg';
      });
      if (available && enabled() && window.STELLAR_BRIDGE) {
        location.replace(hostPage + window.STELLAR_BRIDGE.wallpaperFragment());
        return;
      }
      status(available ? '在线 · 可在壁纸属性中开启自动连接' : '未检测到服务 · 请安装或启动 STELLAR Host');
      setTimeout(probe, 5000);
    }
    probe();
    return;
  }
  if (location.origin !== 'http://127.0.0.1:18765' || !location.pathname.startsWith('/wallpaper/')) return;
  let reportPoll = () => {};
  if (location.hash === '#input-debug') {
    const panel = document.createElement('output');
    panel.style.cssText = 'position:fixed;left:10px;bottom:10px;z-index:2147483647;pointer-events:none;background:#111;color:#fff;padding:8px;font:14px monospace';
    document.body.append(panel);
    let frames = 0, moves = 0, presses = 0, clicks = 0, polls = 0, lastResult = 'waiting', context = 'OK';
    window.addEventListener('pointermove', () => moves++, true);
    window.addEventListener('pointerdown', () => presses++, true);
    window.addEventListener('click', () => clicks++, true);
    document.querySelector('canvas').addEventListener('webglcontextlost', () => { context = 'lost'; });
    function countFrame() { frames++; requestAnimationFrame(countFrame); }
    requestAnimationFrame(countFrame);
    reportPoll = result => { polls++; lastResult = result; };
    setInterval(() => {
      panel.textContent = `RAF ${frames} | move ${moves} | down ${presses} | click ${clicks} | Host ${polls} (${lastResult}) | GL ${context}`;
    }, 250);
  }
  // Separate lightweight UI-state poll: no telemetry mutation, only read the transient flag.
  let panelState;
  function updatePanel(visible) {
    if (visible === panelState) return;
    if (panelState !== undefined || visible) window.STELLAR_BRIDGE?.applySettingsPanel(visible);
    panelState = visible;
  }
  async function pollPanel() {
    if (!enabled()) { updatePanel(false); setTimeout(pollPanel, 1200); return; }
    let timer;
    try {
      const abort = new AbortController();
      timer = setTimeout(() => abort.abort(), 2000);
      const response = await fetch('/wallpaper/ui-state', {credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      const visible = response.ok && await response.json() === true;
      updatePanel(enabled() && visible);
    } catch { updatePanel(false); }
    finally { clearTimeout(timer); setTimeout(pollPanel, 1200); }
  }
  pollPanel();
  let delay = 5000;
  async function poll() {
    if (!enabled()) {
      window.STELLAR_BRIDGE?.disconnect();
      status('未连接 · 已关闭本机后台连接');
      delay = 5000;
      setTimeout(poll, 1200);
      return;
    }
    let timer;
    try {
      const abort = new AbortController();
      timer = setTimeout(() => abort.abort(), 4000);
      const response = await fetch('/wallpaper/telemetry', {credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      reportPoll(response.status);
      if (!response.ok) {
        if (response.status === 401) window.STELLAR_BRIDGE?.disconnect();
        if (response.status === 401) status('在线 · 需要授权', true);
        else if (response.status === 503) status('在线 · 正在等待首帧数据');
        else status('连接异常 · HTTP ' + response.status);
        throw Error('Unavailable');
      }
      const frame = await response.json();
      if (!enabled()) { window.STELLAR_BRIDGE?.disconnect(); return; }
      window.STELLAR_BRIDGE?.applyMonitoringFrame(frame);
      const age = Date.now() - Date.parse(frame.generatedAt);
      status(frame.protocolVersion === 1 && age >= -30000 && age <= window.STELLAR_SETTINGS.maxFrameAgeMs
        ? '在线 · 数据更新于 ' + new Date(frame.generatedAt).toLocaleTimeString()
        : '在线 · 等待有效监控数据');
      delay = 5000;
    } catch (error) {
      if (error.message !== 'Unavailable') {
        reportPoll(error.name);
        status(error instanceof SyntaxError ? '在线 · 数据格式异常' : '连接中断 · 正在重试');
      }
      // No fabricated quota or reset. Renderer independently expires stale frames.
      delay = Math.min(10000, delay + 1000);
    } finally {
      clearTimeout(timer);
      setTimeout(poll, delay);
    }
  }
  poll();
})();
