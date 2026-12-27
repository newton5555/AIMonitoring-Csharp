const {test}=require('node:test');
const assert=require('node:assert/strict');
const {adapt,adaptRecentDays,formatQuotaFailure,formatQoderPlanExpiry}=require('./telemetry-adapter.js');
const now=Date.parse('2026-12-01T00:00:00Z'), generatedAt=new Date(now).toISOString();
const reset=new Date(now+3600000).toISOString();
const window=(durationSeconds,remainingPercent,limitId='codex')=>({durationSeconds,remainingPercent,limitId,resetsAt:reset});
const source=(provider='codex',id='a',verified=true)=>({provider,sourceId:id,accountVerified:verified,health:{state:'fresh'},windows:[window(604800,0),window(18000,80)]});
const fixture=()=>({protocolVersion:1,generatedAt,agents:[{provider:'codex',activity:'Working',sessions:{state:'fresh'},consumption:{state:'fresh'},statistics:{today:{totalTokens:123456789},recentTokensPerSecond:123}}],quotas:[source()]});
test('valid frame preserves zero, daily totals and activity',()=>{const a=adapt(fixture(),{},now).agents.codex;assert.equal(a.weeklyRemainingPct,0);assert.equal(a.fiveHourRemainingPct,80);assert.equal(a.todayTotalTokens,123456789);assert.equal(a.activity,'working');assert.ok(a.recentRateNorm>0&&a.recentRateNorm<1)});
test('missing and stale sources do not turn into zero',()=>{let f=fixture();f.agents[0].consumption.state='failed';f.quotas[0].health.state='stale';const a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,null);assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourRemainingPct,null)});
test('local token panel preserves recorded totals and only shows zero with complete coverage',()=>{
  const f=fixture();
  const agent=f.agents[0];
  agent.statistics.yesterday={totalTokens:0};
  agent.statistics.month={totalTokens:1300000};
  agent.statistics.year={totalTokens:60000000};
  agent.statistics.week={totalTokens:25000000};
  let metrics=adapt(f,{},now).agents.codex;
  assert.equal(metrics.yesterdayTokens,null);
  assert.equal(metrics.monthToDateTokens,1300000);
  assert.equal(metrics.yearToDateTokens,60000000);
  assert.equal(metrics.weeklyTotalTokens,25000000);
  agent.coverage={failedFiles:0,deferredFiles:0};
  metrics=adapt(f,{},now).agents.codex;
  assert.equal(metrics.yesterdayTokens,0);
  agent.consumption.state='stale';
  metrics=adapt(f,{},now).agents.codex;
  assert.equal(metrics.yesterdayTokens,null);
  assert.equal(metrics.monthToDateTokens,null);
  assert.equal(metrics.yearToDateTokens,null);
  assert.equal(metrics.weeklyTotalTokens,null);
});
test('recent chart accepts fifteen consecutive dates across the year boundary and keeps unknown distinct from zero',()=>{
  const days=Array.from({length:15},(_,index)=>({
    date:new Date(Date.UTC(2026,11,23+index)).toISOString().slice(0,10),
    totalTokens:index===0 ? null : index===1 ? 0 : 40
  }));
  const context={provider:'codex',localDate:'2027-01-06',timeZoneId:'China Standard Time'};
  assert.deepEqual(adaptRecentDays(days,context),days);
  assert.deepEqual(adaptRecentDays(days.slice(1),context),[]);
  assert.deepEqual(adaptRecentDays([days[1],...days.slice(1)],context),[]);
});
test('ambiguous accounts require explicit selection',()=>{let f=fixture();f.quotas.push(source('codex','b'));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);assert.equal(adapt(f,{quotaSelection:{codex:{sourceId:'a'}}},now).agents.codex.weeklyRemainingPct,0)});
test('ambiguous limit buckets require explicit selection',()=>{let f=fixture();f.quotas[0].windows.push(window(604800,90,'other'));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);assert.equal(adapt(f,{quotaSelection:{codex:{limitId:'other'}}},now).agents.codex.weeklyRemainingPct,90)});
test('unbound Claude is opt-in only',()=>{let f=fixture();f.quotas.push(source('claude','c',false));assert.equal(adapt(f,{},now).agents.claude.weeklyRemainingPct,null);assert.equal(adapt(f,{acceptUnboundClaudeQuota:true},now).agents.claude.weeklyRemainingPct,0)});
test('expired timestamp does not reset quota',()=>{let f=fixture();f.quotas[0].windows[0].resetsAt=generatedAt;assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null)});
test('stale frame and wrong version are rejected',()=>{let f=fixture();assert.equal(adapt(f,{},now+20001),null);f.protocolVersion=2;assert.equal(adapt(f,{},now),null)});
test('invalid numeric data and unavailable sessions are unknown',()=>{let f=fixture();f.agents[0].statistics.today.totalTokens=-1;f.agents[0].sessions.state='failed';f.quotas[0].windows[1].remainingPercent=101;let a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,null);assert.equal(a.activity,'unknown');assert.equal(a.fiveHourRemainingPct,null)});

