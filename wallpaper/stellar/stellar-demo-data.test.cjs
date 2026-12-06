const {test} = require('node:test');
const assert = require('node:assert/strict');
const {buildInstanceDemoSnapshot, shouldUseInstanceDemo} = require('./stellar-demo-data.js');
const {demoResetTimes} = require('./stellar-events.js');

test('instance demo snapshot fills four agents with mid-window resets and Qoder credits', () => {
  const now = Date.parse('2026-12-06T12:00:00+08:00');
  const snap = buildInstanceDemoSnapshot(now, phase => demoResetTimes(now, phase));
  assert.deepEqual(snap.agentSlots, ['codex','claude','antigravity','qoder']);
  assert.equal(snap.agents.codex.activity, 'working');
  assert.equal(snap.agents.claude.activity, 'waiting');
  assert.equal(snap.agents.antigravity.activity, 'working');
  assert.equal(snap.agents.qoder.activity, 'idle');
  assert.ok(snap.agents.codex.fiveHourResetsAt);
  assert.ok(snap.agents.codex.weeklyResetsAt);
  assert.equal(snap.agents.qoder.fiveHourResetsAt, undefined);
  assert.equal(snap.agents.qoder.weeklyResetsAt, undefined);
  assert.equal(snap.agents.qoder.creditQuotaStatus, 'fresh');
  assert.equal(snap.agents.qoder.creditQuota.edition, 'global');
  const fiveMin = (Date.parse(snap.agents.codex.fiveHourResetsAt) - now) / 60000;
  const fiveProg = 1 - fiveMin / 300;
  assert.ok(fiveProg > 0.2 && fiveProg < 0.8, fiveProg);
});

test('instance demo context allows file, localhost and localPack but not remote https', () => {
  assert.equal(shouldUseInstanceDemo({protocol:'file:', hostname:''}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'http:', hostname:'127.0.0.1'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'http:', hostname:'localhost'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'abc.localhost'}, {}), true);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'example.com'}, {}), false);
  assert.equal(shouldUseInstanceDemo({protocol:'https:', hostname:'example.com'}, {localPack:'true'}), true);
});
