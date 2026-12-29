import {test} from 'node:test';
import assert from 'node:assert/strict';
import {hunt,journal} from '../lib/hunt.mjs';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
const totals=runInNewContext(readFileSync('tools/rotation.js','utf8')+';rotationTotals');
test('Arson impact, overlapping ticks and rifle shots never change billed uses',()=>{
 const s=hunt(),r={kits:[{rate:60,pec:20,reload:0,count:3},{rate:3,pec:240.5,reload:0,count:1,dot:true}],intervals:[],pills:[],extra:0};
 for(const n of [180,75,20,20,75,20,75,20]){
  s.observe('2026-01-01 10:00:00 [System] [] You inflicted '+n+' points of damage.');
  assert.equal(totals(r,10000).total,3.005)
 }
 assert.equal(s.read().hits,8);assert.equal(s.read().damage,485);
 r.kits[1].count=2;assert.equal(totals(r,10000).total,5.41)
});
test('timed bonuses apply only inside each weapon interval and pill cost applies once',()=>{
 const r={kits:[{rate:60,pec:10,reload:10,count:null},{rate:120,pec:5,reload:0,count:null}],intervals:[{index:0,start:0,end:20000},{index:1,start:30000,end:null}],pills:[{start:10000,end:40000,reload:20,cost:1}],extra:2};
 const t=totals(r,50000);assert.equal(t.rows[0].uses,24);assert.equal(t.rows[1].uses,44);assert.equal(t.total,7.6);
 r.kits[1].count=40;assert.equal(totals(r,50000).total,7.4)
});

test('pet bonuses separate direct damage, criticals, defensive passives and timed reload',()=>{
 const {petEffect,expectedHit}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({petEffect,expectedHit})');
 const jelly=petEffect('Epic Jellyworm',{name:'Damage Done Increased',value:4});
 assert.match(jelly.description,/15% incoming.*5% max HP every 5s/);
 assert.equal(expectedHit(100,100,0,0,0,jelly).avg,78);
 const tez=petEffect('Tezlapod',{name:'Critical Damage Added',value:13});
 assert.equal(expectedHit(100,100,0,0,0,tez).avg,75);
 assert.equal(expectedHit(100,100,0,10,0,tez).avg,86.3);
 assert.equal(petEffect('Fido',{name:'Critical Damage Taken Decreased',value:2}).critical,0);
 const r={kits:[{rate:60,pec:10,reload:0,count:null}],intervals:[{index:0,start:0,end:10000,petReload:10},{index:0,start:10000,end:20000}],pills:[],extra:0};
 assert.equal(totals(r,20000).rows[0].uses,21)
});


import {appearance} from '../lib/style.mjs';
test('Live pill and food intervals overlap, expire and renew independently',()=>{
 const {projected,activateBuff,modifiers}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({projected,activateBuff,modifiers})');
 const item={name:'Test',seconds:10,effects:[{name:'Reload Speed Increased',value:'10 %'}]};
 const k={maxBase:100,hitRate:92.5,rate:60,pec:10,...modifiers([item])};
 const r={kits:[k],extra:0,pills:[],intervals:[{index:0,start:0,end:30000}]};
 activateBuff(r,'pill',item,0);activateBuff(r,'food',item,5000);
 const estimate=t=>projected(k,r.pills,t,{damage:0,critical:0});
 assert.equal(estimate(5000).reload,30);assert.equal(estimate(10000).reload,20);
 activateBuff(r,'food',item,10000);
 assert.equal(estimate(10000).reload,20);assert.equal(estimate(20000).reload,10);
 assert.equal(totals(r,30000).rows[0].uses,36);
 assert.deepEqual(appearance({hidden:['Banner:DPP','Banner:Unknown']}).hidden,['Banner:DPP'])
});
test('Editing saved markup preserves receipts, equipment and TT spend',()=>{
 const db=journal(':memory:');
 try{
  db.save({start:1,end:2,items:{'item:Test':{value:10000}},loot:10000},{start:1,spendPED:2,rotation:{kits:[1]}});
  db.reprice(1,{'item:Test':150});const d=JSON.parse(db.detail(1));
  assert.equal(d.adjusted,15000);assert.equal(d.loot,10000);assert.equal(d.spendPED,2);assert.deepEqual(d.rotation.kits,[1]);
  assert.throws(()=>db.reprice(1,{'item:Test':-3}));assert.equal(JSON.parse(db.detail(1)).adjusted,15000)
 }finally{db.close()}
});

test('Single direct budget counts hits once, no automatic ticks for mixed weapons or Arson',()=>{
 const r={kits:[{weapon:'Rifle',pec:20,count:null}],extra:0,pills:[],intervals:[]};
 assert.equal(totals(r,0,10).total,2);
 r.kits.push({weapon:'Tagger',pec:10});assert.equal(totals(r,0,10).total,0);
 r.kits.pop();r.kits[0].weapon='Arsonistic Chip';assert.equal(totals(r,0,10).total,0)
});
test('Skill totals and adjacent damage enhancer refunds are separate from receipts, either order',()=>{
 const h=hunt(),log=(t,m)=>h.observe('2026-01-01 10:00:'+t+' [System] [] '+m);
 const loot='You received Shrapnel x (8000) Value: 0.8000 PED',br='Your Weapon Damage Enhancer II has broken.';
 log('00',loot);log('05',br);log('06',loot);log('10',loot);log('11',br);
 log('12','You have gained 0.1234 experience in your Rifle skill.');
 log('13','You have gained experience in your Rifle skill.');
 log('14','You have gained 0.1 Rifle.');
 const d=h.read();assert.equal(d.refunds.length,2);assert.equal(d.loot,8000);assert.equal(d.items['item:Shrapnel'].qty,8000);
 assert.equal(d.recent.length,1);assert.deepEqual(d.skills['skill:Rifle'],{name:'Rifle',gains:3,amount:.2234,unknown:1});
 h.finish();h.win({time:Date.now()});assert.equal(d.wins.length,0);
 h.reset();assert.equal(h.read().refunds.length,0)
});