test('current CLI without account ID supports live display only',()=>{let f=fixture();f.quotas=[source('codex','current-cli',false)];const a=adapt(f,{},now).agents.codex;assert.equal(a.weeklyRemainingPct,0);assert.equal(a.fiveHourRemainingPct,80);assert.equal(a.quotaAccountVerified,false);f.quotas.push(source('codex','a',true));assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);});
test('arbitrary unverified Codex sources remain rejected',()=>{let f=fixture();f.quotas=[source('codex','untrusted',false)];assert.equal(adapt(f,{},now).agents.codex.weeklyRemainingPct,null);});
test('weekly total is independent from subscription quota, preserves zero and unknown',()=>{const f=fixture();const s=f.agents[0].statistics;s.week={totalTokens:987654321};assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,987654321);s.week.totalTokens=0;assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,0);s.week.totalTokens=null;assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,null);delete s.week;s.weekly={totalTokens:150};assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,150);s.weekly.totalTokens=-1;assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,null);s.weekly.totalTokens=150;f.agents[0].consumption.state='failed';assert.equal(adapt(f,{},now).agents.codex.weeklyTotalTokens,null);});
test('a missing or expired window does not hide another known window',()=>{const f=fixture();f.quotas[0].windows[0].resetsAt=generatedAt;let a=adapt(f,{},now).agents.codex;assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourRemainingPct,80);f.quotas[0].windows=[window(604800,30)];a=adapt(f,{},now).agents.codex;assert.equal(a.weeklyRemainingPct,30);assert.equal(a.fiveHourRemainingPct,null);});

test('Codex missing today is unknown, account fallback is explicit and never summed',()=>{const f=fixture();const s=f.agents[0].statistics;s.today.totalTokens=0;s.week={totalTokens:21345307};f.quotas[0].accountTokenUsage={todayTokens:null,recentSevenTokens:439211571,lastReportedDate:'2026-11-28'};let a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,null);assert.equal(a.weeklyTotalTokens,21345307);assert.equal(a.accountRecentSevenTokens,439211571);f.quotas[0].accountTokenUsage.todayTokens=25;a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,25);assert.equal(a.todayTokenScope,'account');s.today.totalTokens=50;a=adapt(f,{},now).agents.codex;assert.equal(a.todayTotalTokens,50);assert.equal(a.todayTokenScope,'local');f.quotas[0].health.state='stale';assert.equal(adapt(f,{},now).agents.codex.accountRecentSevenTokens,null);});

test('token display uses decimal K M B T with exact hover values and safe rounding',()=>{const {formatTokens,exactTokens}=require('./telemetry-adapter.js');for(const [n,want] of [[0,'0'],[999,'999'],[1000,'1K'],[1234,'1.23K'],[21345307,'21.35M'],[439211571,'439.21M'],[11000098286,'11B'],[999999,'1M'],[999999999,'1B'],[1234567890123,'1.23T']])assert.equal(formatTokens(n),want);for(const n of [null,undefined,-1,1.5,NaN,Infinity,'1000']){assert.equal(formatTokens(n),'未知');assert.equal(exactTokens(n),'')}assert.equal(exactTokens(21345307),'21,345,307 Tokens')});

test('third agent has independent local telemetry without inventing quota',()=>{const f=fixture();f.agents.push({provider:'antigravity',activity:'Unknown',sessions:{state:'pending'},consumption:{state:'fresh'},statistics:{localDate:'2026-12-01',today:{totalTokens:12345},week:{totalTokens:987654},recentTokensPerSecond:10}});const a=adapt(f,{},now).agents.antigravity;assert.equal(a.todayTotalTokens,12345);assert.equal(a.weeklyTotalTokens,987654);assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourResetsAt,null);assert.equal(a.activity,'unknown');});
test('four active slots with six-slot capacity accept hidden slots, swap duplicates, and migrate the old count',()=>{const {normalizeAgentSlots,changeAgentSlot}=require('./telemetry-adapter.js');assert.deepEqual(normalizeAgentSlots(),['codex','claude','antigravity','none']);assert.deepEqual(normalizeAgentSlots(['antigravity','antigravity','invalid']),['antigravity','none','none','none']);assert.deepEqual(normalizeAgentSlots(['none','claude','none']),['none','claude','none','none']);assert.deepEqual(normalizeAgentSlots(['none','none','none']),['none','none','none','none']);assert.deepEqual(normalizeAgentSlots(['antigravity','codex','claude'],2),['antigravity','codex','none','none']);assert.deepEqual(changeAgentSlot(['codex','claude','antigravity'],0,'antigravity'),['antigravity','claude','codex','none']);assert.deepEqual(changeAgentSlot(['codex','claude','antigravity'],1,'none'),['codex','none','antigravity','none']);assert.deepEqual(changeAgentSlot(['codex','none','antigravity'],1,'antigravity'),['codex','antigravity','none','none']);assert.deepEqual(changeAgentSlot(['none','none','none'],2,'claude'),['none','none','claude','none']);assert.deepEqual(changeAgentSlot(['codex','claude','antigravity'],0,'invalid'),['codex','claude','antigravity','none']);});

