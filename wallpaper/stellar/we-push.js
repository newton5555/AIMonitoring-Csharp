/* Workshop-only receiver. No credentials or telemetry are fetched by the file page. */
(() => {
  'use strict';
  if (location.protocol !== 'file:') return;
  const listener = window.wallpaperPropertyListener;
  const bridge = window.STELLAR_BRIDGE;
  if (!listener || !bridge) return;
  window.STELLAR_WE_PUSH = true;
  const apply = listener.applyUserProperties.bind(listener);
  const algorithm = {name:'RSA-OAEP', modulusLength:2048, publicExponent:new Uint8Array([1,0,1]), hash:'SHA-256'};
  let keys, last = 0, timer, generation = 0, live = false;
  const enabled = () => document.body.dataset.autoConnect === 'true';
  const status = text => document.querySelectorAll('[data-host-reading]').forEach(el => {el.textContent = text;});
  function disconnect() {
    clearTimeout(timer);
    generation++;
    keys = null;
    if (live) bridge.disconnect();
    live = false;
    status(enabled() ? '离线演示 · 等待本机 Host 推送' : '已关闭本机连接');
  }
  function reply(id, value) {
    // Only a public key or an opaque receipt goes back. No cookies, CORS access or redirects.
    return fetch('http://127.0.0.1:18765/wallpaper/we-reply', {
      method:'POST',mode:'no-cors',credentials:'omit',referrerPolicy:'no-referrer',
      redirect:'error',cache:'no-store',body:id+'.'+value
    });
  }
  async function receive(value) {
    if (!enabled() || typeof value !== 'string' || value.length > 16000 || !crypto.subtle) return;
    if (/^H1\.[A-F0-9]{48}$/.test(value)) {
      const current = ++generation;
      const pair = await crypto.subtle.generateKey(algorithm, false, ['wrapKey','unwrapKey']);
      const spki = await crypto.subtle.exportKey('spki', pair.publicKey);
      if (current !== generation || !enabled()) return;
      keys = pair;
      await reply(value.slice(3), btoa(String.fromCharCode(...new Uint8Array(spki))));
      return;
    }
    if (!keys || !value.startsWith('F1.')) return;
    const current = generation;
    const packet = Uint8Array.from(atob(value.slice(3)), c => c.charCodeAt(0));
    if (packet.length <= 284) return;
    const aes = await crypto.subtle.unwrapKey('raw',packet.slice(0,256),keys.privateKey,
      {name:'RSA-OAEP'}, {name:'AES-GCM'}, false, ['decrypt']);
    const plain = await crypto.subtle.decrypt({name:'AES-GCM',iv:packet.slice(256,268)},aes,packet.slice(268));
    const [id,stamp,json] = new TextDecoder().decode(plain).split('\n');
    const generated = Number(stamp), age = Date.now() - generated;
    if (!enabled() || current !== generation || !/^[A-F0-9]{48}$/.test(id) ||
        !Number.isSafeInteger(generated) || generated <= last || age < -3000 || age > 30000) return;
    const {agents,quotas} = JSON.parse(json);
    if (!bridge.applyMonitoringFrame({protocolVersion:1,generatedAt:new Date(generated).toISOString(),agents,quotas})) return;
    live = true;
    last = generated;
    clearTimeout(timer);
    timer = setTimeout(disconnect, Math.max(0,60000-age));
    status('已连接 · Wallpaper Engine 本机推送');
    await reply(id,'ok');
  }
  listener.applyUserProperties = props => {
    const {stellarframe,...visual} = props;
    if (Object.keys(visual).length) apply(visual);
    if (!enabled()) disconnect();
    else if (stellarframe) receive(stellarframe.value).catch(() => {}); // invalid or previous-session packet
  };
})();
