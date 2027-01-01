import test from 'node:test';
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {hunt} from '../lib/hunt.mjs';
import {Segments} from '../lib/segments.mjs';
import {namedEnhancerBreak} from '../lib/enhancers.mjs';
const require=createRequire(import.meta.url);
const {SlotBook}=require('../lib/slots.cjs');
const item='A&P Series Mayhem BP-110, Improved',variant='A&P Series Mayhem BP-110, Modified',initial=[17,20,11,26,22,16,11],expected=[13,19,9,25,22,16,11];
const rom=['','I','II','III','IV','V','VI','VII','VIII','IX','X'];
const zero=Date.UTC(2026,0,1,1);
function fixture({duplicate=false,other=false}={}){
 const b=new SlotBook(),slot=b.save({weapon:item,name:'QA synthetic',pec:17,damage:12,maxBase:20.4,enhancers:7,critChance:2,rate:30});
 const rows=()=>initial.map((qty,i)=>({tier:i+1,type:'Damage',qty,start:qty,price:0.8}));
 const kit={part:'Weapon',name:item,slot,rows:rows(),unlocked:7};
 const equipment=[kit];
 if(duplicate){const id=b.save({weapon:item,name:'Duplicate QA',pec:17,damage:12,maxBase:20.4,enhancers:7});equipment.push({...kit,slot:id,rows:rows()})}
 if(other){const id=b.save({weapon:variant,name:'Wrong item QA',pec:17,damage:12,maxBase:20.4,enhancers:7});equipment.push({...kit,name:variant,slot:id,rows:rows()})}
 b.s.stock={revision:0,threshold:2,beep:false,alerts:0,equipment};
 b.start(slot);
 const h=hunt(),ledger=new Segments(h,{state:{generation:1}},()=>zero+60000);
 ledger.begin(b.s);
 let offset=0;
 function breaks(tier,total,{name=item,enhancer='Weapon Damage Enhancer '+rom[tier],second=offset+1,repeat=false,rotated=false}={}){
  const line='2026-01-01 01:00:'+String(second).padStart(2,'0')+' [System] [] Your enhancer '+enhancer+' on your '+name+' broke. You have '+total+' enhancers remaining on the item. You received 0.8 PED Shrapnel.';
  const meta={generation:rotated?2:1,offset:++offset};
  ledger.capture(line,meta);if(repeat)ledger.capture(line,meta);ledger.parse();return h.read().refunds.at(-1);
 }
 return {h,ledger,breaks,qty:(i=0)=>ledger.stock().equipment[i].rows.map(r=>r.qty)};
}
test('exact canonical existing grammar applies all eight game counts without guessing',()=>{
 const f=fixture({other:true});let left=123;
 for(const t of [1,1,1,1,2,3,3,4])assert.equal(f.breaks(t,--left,{repeat:true}).pending,null);
 assert.deepEqual(f.qty(),expected);assert.deepEqual(f.qty(1),initial);
 assert.equal(f.h.read().refunds.length,8);assert.equal(f.ledger.stock().alerts,0);
});
test('bracketed weapon and enhancer display names normalize exactly, eight pending become eight applied in a fresh replay',()=>{
 const f=fixture({other:true});let left=123;
 for(const [i,t] of [1,1,1,1,2,3,3,4].entries()){
  const name=i%2?'[A & P Series Mayhem BP - 110,Improved]':'"A&P Series Mayhem BP-110, Improved"';
  const enhancer=i%2?'[Weapon Damage Enhancer '+rom[t]+']':'Weapon Damage Enhancer '+rom[t];
  assert.equal(f.breaks(t,--left,{name,enhancer,repeat:true}).pending,null);
 }
 assert.deepEqual(f.qty(),expected);assert.deepEqual(f.qty(1),initial);
 assert.equal(f.h.read().refunds.length,8);assert.equal(f.ledger.stock().alerts,0);
});
test('wrong variant and duplicate loadouts still require confirmation and cannot decrement a different item',()=>{
 const w=fixture(),x=w.breaks(1,122,{name:'[A&P Series Mayhem BP-110, Modified]' });assert.equal(x.pending,'No matching stack');assert.deepEqual(w.qty(),initial);
 const f=fixture({duplicate:true}),y=f.breaks(1,122,{name:'[A&P Series Mayhem BP-110, Improved]'});assert.equal(y.pending,'Confirm identical weapon in its loadout');assert.deepEqual(f.qty(),initial);assert.deepEqual(f.qty(1),initial);
});
test('rotation and genuinely conflicting remaining count remain visible rather than guessing',()=>{
 const r=fixture(),v=r.breaks(1,122,{rotated:true});assert.equal(v.pending,'Confirm source');assert.deepEqual(r.qty(),initial);
 const f=fixture(),x=f.breaks(1,121);assert.equal(x.pending,null);assert.equal(x.checkStock,true);assert.equal(x.expected,122);assert.equal(x.remaining,121);assert.deepEqual(f.qty(),[16,20,11,26,22,16,11]);
});
test('prefix-T game syntax applies exact tiers to 115 remaining with the refund on each line',()=>{
 const f=fixture({other:true});let left=123;
 for(const [i,t] of [2,3,3,1,1,1,1,4].entries()){
  const x=f.breaks(t,--left,{enhancer:'T'+t+' Weapon Damage Enhancer',second:10+i,repeat:true});
  assert.equal(x.pending,null);assert.equal(x.tier,t);assert.equal(x.after,f.qty()[t-1]);assert.equal(x.remaining,left);assert.equal(x.value,8000);assert.equal(x.item,item);
 }
 assert.deepEqual(f.qty(),expected);assert.deepEqual(f.qty(1),initial);
 assert.equal(f.h.read().refunds.length,8);assert.equal(f.h.read().refunds.reduce((sum,r)=>sum+r.value,0),64000);assert.equal(f.h.read().loot,0);assert.equal(f.ledger.stock().alerts,0);
});
test('prefix-T10 and legacy Roman X parse identically, invalid T0/T11 rejected, duplicate weapon remains pending',()=>{
 for(let n=1;n<=10;n++){const msg=x=>'Your enhancer '+x+' on your '+item+' broke.';assert.deepEqual(namedEnhancerBreak(msg('T'+n+' Weapon Damage Enhancer')),namedEnhancerBreak(msg('Weapon Damage Enhancer '+rom[n])));assert.equal(namedEnhancerBreak(msg('T'+n+' Weapon Damage Enhancer')).tier,n)}
 const f=fixture({duplicate:true});
 assert.equal(f.breaks(2,122,{enhancer:'T2 Weapon Damage Enhancer'}).pending,'Confirm identical weapon in its loadout');
 assert.deepEqual(f.qty(),initial);assert.deepEqual(f.qty(1),initial);
 const x=fixture();assert.equal(x.breaks(1,122,{enhancer:'T11 Weapon Damage Enhancer'}).pending,'Confirm source');
 assert.deepEqual(x.qty(),initial);
});
test('observed prefix-T refund with a separate identical Shrapnel receipt is credited once in either order; actual loot retained',()=>{
 const line=(sec,msg)=>'2026-01-01 01:00:'+sec+' [System] [] '+msg;
 const actual='Your enhancer T2 Weapon Damage Enhancer on your A&P Series Mayhem BP-110, Improved broke. You have 122 enhancers remaining on the item. You received 0.8 PED Shrapnel.';
 const receipt='You received Shrapnel x (8000) Value: 0.8000 PED';
 for(const pair of [[actual,receipt],[receipt,actual]]){
  const h=hunt();h.observe(line('01',receipt));for(const e of pair)h.observe(line('05',e));h.finish();
  assert.equal(h.read().refunds.length,1);assert.equal(h.read().refunds[0].value,8000);assert.equal(h.read().loot,8000);
 }
});