test('AGY selects only Gemini quota windows, not the 3p pool or an arbitrary account',()=>{const f=fixture();f.agents.push({provider:'antigravity',consumption:{state:'fresh'},sessions:{state:'pending'},statistics:{today:{totalTokens:0},week:{totalTokens:81030590}}});const live={...source('antigravity','current-cli',false),plan:'Google AI Pro',health:{state:'fresh',observedAt:generatedAt},windows:[window(604800,27.5,'gemini'),window(18000,80,'gemini'),window(604800,99,'3p'),window(18000,10,'3p')]};f.quotas.push(live);assert.equal(adapt(f,{},now).agents.antigravity.weeklyRemainingPct,null);const settings={acceptUnboundAntigravityQuota:true};let a=adapt(f,settings,now).agents.antigravity;assert.equal(a.weeklyRemainingPct,27.5);assert.equal(a.fiveHourRemainingPct,80);assert.equal(a.quotaPlan,'Google AI Pro');assert.equal(a.quotaSource,'current-cli');assert.equal(a.quotaObservedAt,generatedAt);assert.equal(a.todayTotalTokens,0);assert.equal(a.weeklyTotalTokens,81030590);assert.equal(a.quotaAccountVerified,false);live.windows=[window(604800,99,'3p')];a=adapt(f,settings,now).agents.antigravity;assert.equal(a.weeklyRemainingPct,null);assert.equal(a.weeklyTotalTokens,81030590);});
test('AGY recent cache fallback is not combined with a live reply, expired or stale values stay unknown',()=>{const f=fixture(),settings={acceptUnboundAntigravityQuota:true};const live={...source('antigravity','current-cli',false),windows:[window(604800,42,'gemini')]};const cache={...source('antigravity','island-cache',false),windows:[window(604800,90,'gemini'),window(18000,60,'gemini')]};f.quotas=[live,cache];let a=adapt(f,settings,now).agents.antigravity;assert.equal(a.weeklyRemainingPct,42);assert.equal(a.fiveHourRemainingPct,null);live.health.state='failed';a=adapt(f,settings,now).agents.antigravity;assert.equal(a.weeklyRemainingPct,90);assert.equal(a.fiveHourRemainingPct,60);assert.equal(a.quotaSource,'island-cache');cache.windows[0].resetsAt=generatedAt;assert.equal(adapt(f,settings,now).agents.antigravity.weeklyRemainingPct,null);cache.health.state='stale';assert.equal(adapt(f,settings,now).agents.antigravity.fiveHourRemainingPct,null);});

test('AGY prefers fresh official statusline and does not merge windows from other sources',()=>{const f=fixture(),settings={acceptUnboundAntigravityQuota:true};const status={...source('antigravity','statusline',false),plan:'Pro',windows:[window(604800,75,'gemini'),window(18000,0,'gemini'),window(604800,100,'3p')]};const live={...source('antigravity','current-cli',false),windows:[window(604800,42,'gemini')]};const cache={...source('antigravity','island-cache',false),windows:[window(604800,90,'gemini')]};f.quotas=[live,status,cache];let a=adapt(f,settings,now).agents.antigravity;assert.equal(a.weeklyRemainingPct,75);assert.equal(a.fiveHourRemainingPct,0);assert.equal(a.quotaSource,'statusline');assert.equal(a.quotaPlan,'Pro');status.health.state='stale';assert.equal(adapt(f,settings,now).agents.antigravity.weeklyRemainingPct,42);});

