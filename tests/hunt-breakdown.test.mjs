import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
import {hunt} from '../lib/hunt.mjs';
const {killPrice,reviewTotals}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({killPrice,reviewTotals})');
const shot='You inflicted 50 points of damage',oil='You received [Animal Oil] x (2) Value: 0.02 PED',hide='You received [Hide] x (1) Value: 0.01 PED';
const shrapnel='You received [Shrapnel] x (8000) Value: 0.8 PED';
const broken='Your enhancer T4 Weapon Damage Enhancer IV broke. You received 0.800 PED Shrapnel.';
function play(...lines){
 const h=hunt();
 lines.forEach((s,i)=>h.observe('2026-01-01 10:00:0'+Math.floor(i/4)+' [System] [] '+s));
 h.finish();return h.read()
}
test('either refund order stays out of the encounter and loot ledgers',()=>{
 for(const pair of [[broken,shrapnel],[shrapnel,broken]]){
  assert.equal(play(shot,...pair).kills.length,0);
  const d=play(shot,...pair,shot,oil,hide,shot,'No loot.');
  assert.equal(d.refunds.length,1);assert.equal(d.loot,300);
  assert.deepEqual(d.kills.map(k=>[k.hits,k.damage,k.loot,k.drops.length]),[[2,100,300,2],[1,50,0,0]])
 }
});
test('a genuine 80 PEC drop followed by a quick second kill retains its place',()=>{
 const d=play(shot,shrapnel,shot,oil,hide);
 assert.deepEqual(d.kills.map(k=>k.loot),[8000,300]);
 assert.equal(play(shot,shrapnel,shot,broken,oil).kills[0].hits,2)
});
test('cost per encounter requires supported single loadout',()=>{
 const r={kits:[{weapon:'Laser',pec:12.5}],intervals:[]};
 const k={hits:4};
 assert.equal(killPrice(k,r),.5);
 for(const kits of [[],[...r.kits,...r.kits],[{weapon:'Arsonistic',pec:15}],[{pec:7,manualWeapon:true}]])assert.equal(killPrice(k,{...r,kits}),null)
});
test('costs include only selected lines with refund credited once',()=>{
 const v=reviewTotals(10,2,1,[{include:true,qty:2,unit:.8,markup:150,refund:1.6},{include:true,qty:4,unit:.1,markup:120,refund:0},{include:false,qty:3,unit:1,markup:100,refund:0}]);
 assert.equal(v.total,14.28)
});

import {journal} from '../lib/hunt.mjs';
import {mkdtempSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
test('encounters, boss labels and reviewed costs persist through repricing',t=>{
 const db=journal(join(mkdtempSync(join(tmpdir(),'atlas-kills-')),'hunts.sqlite'));t.after(()=>db.close());
 const d=play(shot,oil,hide,shot,oil);
 const additional={base:2,repair:1,other:0,lines:[],total:3};
 db.save(d,{start:d.start,spendPED:3,additional,rotation:{kits:[],intervals:[],tags:{1:'FFA boss'}}});
 db.reprice(d.start,{'item:Hide':110});
 const row=JSON.parse(db.detail(d.start));
 assert.equal(row.rotation.tags[1],'FFA boss');assert.deepEqual(row.kills,d.kills);assert.deepEqual(row.additional,additional);assert.equal(row.spendPED,3);
});

test('three independent direct attacks in the same second produce an uncorrected hit estimate',()=>{
 const d=play(shot,shot,shot,oil);
 const rotation={kits:[{weapon:"Void's Edge, Unique",pec:85.01}],intervals:[]};
 const {rotationTotals}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({rotationTotals})');
 assert.equal(d.kills.length,1);assert.equal(d.kills[0].hits,3);
 assert.equal(d.kills[0].damage,150);
 assert.equal(killPrice(d.kills[0],rotation),2.5503);
 assert.equal(rotationTotals({...rotation,pills:[],extra:0},0,d.hits).total,2.5503)
});

test('Single direct spend counts logged outgoing attempts once, keeps damage and other pricing independent',()=>{
 const {rotationTotals}=runInNewContext(readFileSync('tools/rotation.js','utf8')+';({rotationTotals})');
 const r={kits:[{weapon:'Rifle',pec:10,count:null}],intervals:[],pills:[],extra:0};
 const d=play('The target Evaded your attack','You Dodged the attack',shot,oil,
  'Your attack was deflected','You evaded the attack','You missed','The target Dodged your attack',
  'Critical hit - Additional damage! You inflicted 90 points of damage','Damage deflected!',oil);
 assert.equal(d.weaponUses,6);assert.equal(d.hits,2);assert.equal(d.damage,140);
 assert.deepEqual(d.kills.map(k=>[k.hits,k.uses,killPrice(k,r)]),[[1,2,.2],[1,4,.4]]);
 assert.equal(rotationTotals(r,0,d.weaponUses).total,.6);
 r.kits[0].count=3;assert.equal(rotationTotals(r,0,d.weaponUses).total,.3);
 r.kits[0].count=null;r.timed=true;assert.equal(rotationTotals(r,0,d.weaponUses).total,0);
 const h=hunt();const avoid='2026-01-01 10:00:00 [System] [] The target Evaded your attack';
 h.observe(avoid);h.pause();h.observe(avoid);
 const resumed=hunt();resumed.restore(JSON.parse(JSON.stringify(h.read())));resumed.resume();resumed.observe(avoid);
 assert.equal(resumed.read().weaponUses,2);assert.equal(resumed.read().hits,0)
})
