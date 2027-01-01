/* Same-origin local data connection. No credentials in JS files or localStorage. */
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
  const isLocalPack = location.protocol === 'file:'
    || (location.protocol === 'https:' && /\.localhost$/i.test(location.hostname));
  const panel = document.getElementById('hostStatusPanel');
  const entry = new URLSearchParams(location.hash.slice(1));
  if (location.hash === '#host-status' || entry.get('status') === '1') panel.hidden = false;
  const managed = () => window.STELLAR_BRIDGE?.isManagedWallpaper() === true;
  const enabled = () => document.body.dataset.autoConnect === 'true';
  const onHostPage = location.origin === 'http://127.0.0.1:18765' && location.pathname.startsWith('/wallpaper/');
  const quotaActions = document.querySelector('[data-quota-actions]');
  const refreshStatus = document.querySelector('[data-quota-refresh-status]');
  const quotaMessages = new Map([
    ['pending', '正在向 Antigravity 查询额度…'],
    ['updated', '实时额度已更新'],
    ['offline', '无法连接 Antigravity，请联网后再试'],
    ['preflight-unconfirmed', '未确认 Antigravity 网络连通性，没有启动额度查询'],
    ['query-timeout', 'Antigravity 额度查询超时，请稍后重试'],
    ['format-incompatible', '无法识别当前 Antigravity CLI 返回的额度格式'],
    ['verification-required', 'Google 要求验证账号，请在终端运行 agy usage 并完成浏览器验证后重试'],
    ['authorization-required', 'Antigravity 明确要求验证或登录，请在 CLI 中处理后重试'],
    ['query-failed', '额度查询失败，原因未确认'],
    ['cli-not-installed', '未检测到 Antigravity CLI'],
    ['cli-version-unsupported', '请更新 Antigravity CLI 后重试'],
    ['no-quota', 'Antigravity 暂未返回可用额度'],
    ['unavailable', '本机后台未启用 Antigravity']
  ]);
  let submittingRefresh = false;
  let shownAttempt;

  function refreshPending() {
    return shownAttempt?.status === 'pending' && Date.now() - shownAttempt.startedAt <= 45000;
  }
  function showQuotaAttempt(attempt) {
    if (shownAttempt?.status === 'pending' && !refreshPending()) {
      refreshStatus.textContent = '未收到刷新结果，可重新查询';
      quotaActions.removeAttribute('aria-busy');
    }
    const startedAt = Date.parse(attempt?.startedAt);
    const message = quotaMessages.get(attempt?.status);
    const age = Date.now() - startedAt;
    if (!message || !(age >= -30000 && age <= 45000) || startedAt < (shownAttempt?.startedAt ?? 0)) return false;
    // A polling response may have been generated before the POST response arrived.
    if (shownAttempt?.startedAt === startedAt && shownAttempt.status !== 'pending' && attempt.status === 'pending') return true;
    shownAttempt = { startedAt, status:attempt.status };
    refreshStatus.textContent = message;
    if (attempt.status === 'pending') quotaActions.setAttribute('aria-busy', 'true');
    else quotaActions.removeAttribute('aria-busy');
    return true;
  }

  quotaActions.addEventListener('click', async event => {
    if (quotaActions.hidden || !event.target.closest('[data-quota-refresh]') || submittingRefresh || refreshPending()) return;
    if (!onHostPage || !enabled()) {
      refreshStatus.textContent = '连接本机后台后可刷新额度';
      return;
    }
    submittingRefresh = true;
    const previousAttempt = shownAttempt;
    quotaActions.setAttribute('aria-busy', 'true');
    refreshStatus.textContent = '正在向 Antigravity 查询额度…';
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), 4000);
    try {
      const response = await fetch('/wallpaper/antigravity-quota/refresh', {method:'POST', mode:'same-origin',
        referrer:hostPage, referrerPolicy:'same-origin', credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      if (!response.ok && shownAttempt !== previousAttempt) return;
      if (response.status === 401) refreshStatus.textContent = '请先授权连接本机后台';
      else if (response.status === 403) refreshStatus.textContent = '壁纸刷新请求未通过本机校验';
      else if (response.status === 404) refreshStatus.textContent = '请更新 STELLAR Host 后重试';
      else if (!response.ok) refreshStatus.textContent = '额度刷新失败，请稍后重试';
      else if (!showQuotaAttempt(await response.json()) && shownAttempt === previousAttempt)
        refreshStatus.textContent = '请更新 STELLAR Host 后重试';
    } catch {
      if (shownAttempt === previousAttempt) refreshStatus.textContent = '未收到刷新回执，等待本机后台更新';
    }
    finally {
      clearTimeout(timer);
      if (!refreshPending()) quotaActions.removeAttribute('aria-busy');
      submittingRefresh = false;
    }
  });
  function status(message, pairing = false) {
    document.querySelectorAll('[data-host-reading]').forEach(el => { el.textContent = message; });
    document.querySelectorAll('[data-host-pair]').forEach(el => {
      el.hidden = !pairing;
      el.href = hostPage + 'setup' + (managed() ? window.STELLAR_BRIDGE.wallpaperFragment() : '');
    });
  }
  if (isLocalPack) {
    window.STELLAR_BRIDGE?.startOfflineDemo();
    const version = document.body.dataset.stellarVersion;
    function checkMarker(name) {
      return new Promise(resolve => {
        const marker = new Image();
        const timer = setTimeout(() => finish(false), 3500);
        function finish(found) {
          clearTimeout(timer);
          marker.onload = marker.onerror = null;
          resolve(found);
        }
        marker.onload = () => finish(marker.naturalWidth === 7 && marker.naturalHeight === 3);
        marker.onerror = () => finish(false);
        marker.src = hostPage + name;
      });
    }
    async function probe() {
      if (window.STELLAR_WE_PUSH && document.body.dataset.live === 'true') {
        setTimeout(probe, 15000);
        return;
      }
      const available = await checkMarker('presence.svg');
      if (available && enabled() && version && !(await checkMarker('presence-' + version + '.svg'))) {
        panel.hidden = false;
        status('Host 版本不匹配或检测失败 · 请使用 STELLAR ' + version + ' 配套包');
        setTimeout(probe, 5000);
        return;
      }
      if (available && enabled() && window.STELLAR_BRIDGE) {
        if (window.STELLAR_WE_PUSH) {
          if (document.body.dataset.live !== 'true')
            status('等待本机推送 · 请在托盘开启自动连接，或使用本机 URL 配对');
          setTimeout(probe, 15000);
          return;
        }
        // WE 2.9 Workshop pages can load the marker but cannot navigate to the Host.
        // Only a page still running after the navigation attempt needs this hint.
        if (version) setTimeout(() => {
          if (!enabled()) return;
          panel.hidden = false;
          status(location.protocol === 'file:'
            ? '离线演示 · Wallpaper Engine 2.9 请从 URL 打开 ' + hostPage + '#we=1'
            : '离线演示 · 请在 Host 启动后重新应用 Lively 壁纸');
        }, 4000);
        location.replace(hostPage + window.STELLAR_BRIDGE.wallpaperFragment());
        return;
      }
      status(available ? '在线 · 可在壁纸属性中开启自动连接' : '未检测到服务 · 请安装或启动 STELLAR Host');
      setTimeout(probe, 5000);
    }
    probe();
    return;
  }
  if (!onHostPage) {
    // Local http static preview (Live Server etc.) — still fill the instance UI.
    if (location.hostname === '127.0.0.1' || location.hostname === 'localhost') {
      window.STELLAR_BRIDGE?.startOfflineDemo();
    }
    return;
  }
  // Host page: show labeled fake data until a real telemetry snapshot arrives.
  window.STELLAR_BRIDGE?.startOfflineDemo();
  window.STELLAR_BRIDGE?.setRecentReader?.(async (provider, signal) => {
    if (!enabled() || !window.STELLAR_TELEMETRY.providerIds.includes(provider)) throw Error('Unavailable');
    const response = await fetch('/wallpaper/consumption/recent/' + provider, {
      mode:'same-origin', credentials:'same-origin', cache:'no-store', redirect:'error',
      headers:{'X-Stellar-Client':'1'}, signal
    });
    if (!response.ok) throw Object.assign(Error('History unavailable'), {status:response.status});
    return response.json();
  });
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
  // Settings visibility is shared with the tray and other wallpaper windows.
  const drawerClose = document.getElementById('drawerClose');
  let panelState;
  let panelRevision = 0;
  function updatePanel(visible) {
    if (visible === panelState) return;
    if (panelState !== undefined || visible) window.STELLAR_BRIDGE?.applySettingsPanel(visible);
    panelState = visible;
  }
  async function pollPanel() {
    if (!enabled()) { updatePanel(false); setTimeout(pollPanel, 1200); return; }
    if (drawerClose.disabled) { setTimeout(pollPanel, 1200); return; }
    const revision = panelRevision;
    let timer;
    try {
      const abort = new AbortController();
      timer = setTimeout(() => abort.abort(), 2000);
      const response = await fetch('/wallpaper/ui-state', {credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      const visible = response.ok && await response.json() === true;
      if (revision === panelRevision) updatePanel(enabled() && visible);
    } catch { if (revision === panelRevision) updatePanel(false); }
    finally { clearTimeout(timer); setTimeout(pollPanel, 1200); }
  }
  drawerClose.addEventListener('click', async () => {
    if (!enabled() || drawerClose.disabled) return;
    drawerClose.disabled = true;
    panelRevision++;
    const abort = new AbortController();
    const timer = setTimeout(() => abort.abort(), 2000);
    try {
      const response = await fetch('/wallpaper/ui-state', {method:'POST', mode:'same-origin',
        referrer:hostPage, referrerPolicy:'same-origin', credentials:'same-origin', cache:'no-store',
        headers:{'X-Stellar-Client':'1'}, signal:abort.signal});
      if (response.status === 204) updatePanel(false);
    } catch {
      // The next poll reconciles the drawer if the response was interrupted.
    } finally {
      clearTimeout(timer);
      drawerClose.disabled = false;
    }
  });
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
        else if (response.status === 503) {
          status('在线 · 正在等待首帧数据');
          window.STELLAR_BRIDGE?.startOfflineDemo();
        }
        else status('连接异常 · HTTP ' + response.status);
        throw Error('Unavailable');
      }
      const frame = await response.json();
      if (!enabled()) { window.STELLAR_BRIDGE?.disconnect(); return; }
      window.STELLAR_BRIDGE?.applyMonitoringFrame(frame);
      const age = Date.now() - Date.parse(frame.generatedAt);
      const fresh = frame.protocolVersion === 1 && age >= -30000 && age <= window.STELLAR_SETTINGS.maxFrameAgeMs;
      if (fresh) {
        showQuotaAttempt(frame.antigravityRefresh);
      }
      status(fresh
        ? '在线 · 数据更新于 ' + new Date(frame.generatedAt).toLocaleTimeString()
        : '在线 · 等待有效监控数据');
      delay = 5000;
    } catch (error) {
      window.STELLAR_BRIDGE?.invalidateRecent?.();
      if (error.message !== 'Unavailable') {
        reportPoll(error.name);
        status(error instanceof SyntaxError ? '在线 · 数据格式异常' : '连接中断 · 正在重试');
      }
      // Keep the labeled instance demo visible while Host telemetry is unavailable.
      // Do not invent live account recovery — startOfflineDemo is explicitly badge-marked.
      window.STELLAR_BRIDGE?.startOfflineDemo();
      delay = Math.min(10000, delay + 1000);
    } finally {
      clearTimeout(timer);
      if (shownAttempt && Date.now() - shownAttempt.startedAt > 45000) {
        if (shownAttempt.status === 'pending') refreshStatus.textContent = '尚未收到查询结果，可手动重试';
        else refreshStatus.textContent = '';
        shownAttempt = undefined;
        quotaActions.removeAttribute('aria-busy');
      }
      setTimeout(poll, delay);
    }
  }
  poll();
})();