test('AGY headless is preferred over all passive fallbacks, including an empty live response',()=>{const f=fixture(),settings={acceptUnboundAntigravityQuota:true};const headless={...source('antigravity','headless',false),windows:[window(604800,74.909508228302,'gemini'),window(18000,100,'gemini')]};const status={...source('antigravity','statusline',false),plan:'Pro',windows:[window(604800,75,'gemini'),window(18000,0,'gemini')]};const legacy={...source('antigravity','current-cli',false),windows:[window(604800,42,'gemini')]};const cache={...source('antigravity','island-cache',false),windows:[window(604800,90,'gemini')]};f.quotas=[legacy,status,cache,headless];let a=adapt(f,settings,now).agents.antigravity;assert.equal(a.quotaSource,'headless');assert.equal(a.weeklyRemainingPct,74.909508228302);assert.equal(a.fiveHourRemainingPct,100);assert.equal(a.quotaPlan,null);headless.windows=[];a=adapt(f,settings,now).agents.antigravity;assert.equal(a.quotaSource,'headless');assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourRemainingPct,null);headless.health.state='failed';headless.failureCode='headless-query-failed';assert.equal(adapt(f,settings,now).agents.antigravity.quotaSource,'statusline');status.health.state=legacy.health.state=cache.health.state='failed';assert.equal(adapt(f,settings,now).agents.antigravity.quotaFailure,'headless-query-failed');});
test('Qoder keeps decimal credits separate from tokens and never assumes weekly or 5h quotas',()=>{
  const f=fixture();
  f.agents.push({provider:'qoder',consumption:{state:'fresh'},creditUsage:{edition:'global',complete:true,localDate:'2026-12-01',today:{billableCredits:1.25,nonBillableCredits:0.4},lastSevenDays:{billableCredits:23.125,nonBillableCredits:4.5}},statistics:{today:{totalTokens:999}}});
  const get=()=>adapt(f,{},now).agents.qoder;
  assert.equal(get().todayCredits,1.25);assert.equal(get().sevenDayCredits,23.125);
  assert.equal(get().todayNonBillableCredits,0.4);assert.equal(get().todayTotalTokens,null);
  assert.equal(get().weeklyRemainingPct,null);assert.equal(get().fiveHourRemainingPct,null);
  f.agents[1].creditUsage.complete=false;assert.equal(get().todayCredits,null);assert.equal(get().creditUsageIncomplete,true);
  f.agents[1].creditUsage.complete=true;f.agents[1].consumption.state='stale';assert.equal(get().creditUsageIncomplete,false);assert.equal(get().todayCredits,null);
});
test('slot capacity remains six and current active count four; Qoder swaps without duplication',()=>{
 const {normalizeAgentSlots,changeAgentSlot,activeSlotCount,maxAgentSlots}=require('./telemetry-adapter.js');
 assert.equal(maxAgentSlots,6);assert.equal(activeSlotCount,4);
 assert.deepEqual(normalizeAgentSlots(['codex','claude','antigravity']),['codex','claude','antigravity','none']);
 assert.deepEqual(changeAgentSlot(normalizeAgentSlots(),0,'qoder'),['qoder','claude','antigravity','none']);
 assert.deepEqual(normalizeAgentSlots(['none','none','none','none','qoder']),['none','none','none','none']);
});

test('Qoder desktop quota requires a recent unbound global snapshot and keeps pools separate',()=>{
  const f=fixture(), settings={acceptUnboundQoderQuota:true};
  const desktop={provider:'qoder',sourceId:'desktop-global',accountVerified:false,health:{state:'fresh',observedAt:generatedAt},
    windows:[],creditQuota:{edition:'global',plan:'pro',included:{unit:'credits',total:1000,used:250,remaining:750,usedPercent:25},
    addOn:{unit:'credits',total:100,remaining:70},overallUsedPercent:25,quotaExceeded:false,expiresAt:reset}};
  f.quotas.push(desktop);
  const get=()=>adapt(f,settings,now).agents.qoder;
  assert.equal(adapt(f,{},now).agents.qoder.creditQuota,null);
  let a=get();assert.equal(a.creditQuota.remainingPercent,75);assert.equal(a.creditQuota.included.remaining,750);
  assert.equal(a.creditQuota.addOn.remaining,70);assert.equal(a.weeklyRemainingPct,null);assert.equal(a.fiveHourRemainingPct,null);
  assert.equal(a.weeklyResetsAt,null);assert.equal(a.creditQuota.expiresAt,reset);assert.equal(a.quotaAccountVerified,false);
  desktop.health.observedAt=new Date(now-600001).toISOString();
  a=get();assert.equal(a.creditQuota,null);assert.equal(a.creditQuotaStatus,'stale');
  desktop.health.observedAt=generatedAt;desktop.health.state='stale';
  assert.equal(get().creditQuota,null);desktop.health.state='fresh';
  desktop.creditQuota.edition='china';assert.equal(get().creditQuota,null);
  desktop.creditQuota.edition='global';f.quotas.push({...desktop});assert.equal(get().creditQuota,null);
});
test('Qoder exhausted zero-capacity pool is not a full quota; unknown is not exhausted',()=>{
  const {normalizeCreditAccountQuota}=require('./telemetry-adapter.js');
  const q={edition:'global',included:{unit:'credits',total:0,used:0,remaining:0,usedPercent:0},overallUsedPercent:0,quotaExceeded:true};
  assert.equal(normalizeCreditAccountQuota(q).remainingPercent,0);
  q.quotaExceeded=false;assert.equal(normalizeCreditAccountQuota(q).remainingPercent,null);
  q.included={unit:'credits',total:100,remaining:100,used:0};assert.equal(normalizeCreditAccountQuota(q).remainingPercent,100);
  q.included.unit='tokens';assert.equal(normalizeCreditAccountQuota(q).included,null);
});

