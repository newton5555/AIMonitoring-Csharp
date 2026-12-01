const {test}=require('node:test');
const assert=require('node:assert/strict');
const {adapt}=require('./telemetry-adapter.js');
const now=Date.parse('2026-12-01T00:00:00Z'), generatedAt=new Date(now).toISOString();
const reset=new Date(now+3600000).toISOString();
const window=(durationSeconds,remainingPercent,limitId='codex')=>({durationSeconds,remainingPercent,limitId,resetsAt:reset});
const source=(provider='codex',id='a',verified=true)=>({provider,sourceId:id,accountVerified:verified,health:{state:'fresh'},windows:[window(604800,0),window(18000,80)]});
const fixture=()=>({protocolVersion:1,generatedAt,agents:[{provider:'codex',activity:'Working',sessions:{state:'fresh'},consumption:{state:'fresh'},statistics:{today:{totalTokens:123456789},recentTokensPerSecond:123}}],quotas:[source()]});
test('valid frame preserves zero, daily totals and activity',()=>{const a=adapt(fixture(),{},now).agents.codex;assert.equal(a.weeklyRemainingPct,0);assert.equal(a.fiveHourRemainingPct,80);assert.equal(a.todayTotalTokens,123456789);assert.equal(a.activity,'working');assert.ok(a.recentRateNorm>0&&a.recentRateNorm<1)});
test('missing and stale sources do not turn into zero',()=>{let f=fixture();f.agents[0].consumption.state='failed';f.quotas[0].health.state='stale';const a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,null);assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourRemainingPct,null)});
test('ambiguous accounts require explicit selection',()=>{let f=fixture();f.quotas.push(source('codex','b'));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);assert.equal(adapt(f,{quotaSelection:{codex:{sourceId:'a'}}},now).agents.codex.weeklyRemainingPct,0)});
test('ambiguous limit buckets require explicit selection',()=>{let f=fixture();f.quotas[0].windows.push(window(604800,90,'other'));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);assert.equal(adapt(f,{quotaSelection:{codex:{limitId:'other'}}},now).agents.codex.weeklyRemainingPct,90)});
test('unbound Claude is opt-in only',()=>{let f=fixture();f.quotas.push(source('claude','c',false));assert.equal(adapt(f,{},now).agents.claude.weeklyRemainingPct,null);assert.equal(adapt(f,{acceptUnboundClaudeQuota:true},now).agents.claude.weeklyRemainingPct,0)});
test('expired timestamp does not reset quota',()=>{let f=fixture();f.quotas[0].windows[0].resetsAt=generatedAt;assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null)});
test('stale frame and wrong version are rejected',()=>{let f=fixture();assert.equal(adapt(f,{},now+20001),null);f.protocolVersion=2;assert.equal(adapt(f,{},now),null)});
test('invalid numeric data and unavailable sessions are unknown',()=>{let f=fixture();f.agents[0].statistics.today.totalTokens=-1;f.agents[0].sessions.state='failed';f.quotas[0].windows[1].remainingPercent=101;let a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,null);assert.equal(a.activity,'unknown');assert.equal(a.fiveHourRemainingPct,null)});

test('current CLI without account ID supports live display only',()=>{let f=fixture();f.quotas=[source('codex','current-cli',false)];const a=adapt(f,{},now).agents.codex;assert.equal(a.weeklyRemainingPct,0);assert.equal(a.fiveHourRemainingPct,80);assert.equal(a.quotaAccountVerified,false);f.quotas.push(source('codex','a',true));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);});
test('arbitrary unverified Codex sources remain rejected',()=>{let f=fixture();f.quotas=[source('codex','untrusted',false)];assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);});
