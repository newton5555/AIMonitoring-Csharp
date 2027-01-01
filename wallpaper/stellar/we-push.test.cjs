const test = require('node:test');
const assert = require('node:assert/strict');
const {webcrypto: crypto} = require('node:crypto');
const vm = require('node:vm');
const source = require('node:fs').readFileSync(require.resolve('./we-push.js'), 'utf8');

test('Workshop accepts only fresh frames for the current session and expires to demo', async () => {
  const replies = [], frames = [], pending = [];
  let expiry, disconnected = 0;
  const dataset = {autoConnect:'true'};
  const listener = {applyUserProperties(props) {
    dataset.autoConnect = String(props.connectlocalhost.value);
  }};
  const window = {wallpaperPropertyListener:listener, STELLAR_BRIDGE:{
    applyMonitoringFrame(frame) { frames.push(frame); return true; },
    disconnect() { disconnected++; }
  }};
  const subtle = new Proxy(crypto.subtle, {get(target, method) {
    return (...args) => {
      const operation = target[method](...args);
      pending.push(operation);
      return operation;
    };
  }});
  vm.runInNewContext(source, {
    window, location:{protocol:'file:'}, crypto:{subtle}, TextDecoder, atob, btoa,
    document:{body:{dataset},querySelectorAll:()=>[]},
    setTimeout(fn, delay) { expiry = {fn,delay}; }, clearTimeout() {},
    fetch(url, options) { replies.push({url,...options}); }
  });
  async function deliver(value) {
    listener.applyUserProperties({stellarframe:{value}});
    do {
      await Promise.allSettled(pending.splice(0));
      await new Promise(resolve => setImmediate(resolve));
    } while (pending.length);
  }
  const id = 'A'.repeat(48);
  await deliver('H1.'+id);
  const first = replies[0];
  assert.equal(first.url,'http://127.0.0.1:18765/wallpaper/we-reply');
  assert.equal(first.credentials,'omit');
  assert.equal(first.redirect,'error');
  assert.equal(first.mode,'no-cors');
  const rsa = await crypto.subtle.importKey('spki', Buffer.from(first.body.split('.')[1],'base64'),
    {name:'RSA-OAEP',hash:'SHA-256'}, false, ['wrapKey']);
  const aes = await crypto.subtle.generateKey({name:'AES-GCM',length:256},true,['encrypt']);
  const wrapped = await crypto.subtle.wrapKey('raw',aes,rsa,'RSA-OAEP');
  async function packet(stamp) {
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const data = Buffer.from(id+'\n'+stamp+'\n{"agents":[],"quotas":[]}');
    const cipher = await crypto.subtle.encrypt({name:'AES-GCM',iv},aes,data);
    return 'F1.'+Buffer.concat([Buffer.from(wrapped),iv,Buffer.from(cipher)]).toString('base64');
  }
  await deliver(await packet(Date.now()-31000));
  assert.equal(frames.length,0);
  const fresh = await packet(Date.now()-1000);
  await deliver(fresh);
  await deliver(fresh);
  assert.equal(frames.length,1);
  assert.equal(replies.length,2);
  assert.equal(replies[1].body,id+'.ok');
  assert.ok(expiry.delay > 0 && expiry.delay <= 59000);
  expiry.fn();
  assert.equal(disconnected,1);
  await deliver(await packet(Date.now()));
  await deliver('H1.'+'B'.repeat(48));
  await deliver(await packet(Date.now()));
  assert.equal(frames.length,1);
  assert.equal(replies.length,3);
  listener.applyUserProperties({connectlocalhost:{value:false}});
  await deliver('H1.'+id);
  assert.equal(replies.length,3);
});