test('Qoder CLI is the single preferred source, fallback retains CLI failure and never merges pools',()=>{
  const f=fixture(), settings={acceptUnboundQoderQuota:true};
  const quota={edition:'global',included:{unit:'credits',total:100,remaining:20,used:80,usedPercent:80},overallUsedPercent:80};
  const live={provider:'qoder',sourceId:'current-cli',accountVerified:false,health:{state:'fresh',observedAt:generatedAt},creditQuota:quota,windows:[]};
  const desktop={...live,sourceId:'desktop-global',health:{state:'fresh',observedAt:generatedAt},creditQuota:{...quota,overallUsedPercent:40,addOn:{unit:'credits',total:10,remaining:10}}};
  f.quotas=[live,desktop];
  let a=adapt(f,settings,now).agents.qoder;
  assert.equal(a.quotaSource,'current-cli');assert.equal(a.creditQuota.remainingPercent,20);assert.equal(a.creditQuota.addOn,null);
  assert.equal(adapt(f,{},now).agents.qoder.quotaSource,'current-cli');
  live.health.state='failed';live.failureCode='authorization-expired';live.lastCreditQuota=live.creditQuota;live.creditQuota=null;
  a=adapt(f,settings,now).agents.qoder;
  assert.equal(a.quotaSource,'desktop-global');assert.equal(a.creditQuota.remainingPercent,60);assert.equal(a.quotaFailure,'authorization-expired');
  desktop.health.state='stale';desktop.lastCreditQuota=desktop.creditQuota;desktop.creditQuota=null;
  a=adapt(f,settings,now).agents.qoder;
  assert.equal(a.creditQuota,null);assert.equal(a.creditQuotaStatus,'stale');assert.ok(a.historicalCreditQuota);
  live.health.state='fresh';live.creditQuota=quota;live.failureCode=null;
  assert.equal(adapt(f,settings,now).agents.qoder.quotaSource,'current-cli');
});
test('Credit history preserves decimal, zero and unknown without inventing token totals',()=>{
  const days=Array.from({length:15},(_,i)=>({date:new Date(Date.UTC(2026,11,1+i)).toISOString().slice(0,10),totalCredits:i===0?null:i===1?0:1.125}));
  const context={provider:'qoder',edition:'global',localDate:'2026-12-15',timeZoneId:'UTC'};
  assert.deepEqual(adaptRecentDays(days,context),[]);
  days.forEach(d=>d.edition='global');
  assert.deepEqual(adaptRecentDays(days,context),days);
  assert.deepEqual(adaptRecentDays(days,{...context,provider:'codex'}),[]);
});
test('constellation layouts follow visible slot count and retain spacing and safe margins across aspect ratios',()=>{
  const {constellationLayouts,fitConstellation,focusedSatellite,normalizeAgentSlots}=require('./telemetry-adapter.js');
  assert.deepEqual(constellationLayouts[0].pts,[]);
  assert.deepEqual(constellationLayouts[1].pts,[[0,0.06]]);
  assert.deepEqual(constellationLayouts[4].pts,[[-.61,-.11],[-.22,.42],[.18,-.21],[.61,.25]]);
  for(const n of [0,1,2,3,4,5,6]) {
    const preset=constellationLayouts[n];
    assert.equal(preset.pts.length,n);
    assert.ok(preset.pts.every(([x,y])=>Math.abs(x)<.80 && Math.abs(y)<.55));
    for (const aspect of [390/700,16/9,32/9]) {
      const fitted=fitConstellation(n,aspect);
      assert.equal(fitted.pts.length,n);
      assert.ok(fitted.scale>0&&fitted.scale<=preset.scale);
      if(n>=2&&n<=4)for(let i=0;i<n;i++)for(let j=i+1;j<n;j++){
        const [x,y]=fitted.pts[i],[xx,yy]=fitted.pts[j];
        assert.ok(Math.hypot(x-xx,y-yy)>.24,'distinct active stars retain breathing room');
      }
      assert.equal(new Set(fitted.pts.map(p=>p.join(','))).size,n);
      assert.ok(fitted.pts.every(([x,y])=>Math.abs(x)<.80 && Math.abs(y)<.55));
    }
  }
  assert.deepEqual(normalizeAgentSlots(['none','qoder','none','claude']),['none','qoder','none','claude']);
  assert.deepEqual(normalizeAgentSlots(['antigravity','none','codex','none']),['antigravity','none','codex','none']);
  for(const n of [4,5,6]) {
    for(const drawer of [false,true]){
      const pts=Array.from({length:n-1},(_,i)=>focusedSatellite(n,i,drawer));
      assert.equal(new Set(pts.map(p=>p.join(','))).size,n-1);
      assert.ok(pts.every(p=>Math.hypot(...p)>.3));
    }
  }
  assert.equal(normalizeAgentSlots()[3],'none');
});