test('Item and action ceilings apply before overall caps. Base critical chance is separate.',()=>{
 const {projected}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({projected})');
 const k={reload:25,critChance:8,critBonus:96,steal:12,hitRate:92.5,maxBase:100,rate:60};
 const pills=[{start:500,end:1500,reload:30,critChance:9,critBonus:75,steal:17}];
 const live=projected(k,pills,501,{critical:13});
 assert.equal(live.reload,30);assert.equal(live.critChance,11);assert.equal(live.critBonus,160);assert.equal(live.applied.steal,20);
 assert.equal(live.rate,78);
 const expired=projected(k,pills,1500,{critical:13});
 assert.equal(expired.critChance,7);assert.equal(expired.critBonus,100);assert.equal(expired.reload,15);
 assert.equal(projected({...k,critBonus:0},[],0,{critical:13}).critBonus,13);
 assert.equal(projected({...k,reload:0},pills,600,{}).reload,20)
});
test('Capped reload is integrated over the actual overlapping timer windows',()=>{
 const r={kits:[{rate:60,pec:10,reload:18}],extra:0,pills:[{start:10000,end:40000,reload:20,cost:0},{start:20000,end:30000,reload:20,cost:0}],intervals:[{index:0,start:0,end:60000}]};
 assert.equal(totals(r,60000).rows[0].expected,73.5)
});
test('Armor uses the highest unlocked tier of each effect, without summing lower tiers',()=>{
 const {armorTier,modifiers}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({armorTier,modifiers})');
 const set={effects:[{name:'7 pieces · Critical Damage Added',value:'20 %'},{name:'5 pieces · Critical Damage Added',value:'12 %'},{name:'5 pieces · Critical Chance Added',value:'0.5 %'}]};
 assert.equal(modifiers([armorTier(set,7)]).critBonus,20);assert.equal(modifiers([armorTier(set,6)]).critBonus,12);
 assert.equal(modifiers([armorTier(set,7)]).critChance,.5);assert.equal(armorTier(set,4).effects.length,0)
});

test('Last Drop keeps a full burst, separates hits, and excludes refunds',()=>{
 const s=hunt(),line=(sec,msg)=>s.observe('2026-01-01 10:00:0'+sec+' [System] [] '+msg);
 const hit='You inflicted 10 points of damage.';
 for(let i=0;i<30;i++)line(0,'You received Item '+i+' x (2) Value: 0.0200 PED');
 assert.equal(s.read().lastDrop.drops.length,30);
 assert.equal(s.read().lastDrop.loot,6000);
 line(1,hit);
 line(1,'You received Animal Oil x (4) Value: 0.4000 PED');
 line(1,'You received Shrapnel x (8000) Value: 0.8000 PED');
 line(1,'Your damage enhancer broke. You received 0.8000 PED');
 line(2,'You received Hide x (5) Value: 0.0500 PED');
 assert.deepEqual(s.read().lastDrop.drops.map(x=>x.name),['Animal Oil','Hide']);
 assert.equal(s.read().lastDrop.loot,4500);
 line(2,hit);line(2,'You received Wool Value: 0.1000 PED');
 assert.equal(s.read().lastDrop.loot,1000);
 line(6,'You received Tail Value: 2 PED');
 assert.equal(s.read().lastDrop.loot,20000);
 s.reset();assert.equal(s.read().lastDrop,null)
});

test('Saved markup preserves percent, TT plus per unit and per stack',t=>{
 const db=journal(':memory:',{});t.after(()=>db.close());
 const s=hunt();
 s.observe('2026-01-01 10:00:00 [System] [] You received Oil x (4) Value: 2 PED');
 s.finish();const state=s.read(),id=state.start;
 db.save(state,{start:id,spendPED:1,rates:{'item:Oil':110}});
 assert.equal(JSON.parse(db.detail(id)).adjusted,22000);
 for(const [mode,total] of [['each',30000],['stack',22500]]){
  const rates={'item:Oil':{mode,ped:0.25}};
  db.reprice(id,rates);const saved=JSON.parse(db.detail(id));
  assert.deepEqual(saved.rates,rates);assert.equal(saved.adjusted,total)
 }
 assert.throws(()=>db.reprice(id,{'item:Oil':{mode:'each',ped:-1}}))
})
test('Void paid attempts include avoidance, mixed mode never infers swings or casts from ticks',()=>{
 const s=hunt(),r={kits:[{weapon:"Void's Edge, Unique",pec:85.01,count:null}],intervals:[],pills:[],extra:0};
 for(const msg of ['You inflicted 100 points of damage.','The target Evaded your attack','You missed'])s.observe('2026-01-01 10:00:00 [System] [] '+msg);
 assert.equal(s.read().weaponUses,3);assert.equal(totals(r,0,3).total,2.5503);
 r.mixedDamage=true;
 for(let i=0;i<20;i++)s.observe('2026-01-01 10:00:00 [System] [] You inflicted 100 points of damage.');
 assert.equal(s.read().damage,2100);assert.equal(totals(r,0,s.read().weaponUses).rows[0].uses,0);
 r.mixedDamage=false;r.kits.push({weapon:'Arsonistic Chip 1 (L)',count:1,pec:24.399});
 r.kits[0].count=3;r.intervals.push({index:0,start:0,end:null});
 assert.equal(totals(r,60000,s.read().weaponUses).total,2.79429);
 r.kits[0].count=2;assert.equal(totals(r,60000,400).total,1.94419)
});
