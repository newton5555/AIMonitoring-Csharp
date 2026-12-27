'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const {adapt,adaptRecentDays,recentAmount}=require('./telemetry-adapter.js');
const now=Date.parse('2026-12-31T18:00:00Z');
const calendar={timeZoneId:'China Standard Time',localDate:'2027-01-01'};
const context={provider:'codex',...calendar};
function days(today=calendar.localDate) {
  return Array.from({length:15},(_,i)=>({
    date:new Date(Date.parse(today)+(i-14)*86400000).toISOString().slice(0,10),
    totalTokens:i===0?null:i-1
  }));
}
function read(agent) {
  return adapt({agents:[{consumption:{state:'fresh'},...agent}],quotas:[],protocolVersion:1,
    generatedAt:new Date(now).toISOString()},{},now).agents[agent.provider].recentContext;
}
test('Host calendar survives missing quota and differs from UTC, across leap day and DST',()=>{
  for (const provider of ['codex','claude','antigravity']) {
    for (const localDate of ['2027-01-01','2024-03-05','2026-03-15','2026-11-04']) {
      const statistics={...calendar,localDate};
      const ctx=read({provider,statistics});
      assert.deepEqual(ctx,{...statistics,provider,edition:null});
      assert.deepEqual(adaptRecentDays(days(localDate),ctx),days(localDate));
    }
    assert.equal(read({provider,statistics:calendar,consumption:{state:'failed'}}),null);
    assert.equal(read({provider,statistics:{...calendar,localDate:'2026-02-29'}}),null);
    assert.equal(read({provider,statistics:{localDate:'2026-10-02'}}),null);
  }
});
test('Reject gaps, rollover, wrong unit, missing and unsafe readings as a whole',()=>{
  for (const replacement of [{date:'2027-01-01'},{date:'2026-02-31'}, {edition:'cn'}, {totalCredits:1},
    ...[undefined,NaN,'0',0.123,-1,Number.MAX_SAFE_INTEGER+1,Infinity].map(totalTokens=>({totalTokens}))]) {
    const data=days();
    Object.assign(data[6],replacement);
    assert.deepEqual(adaptRecentDays(data,context),[]);
  }
  for (const bad of [days().reverse(),days('2026-12-31'),days('2027-01-02'),null,{},Array(15)])
    assert.deepEqual(adaptRecentDays(bad,context),[]);
});
test('Require explicit matching frame, usage and all fifteen daily credit editions',()=>{
  for (const edition of ['global','cn']) {
    const foreign=edition==='cn'?'global':'cn';
    const agent={provider:'qoder',qoderEdition:edition,creditUsage:{...calendar,complete:true,edition}};
    const ctx=read(agent);
    assert.deepEqual(ctx,{provider:'qoder',...calendar,edition});
    assert.equal(read({...agent,qoderEdition:undefined}),null);
    assert.equal(read({...agent,qoderEdition:foreign}),null);
    assert.equal(read({...agent,creditUsage:{...agent.creditUsage,complete:false}}),null);
    const credits=days().map(({date,totalTokens})=>({date,edition,totalCredits:totalTokens}));
    assert.deepEqual(adaptRecentDays(credits,ctx),credits);
    for (let i=0;i<15;i++) {
      for (const bad of [{edition:foreign},{edition:undefined},{totalTokens:null},{totalCredits:-1},{totalCredits:'0'}]){
        const mixed=credits.slice();
        mixed[i]={...mixed[i],...bad};
        assert.deepEqual(adaptRecentDays(mixed,ctx),[]);
      }
    }
  }
});
test('Preserve zero, unknown, tiny decimal and sums exceeding safe token range',()=>{
  assert.equal(recentAmount([null,null]),'未知');
  assert.equal(recentAmount([null,0]),'0');
  assert.equal(recentAmount([0.1,0.2,null]),'0.3');
  assert.equal(recentAmount([1.125,0.0000001]),'1.1250001');
  assert.equal(recentAmount([Number.MAX_SAFE_INTEGER,2]),'9,007,199,254,740,993');
});
test('Do not reuse a complete credit scan from yesterday after a Host calendar rollover',()=>{
  const frame={protocolVersion:1,generatedAt:new Date(now).toISOString(),quotas:[],agents:[
    {provider:'codex',consumption:{state:'fresh'},statistics:calendar},
    {provider:'qoder',qoderEdition:'cn',consumption:{state:'fresh'},
      creditUsage:{edition:'cn',complete:true,...calendar,localDate:'2026-12-31'}}
  ]};
  assert.equal(adapt(frame,{},now).agents.qoder.recentContext,null);
  frame.agents[1].creditUsage.localDate=calendar.localDate;
  assert.equal(adapt(frame,{},now).agents.qoder.recentContext.edition,'cn');
});