test('CN edition isolates local credits and both live and historical quota sources',()=>{
  const f=fixture(), settings={acceptUnboundQoderQuota:true};
  const agent={provider:'qoder',qoderEdition:'cn',consumption:{state:'fresh'},
    creditUsage:{complete:true,edition:'cn',today:{billableCredits:1.25}}};
  f.agents=f.agents.filter(a=>a.provider!=='qoder').concat(agent);
  const q={provider:'qoder',sourceId:'current-cli',health:{state:'fresh',observedAt:generatedAt},windows:[],
    creditQuota:{edition:'cn',included:{unit:'credits',total:100,remaining:60},overallUsedPercent:40}};
  const foreign={...q,sourceId:'desktop-global',health:{...q.health},creditQuota:{...q.creditQuota,edition:'global',overallUsedPercent:99}};
  f.quotas=[q,foreign];
  let a=adapt(f,settings,now).agents.qoder;
  assert.equal(a.qoderEdition,'cn');assert.equal(a.todayCredits,1.25);
  assert.equal(a.creditQuota.remainingPercent,60);
  q.health.state='failed';q.failureCode='authorization-expired';q.lastCreditQuota=q.creditQuota;q.creditQuota=null;
  a=adapt(f,settings,now).agents.qoder;
  assert.equal(a.creditQuota,null);assert.equal(a.historicalCreditQuota.edition,'cn');
  const fallback={...foreign,sourceId:'desktop-cn',creditQuota:{...foreign.creditQuota,edition:'cn',overallUsedPercent:20}};
  f.quotas.push(fallback);
  a=adapt(f,settings,now).agents.qoder;assert.equal(a.quotaSource,'desktop-cn');assert.equal(a.creditQuota.remainingPercent,80);
  agent.qoderEdition='global';
  a=adapt(f,settings,now).agents.qoder;assert.equal(a.todayCredits,null);assert.equal(a.quotaSource,'desktop-global');
  assert.equal(a.historicalCreditQuota,null);
});

test('AGY last quota persists after reset and failure but never drives live energy',()=>{
  const f=fixture(), settings={acceptUnboundAntigravityQuota:true};
  const observedAt=new Date(now-86400000).toISOString();
  const saved={...source('antigravity','headless',false),health:{state:'stale',observedAt},windows:[
    {...window(604800,74,'gemini'),resetsAt:observedAt},
    {...window(18000,0,'gemini'),resetsAt:observedAt}]};
  f.antigravityLastQuota=saved;
  f.quotas=[{...saved,health:{state:'failed',observedAt}}];
  let a=adapt(f,settings,now).agents.antigravity;
  assert.equal(a.weeklyRemainingPct,null);
  assert.equal(a.fiveHourRemainingPct,null);
  assert.equal(a.weeklyResetsAt,null);
  assert.equal(a.fiveHourResetsAt,null);
  assert.equal(a.historicalWeeklyRemainingPct,74);
  assert.equal(a.historicalFiveHourRemainingPct,0);
  assert.equal(a.historicalQuotaObservedAt,observedAt);
  assert.equal(adapt(f,{},now).agents.antigravity.historicalWeeklyRemainingPct,null);
  f.quotas=[{...source('antigravity','statusline',false),health:{state:'fresh',observedAt:generatedAt},windows:[window(604800,88,'gemini')]}];
  a=adapt(f,settings,now).agents.antigravity;
  assert.equal(a.weeklyRemainingPct,88);
  assert.equal(a.historicalFiveHourRemainingPct,null);
});
test('newer timed AGY passive capture replaces an older manual reply',()=>{
  const f=fixture(), settings={acceptUnboundAntigravityQuota:true};
  f.quotas=[
    {...source('antigravity','headless',false),health:{state:'fresh',observedAt:new Date(now-120000).toISOString()},windows:[window(604800,74,'gemini')]},
    {...source('antigravity','statusline',false),health:{state:'fresh',observedAt:generatedAt},windows:[window(604800,70,'gemini')]}];
  const a=adapt(f,settings,now).agents.antigravity;
  assert.equal(a.weeklyRemainingPct,70);
  assert.equal(a.quotaSource,'statusline');
});

