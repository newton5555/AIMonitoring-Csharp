const {test} = require('node:test');
const assert = require('node:assert/strict');
const {
  buildManualSnapshot, defaultManualState, clampPct, hoursFromNow
} = require('./stellar-data-panel.js');
const {buildInstanceDemoSnapshot} = require('./stellar-demo-data.js');

test('manual snapshot keeps Qoder without reset orbits and clamps percents', () => {
  const now = Date.parse('2026-12-09T12:00:00+08:00');
  const state = defaultManualState(buildInstanceDemoSnapshot(now));
  state.mode = 'manual';
  state.agents.codex.weeklyRemainingPct = 120;
  state.agents.codex.fiveHourRemainingHours = 2.5;
  state.agents.qoder.todayCredits = 12.5;
  const snap = buildManualSnapshot(state, now);
  assert.equal(snap.agents.codex.weeklyRemainingPct, 100);
  assert.equal(snap.agents.codex.fiveHourResetsAt, hoursFromNow(2.5, now));
  assert.ok(snap.agents.codex.weeklyResetsAt);
  assert.equal(snap.agents.qoder.fiveHourResetsAt, undefined);
  assert.equal(snap.agents.qoder.weeklyResetsAt, undefined);
  assert.equal(snap.agents.qoder.todayCredits, 12.5);
  assert.equal(snap.agents.qoder.creditQuotaStatus, 'fresh');
  assert.equal(clampPct(-3), 0);
});

test('classic scripts can load demo data and data panel in one realm', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const vm = require('node:vm');
  const dir = __dirname;
  const ctx = { window: {}, console, localStorage: { store:{}, getItem(k){return this.store[k]||null;}, setItem(k,v){this.store[k]=String(v);}, removeItem(k){delete this.store[k];} } };
  ctx.window = ctx;
  ctx.globalThis = ctx;
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(dir, 'stellar-demo-data.js'), 'utf8'), ctx, { filename: 'stellar-demo-data.js' });
  vm.runInContext(fs.readFileSync(path.join(dir, 'stellar-data-panel.js'), 'utf8'), ctx, { filename: 'stellar-data-panel.js' });
  assert.equal(typeof ctx.STELLAR_DEMO_DATA.buildInstanceDemoSnapshot, 'function');
  assert.equal(typeof ctx.STELLAR_DATA_PANEL.buildManualSnapshot, 'function');
  assert.notEqual(ctx.STELLAR_DEMO_DATA, ctx.STELLAR_DATA_PANEL);
});
