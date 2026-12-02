const test = require('node:test');
const assert = require('node:assert/strict');
const adapter = require('./telemetry-adapter.js');

test('starry-night slot normalization keeps fixed 3-seat order without duplicates', () => {
  assert.deepEqual(adapter.normalizeAgentSlots(['codex', 'claude', 'antigravity']), ['codex', 'claude', 'antigravity']);
  assert.deepEqual(adapter.normalizeAgentSlots(['claude', 'claude', 'none']), ['claude', 'none', 'none']);
  assert.deepEqual(adapter.changeAgentSlot(['codex', 'claude', 'antigravity'], 0, 'claude'), ['claude', 'codex', 'antigravity']);
  assert.deepEqual(adapter.changeAgentSlot(['codex', 'claude', 'antigravity'], 1, 'none'), ['codex', 'none', 'antigravity']);
});

test('starry-night telemetry adapter formats tokens and enforces fresh protocol frame', () => {
  assert.equal(adapter.formatTokens(null), '未知');
  assert.equal(adapter.formatTokens(4200000), '4.2M');
  assert.equal(adapter.adapt({ protocolVersion: 2, agents: [], quotas: [] }), null);

  const now = Date.parse('2026-12-02T10:00:00.000Z');
  const frame = {
    protocolVersion: 1,
    generatedAt: '2026-12-02T09:59:55.000Z',
    agents: [
      {
        provider: 'codex',
        activity: 'Working',
        sessions: { state: 'fresh' },
        consumption: { state: 'fresh' },
        statistics: { today: { totalTokens: 120000 }, week: { totalTokens: 900000 }, recentTokensPerSecond: 42 }
      }
    ],
    quotas: [
      {
        provider: 'codex',
        sourceId: 'acc-1',
        accountVerified: true,
        health: { state: 'fresh', observedAt: '2026-12-02T09:59:50.000Z' },
        windows: [
          { durationSeconds: 18000, remainingPercent: 66, resetsAt: '2026-12-02T12:00:00.000Z' },
          { durationSeconds: 604800, remainingPercent: 78, resetsAt: '2026-12-05T00:00:00.000Z' }
        ]
      }
    ]
  };
  const out = adapter.adapt(frame, {}, now);
  assert.equal(out.agents.codex.fiveHourRemainingPct, 66);
  assert.equal(out.agents.codex.weeklyRemainingPct, 78);
  assert.equal(out.agents.codex.todayTotalTokens, 120000);
  assert.equal(out.agents.codex.activity, 'working');
});

