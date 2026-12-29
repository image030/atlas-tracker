import {Segments} from '../lib/segments.mjs'
import {Collector} from '../lib/collector.mjs'
import {hunt,journal} from '../lib/hunt.mjs'
import * as fs from 'node:fs'
import {resolve} from 'node:path'
import assert from 'node:assert/strict'
const dir=fs.mkdtempSync(resolve('fixture-')),path=dir+'/sample.log',db=dir+'/journal.sqlite'
fs.writeFileSync(path,'')
import {catalog} from '../lib/state.mjs'
const g=JSON.parse(fs.readFileSync('tools/gear.json'))
const ar=g.weapons.find(x=>/arsonistic/i.test(x.name)&&x.pec>0)
const profiles=[['Alpha',"Synthetic A",85.01],['Bravo','Synthetic B',44.811],['Arson',ar.name,ar.pec]].map(([name,weapon,pec])=>({name,kits:[{weapon,pec}]}))
const seed=catalog(dir).begin(profiles,profiles[0])
let ledger,h,collector,t=2.3
const time=s=>Date.UTC(2026,0,1,1,0,0)+s*1000
async function init(snapshot){
 h=hunt()
 collector=new Collector({collectorState:()=>null,saveCollectorState(){},collect(){},observeSystem:(...a)=>ledger.capture(...a)},{automatic:false})
 await collector.configure({path,liveOnly:true})
 if(snapshot)h.restore(snapshot)
 ledger=new Segments(h,collector,()=>time(t));ledger.begin(snapshot?.slotState||seed)
}
await init()
const line=(n,msg='You inflicted 100 points of damage.')=>'2026-01-01 01:00:'+String(n).padStart(2,'0')+' [System] [] '+msg+'\r\n'
const write=(...a)=>fs.appendFileSync(path,line(...a)),go=id=>ledger.act({op:'activate',id})
const view=()=>ledger.view(),cost=(ped,pending=0)=>{assert.equal(view().pending.length,pending);assert.equal(view().totals.knownWeaponPED,ped);assert.equal(view().totals.weaponPED,pending?null:ped)}
const review=(index,kind='paid')=>ledger.act({op:'resolve',ref:view().pending[0].ref,index,kind})
write(1);const original=h.observe;let parsed
h.observe=x=>{parsed=ledger.book.s.active.name;original(x)}
await go(2);assert.equal(parsed,'Bravo');cost(.8501)
write(3);await ledger.poll();cost(1.29821)
console.log('PASS Alpha parsed under Bravo, then Bravo',view().totals.rows.map(x=>x.ped))
for(const msg of ['You missed.','Target evaded your attack.','Your attack was dodged.','The target deflected your attack.','You evaded the attack.','You dodged the attack.','You deflected the attack.','Damage deflected.','You took 7 points of damage.'])write(4,msg)
t=5.1;await go(1);cost(3.09065);assert.equal(h.read().weaponUses,6);assert.equal(view().totals.damage,200)
console.log('PASS four paid avoids and misses, incoming excluded')
const a=view().active
await ledger.act({op:'save',id:1,values:{...a,armor:'QA armor',plate:'QA plate'}})
write(6);t=7.6;await go(1);write(8);await ledger.poll();cost(4.79085)
const part=line(9);fs.appendFileSync(path,part.slice(0,30));t=10.4;await go(2);fs.appendFileSync(path,part.slice(30))
write(10);write(10);await ledger.poll();cost(4.79085,3);assert.deepEqual(view().pending.map(e=>e.reason),['split','boundary','boundary'])
await review(3);await review(3);await review(4);cost(6.93916)
console.log('PASS armor, split line and two switch-second events pending then reviewed')
t=11.2;await ledger.lifecycle('pause');let j=journal(db);j.checkpoint(h.read(),{});j.close()
write(12);await collector.stop();j=journal(db);await init(j.paused().state)
t=13.2;await ledger.lifecycle('resume');cost(6.93916)
fs.renameSync(path,path+'.old');fs.writeFileSync(path,line(14))
t=15.1;await go(3);cost(6.93916,1);assert.equal(view().pending[0].reason,'rotation')
await review(4);await ledger.act({op:'acknowledge'})
t=16;await ledger.act({op:'cast'});cost(7.63126)
write(17);t=18.1;await go(1);write(19);await ledger.poll();cost(7.63126,2)
await review(5,'tick');await review(6);cost(8.48136)
const expected=structuredClone(view().totals)
await ledger.lifecycle('finish');j.save(h.read(),{start:h.read().start,spendPED:expected.weaponPED});j.close()
j=journal(db);let saved=JSON.parse(j.detail(h.read().start));j.close()
assert.deepEqual(saved.slotState.hunts[0].segments,ledger.book.s.hunts[0].segments)
assert.deepEqual(ledger.book.totals(saved.slotState.hunts[0]),expected)
assert.equal(expected.weaponPED,8.48136)
await collector.stop()
t=5.1;await init();write(1);write(2);write(3);await go(3);await ledger.act({op:'cast'});cost(2.79429)
for(let i=0;i<10;i++)write(6+i)
await ledger.poll();cost(2.79429,10)
for(let i=0;i<10;i++)await review(1,'tick')
cost(2.79429);assert.equal(view().totals.rows[1].uses,1);assert.equal(h.read().damage,1300)
console.log("PASS slot Arson 3 paid Alpha + 1 cast + 10 reviewed ticks 2.79429 PED, 1300 damage")
console.log('PASS pause/reopen, rotation review, one Arson cast, tick, manual attack, saved segments',saved.spendPED,expected.rows.map(x=>x.uses))

