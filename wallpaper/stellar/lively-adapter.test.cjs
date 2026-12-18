const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const script = fs.readFileSync(path.join(__dirname, 'lively-adapter.js'), 'utf8');

function load({protocol='https:', hostname='3qgnusf1.localhost', autoConnect='false', listener=true}={}) {
  const applied = [];
  const general = [];
  const paused = [];
  const body = {dataset:{}};
  if (autoConnect !== undefined && autoConnect !== null) body.dataset.autoConnect = autoConnect;
  const wallpaperPropertyListener = listener ? {
    applyUserProperties: props => applied.push(props),
    applyGeneralProperties: props => general.push(props),
    setPaused: value => paused.push(value)
  } : undefined;
  const context = {
    location: {protocol, hostname, origin: `${protocol}//${hostname}`},
    document: {body},
    window: {},
    wallpaperPropertyListener
  };
  context.global = context;
  context.window = context;
  vm.runInNewContext(script, context);
  return {applied, general, paused, body, context};
}

test('Lively virtual host marks the local pack and enables Host auto-connect', () => {
  const x = load();
  assert.equal(x.body.dataset.localPack, 'true');
  assert.equal(x.body.dataset.autoConnect, 'true');
});

test('Host page and ordinary https origins are not treated as a local pack', () => {
  const host = load({protocol:'http:', hostname:'127.0.0.1', autoConnect:'true'});
  assert.notEqual(host.body.dataset.localPack, 'true');
  assert.equal(host.body.dataset.autoConnect, 'true');
  const web = load({protocol:'https:', hostname:'example.com', autoConnect:'false'});
  assert.notEqual(web.body.dataset.localPack, 'true');
  assert.equal(web.body.dataset.autoConnect, 'true');
});

test('bare localhost is not a Lively virtual host', () => {
  const x = load({protocol:'https:', hostname:'localhost', autoConnect:'false'});
  assert.notEqual(x.body.dataset.localPack, 'true');
});

test('adapter is a no-op when Lively property callbacks have no WE listener', () => {
  const x = load({listener:false});
  assert.doesNotThrow(() => x.context.livelyPropertyListener('showdetails', false));
  assert.doesNotThrow(() => x.context.livelyWallpaperPlaybackChanged({IsPaused:true}));
  assert.deepEqual(x.applied, []);
  assert.deepEqual(x.paused, []);
});

test('Lively Customise values map onto Wallpaper Engine property listeners', () => {
  const x = load();
  x.context.livelyPropertyListener('labelHost', 'ignored');
  x.context.livelyPropertyListener('slot1', 2);
  x.context.livelyPropertyListener('mousemode', 1);
  x.context.livelyPropertyListener('quality', 0);
  x.context.livelyPropertyListener('starscale', 100);
  x.context.livelyPropertyListener('offsety', -20);
  x.context.livelyPropertyListener('fps', 45);
  x.context.livelyPropertyListener('showdetails', false);
  const clone = value => JSON.parse(JSON.stringify(value));
  assert.deepEqual(clone(x.applied), [
    {slot1:{value:'claude'}},
    {mousemode:{value:'repel'}},
    {quality:{value:'low'}},
    {starscale:{value:1}},
    {offsety:{value:-0.2}},
    {showdetails:{value:false}}
  ]);
  assert.deepEqual(clone(x.general), [{fps:{value:45}}]);
  x.context.livelyWallpaperPlaybackChanged('{"IsPaused":true}');
  x.context.livelyWallpaperPlaybackChanged({IsPaused:false});
  x.context.livelyWallpaperPlaybackChanged('not-json');
  assert.deepEqual(x.paused, [true, false]);
});