test('new AGY partial and empty frames retain per-window historical observations without changing live quota',()=>{
  const f=fixture(), settings={acceptUnboundAntigravityQuota:true};
  const t=delta=>new Date(now+delta).toISOString(), cap=(sourceId,delta,win)=>({
    provider:'antigravity',sourceId,observedAt:t(delta),window:win
  });
  const manual={...source('antigravity','headless',false),
    health:{state:'fresh',observedAt:t(-120000)},windows:[window(18000,71,'gemini'),window(604800,83,'gemini')]};
  const passive={...source('antigravity','statusline',false),
    health:{state:'fresh',observedAt:generatedAt},windows:[window(18000,65,'gemini')]};
  f.quotas=[manual,passive];
  f.historicalQuotaWindows=[cap('headless',-120000,manual.windows[1]),cap('statusline',-1000,passive.windows[0])];
  let a=adapt(f,settings,now).agents.antigravity;
  assert.equal(a.fiveHourRemainingPct,65); assert.equal(a.weeklyRemainingPct,null);
  assert.equal(a.historicalWeeklyRemainingPct,83); assert.equal(a.historicalWeeklyObservedAt,t(-120000));
  assert.equal(a.historicalWeeklySource,'headless');
  passive.windows=[];
  a=adapt(f,settings,now).agents.antigravity;
  assert.equal(a.fiveHourRemainingPct,null); assert.equal(a.weeklyResetsAt,null);
  assert.equal(a.historicalFiveHourRemainingPct,65); assert.equal(a.historicalFiveHourObservedAt,t(-1000));
  assert.equal(a.historicalWeeklyRemainingPct,83); assert.equal(a.historicalQuotaObservedAt,null);
  const selected={...settings,quotaSelection:{antigravity:{sourceId:'statusline'}}};
  assert.equal(adapt(f,selected,now).agents.antigravity.historicalWeeklyRemainingPct,null);
  assert.equal(adapt(f,{},now).agents.antigravity.historicalFiveHourRemainingPct,null);
});
test('Claude exposes a failed statusline reason and a time-stamped historical value, not a live value',()=>{
  const f=fixture(), at=new Date(now-660000).toISOString();
  f.quotas=[{...source('claude','statusline/local',false),health:{state:'failed'},failureCode:'statusline-stale'}];
  f.historicalQuotaWindows=[{provider:'claude',sourceId:'statusline/local',observedAt:at,window:window(604800,0,'claude')}];
  const a=adapt(f,{acceptUnboundClaudeQuota:true},now).agents.claude;
  assert.equal(a.weeklyRemainingPct,null); assert.equal(a.weeklyResetsAt,null);
  assert.equal(a.historicalWeeklyRemainingPct,0); assert.equal(a.historicalWeeklyObservedAt,at);
  assert.equal(a.quotaFailure,'statusline-stale');
  assert.equal(adapt(f,{},now).agents.claude.historicalWeeklyRemainingPct,null);
});


test('provider-specific details do not label Qoder CLI failures as Antigravity',()=>{
  const f=fixture();
  f.quotas=['antigravity','qoder'].map(provider=>({
    provider,sourceId:provider==='qoder'?'current-cli':'headless',
    health:{state:'failed',observedAt:generatedAt},failureCode:'cli-not-installed',windows:[]
  }));
  const {agents}=adapt(f,{},now);
  assert.equal(formatQuotaFailure('qoder',agents.qoder.quotaFailure),'未找到 Qoder CLI');
  assert.equal(formatQuotaFailure('antigravity',agents.antigravity.quotaFailure),'未找到 Antigravity CLI');
  assert.equal(formatQuotaFailure('qoder','cli-version-unsupported'),'Qoder CLI 版本不兼容');
  assert.equal(formatQuotaFailure('antigravity','cli-version-unsupported'),'Antigravity CLI 版本不兼容');
  assert.equal(formatQuotaFailure('qoder','statusline-invalid'),'额度查询失败');
  assert.equal(formatQuotaFailure('claude','statusline-invalid'),'Claude Statusline 格式不兼容');
  assert.equal(formatQuotaFailure('codex','cli-not-installed'),'未找到 CLI');
});

test('AGY cache warning requires both failed caches and no usable live source',()=>{
  const f=fixture();
  const agy=()=>adapt(f,{},now).agents.antigravity;
  f.quotas.push({provider:'antigravity',sourceId:'statusline',health:{state:'failed'}});
  assert.equal(agy().agyCachesFailed,false);
  f.quotas.push({provider:'antigravity',sourceId:'island-cache',health:{state:'failed'}});
  assert.equal(agy().agyCachesFailed,true);
  f.quotas.push(source('antigravity','headless'));
  assert.equal(agy().agyCachesFailed,false);
});

test('credit details keep account pools separate and hide unavailable organization credits',()=>{
  const {creditDetails}=require('./telemetry-adapter.js');
  const quota={included:{unit:'credits',total:0,remaining:0},addOn:{unit:'credits',total:400,used:100},
    organization:{unit:'credits',available:false,remaining:900}};
  assert.deepEqual(creditDetails(quota),['附加剩余 300 Cr / 400 Cr']);
  quota.organization.available=true;
  assert.equal(creditDetails(quota)[1],'组织剩余 900 Cr');
  assert.deepEqual(creditDetails(null),[]);
});
test('AGY verification remains actionable after a transient notification',()=>{
  const f=fixture();
  f.antigravityRefresh={status:'verification-required'};
  assert.match(formatQuotaFailure('antigravity',adapt(f,{},now).agents.antigravity.quotaFailure),/验证/);
  f.antigravityRefresh={status:'updated'};
  assert.equal(adapt(f,{},now).agents.antigravity.quotaFailure,null);
});

function qoderPlanFrame() {
  return {protocolVersion:1, generatedAt, agents:[{provider:'qoder',qoderEdition:'global'}], quotas:[{
    provider:'qoder', sourceId:'current-cli', accountVerified:false, health:{state:'fresh',observedAt:generatedAt},
    windows:[], creditQuota:{edition:'global',plan:'pro',overallUsedPercent:100,quotaExceeded:true,
      expiresAt:new Date(now+12.75*86400000).toISOString()}
  }]};
}

test('Qoder live expiry uses full days from a current fresh CLI plan, independent of credit exhaustion',()=>{
  const frame=qoderPlanFrame();
  const label=()=>formatQoderPlanExpiry(adapt(frame,{},now).agents.qoder,now);
  assert.equal(label(),'套餐距到期 12 天');
  frame.quotas[0].creditQuota.expiresAt=new Date(now+3600000).toISOString();
  assert.equal(label(),'套餐距到期不到 1 天');
  frame.agents[0].qoderEdition='cn';
  frame.quotas[0].creditQuota.edition='cn';
  assert.equal(label(),'套餐距到期不到 1 天');
});

test('Qoder plan expiry hides stale, missing, invalid, mismatched and undocumented sources',()=>{
  const hidden=[
    f=>{f.quotas[0].health.state='stale';},
    f=>{f.quotas[0].health.observedAt=new Date(now-600001).toISOString();},
    f=>{f.quotas[0].health.observedAt=new Date(now+1).toISOString();},
    f=>{f.quotas[0].failureCode='authorization-expired';},
    f=>{f.quotas[0].creditQuota.edition='cn';},
    f=>{f.quotas[0].sourceId='desktop-global';},
    f=>{f.quotas[0].creditQuota.plan='invalid';},
    f=>{f.quotas[0].creditQuota.plan=null;},
    f=>{f.quotas[0].creditQuota.expiresAt=null;},
    f=>{f.quotas[0].creditQuota.expiresAt='9999-12-31T00:00:00Z';},
    f=>{f.quotas[0].creditQuota.expiresAt=generatedAt;},
    f=>{f.quotas[0].creditQuota.expiresAt='not a date';},
    f=>{f.quotas.push(f.quotas[0]);}
  ];
  for (const change of hidden) {
    const frame=qoderPlanFrame();
    change(frame);
    assert.equal(formatQoderPlanExpiry(adapt(frame,{acceptUnboundQoderQuota:true},now).agents.qoder,now),'',change.toString());
  }
});

test('visible count determines depth and layout after gaps or reordering', () => {
  const {normalizeAgentSlots,fitConstellation} = require('./telemetry-adapter.js');
  for (const slots of [
    ['none','codex','none','qoder'], ['qoder','none','claude','none'],
    ['codex','claude','antigravity','none'], ['codex','claude','qoder','antigravity']
  ]) {
    const visible = normalizeAgentSlots(slots).filter(id=>id!=='none');
    const {pts,weights,scale} = fitConstellation(visible.length,16/9);
    assert.equal(pts.length,visible.length);
    assert.equal(weights.length,visible.length);
    assert(weights[0]>weights[1]);
    for (const [i,[x,y]] of pts.entries()) {
      const radius = scale * weights[i] * 1.3 * .174 * 1.288;
      assert((1-Math.abs(x))*8/9 > radius,'max size clock must fit horizontally');
      assert((1-Math.abs(y))*.5 > radius,'clock must fit vertically');
    }
    assert(fitConstellation(visible.length,1.15).scale < scale);
  }
});
