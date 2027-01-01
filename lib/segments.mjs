import {createRequire} from 'node:module'
import {stat} from 'node:fs/promises'
import {enhancerItemKey} from './enhancers.mjs'
const require=createRequire(import.meta.url),{SlotBook}=require('./slots.cjs'),g=require('../tools/gear.json')

function project(e,w,exact={},baseCrit=2){
 const n=k=>e.rows.filter(x=>x.type===k&&x.qty>0).length
 const round=x=>+x.toFixed(7),a=n('Accuracy'),r=n('Range'),s=n('Skill Modification'),c=n('Economy'),d=n('Damage')
 if(e.part==='Weapon'){
  const bare=w?.pec>0?w.pec*(1+d*.1):null
  return {crit:exact.crit??round(baseCrit+.2*a),accuracySlots:a,range:w?.range?round(w.range*(1+.05*r)):null,rangePercent:5*r,skill:.5*s,
   economySlots:c,economy:c&&bare&&!d&&exact.pec==null?[round(bare*(1-.011*c)),round(bare*(1-.01*c))]:null}
 }
 const piece=g.pieces[e.part==='Thighs'?'legs':e.part.toLowerCase()]?.find(x=>x.name===e.name)
 const defense=Object.fromEntries(Object.entries(piece?.defense||{}).map(([k,v])=>[k,round(v*(1+.05*n('Defense')))]))
 if(exact.channel&&exact.protection!=null)defense[exact.channel]=exact.protection
 return {defense,durability:exact.durability??(piece?.durability?round(piece.durability*(1+.1*n('Durability'))):null),protectionPercent:5*n('Defense'),durabilityPercent:10*n('Durability')}
}
export class Segments {
 constructor(session,collector,now=Date.now){
  this.session=session;this.collector=collector;this.now=now;this.tail=Promise.resolve();this.buffer=[]
 }
 begin(snapshot){
  this.cached=null;this.buffer=[];this.book=snapshot?new SlotBook(snapshot):null
  if(!this.book)return
  const h=this.book.run
  if(h&&!snapshot.restoredStock){for(const e of this.stock().equipment)for(const r of e.rows)r.start=r.qty;this.book.s.restoredStock=true;for(const e of this.stock().equipment)if(e.part==='Weapon')this.reprice(e.name,this.session.read().start);else this.armorSnapshot(e,this.session.read().start)}
  if(!h&&this.session.read().end){this.sync();return}
  h.seen??={};h.generation=this.collector.state?.generation
  if(h.segments.at(-1).slot.dot)h.mixed=true
  this.sync()
 }

 stock(){
  return this.book.s.stock??={revision:0,threshold:2,beep:false,alerts:0,equipment:[]}
 }
 signature(rows){return rows.filter(r=>r.qty>0).map(r=>r.tier+' '+r.type).sort().join(' / ')}
 reprice(name,at){
  const b=this.book,h=b.run,z=this.stock()
  if(!h)return
  for(const v of Object.values(b.s.slots)){
   if(v.weapon!==name)continue
   const kit=z.equipment.find(e=>e.part==='Weapon'&&e.name===name&&(e.slot==null||e.slot===v.id))
   if(!kit)continue
   const w=g.weapons.find(x=>x.name===name),count=kit.rows.filter(r=>r.type==='Damage'&&r.qty>0).length
   const base=v.tierBase||{pec:v.pec,maxBase:v.maxBase,enhancers:+v.enhancers||0,critChance:v.critChance??2,eff:v.eff}
   const signature=this.signature(kit.rows)
   const active=t=>kit.rows.some(r=>r.qty>0&&r.type===t)
   const exact=kit.signature===signature&&kit.fingerprint===(v.fingerprint||'')?kit.readings||{}:{}
   const delta=count-base.enhancers
   let pec=base.pec,maxBase=base.maxBase
   const supported=w?.pec>0&&base.pec>=w.pec*(1+base.enhancers/10)-.00001&&!v.manualWeapon&&!v.dot&&!v.missingFocus
   if(delta&&supported){
    const boost=Math.min(g.amps?.find(x=>x.name===v.amp)?.damage||0,w.damage/2)
    const original=w.damage*(1+base.enhancers/10)+boost
    pec=+(base.pec+w.pec*delta/10).toFixed(7)
    maxBase=(w.damage*(1+count/10)+boost)*(original?(base.maxBase||original)/original:1)
   }
   const notes=[]
   if(delta&&!supported)notes.push('Damage')
   const projection=project(kit,w,exact,base.critChance)
   if(active('Economy')&&exact.pec==null)notes.push('Economy')
   if(active('Range'))notes.push('Range')
   if(active('Skill Modification'))notes.push('Skill')
   const effect={signature,notes,exact,projection}
   if(JSON.stringify(v.tierEffect)===JSON.stringify(effect))continue
   const item={...v,tierBase:base,tierEffect:effect,enhancers:supported?count:base.enhancers,
    pec:exact.pec??pec,maxBase,critChance:projection.crit,
    eff:exact.eff??(delta||active('Economy')?null:base.eff)}
   b.save(item,v.id)
   if(b.s.active.id===v.id&&b.s.active.revision===v.revision)b.activate(v.id,at)
  }
 }
 armorSnapshot(e,at){
  const h=this.book.run;if(!h)return
  e.projection=project(e,null,e.readings);(h.armorReadings??=[]).push({projection:structuredClone(e.projection),at,seq:h.seq,part:e.part,item:e.name,signature:e.signature,readings:structuredClone(e.readings||{})})
 }
 consume(x,entry,manual){
  const z=this.stock(),b=this.book
  let list=z.equipment.flatMap(e=>e.rows.map(r=>({e,r}))).filter(({e,r})=>manual?e.part===manual.part&&e.name===manual.name&&r.tier===manual.tier:
   x.tier===r.tier&&x.kind===r.type&&(!x.family||(x.family==='Weapon')===(e.part==='Weapon'))&&(!x.item||enhancerItemKey(x.item)===enhancerItemKey(e.name)))
  if(!manual&&(!x.tier||entry.rotated||entry.split)){x.pending='Confirm source';return}
  if(manual)list=list.filter(({e})=>e.slot==null||e.slot===b.s.active.id).filter(({e,r})=>(!x.item||enhancerItemKey(x.item)===enhancerItemKey(e.name))&&(!x.tier||r.tier===x.tier)&&(!x.family||(r.type===x.kind&&(x.family==='Weapon')===(e.part==='Weapon'))))
  if(!manual&&x.family==='Weapon'){
   if(Object.values(b.s.slots).filter(v=>enhancerItemKey(v.weapon)===enhancerItemKey(x.item)).length>1){x.pending='Confirm identical weapon in its loadout';return}
  }
  if(list.length!==1){x.pending=list.length?'Choose equipment':'No matching stack';return}
  const {e,r}=list[0]
  const observed=!manual&&Number.isSafeInteger(x.remaining)&&x.remaining>=0&&x.remaining<=10*99999
  if(!r.qty){x.pending='Check quantity';return}
  const before=r.qty
  // The receipt names one broken tier but reports the total on this equipment.
  r.qty=before-1
  const expected=e.rows.reduce((total,row)=>total+row.qty,0)
  if(observed&&expected!==x.remaining){x.reconciledFrom=before;x.expected=expected;x.checkStock=true;x.loadout=e.slot;r.warning={expected:x.expected,reported:x.remaining};z.alerts++}
  z.revision++
  Object.assign(x,{pending:null,loadout:e.slot,part:e.part,item:e.name,tier:r.tier,kind:r.type,unit:r.price,after:r.qty,confirmed:!!manual})
  if(before>z.threshold&&r.qty<=z.threshold){z.alerts++;x.low=true}
  if(!r.qty||!before){const values=e.readings||{};if(r.type==='Accuracy')delete values.crit;if(['Damage','Economy'].includes(r.type))delete values.pec;if(r.type==='Defense'){delete values.protection;delete values.channel}if(r.type==='Durability')delete values.durability;delete values.eff;e.signature=this.signature(e.rows);if(e.part==='Weapon')this.reprice(e.name,manual?this.now():x.stamp);else this.armorSnapshot(e,manual?this.now():x.stamp)}
 }
 configure(v){
  const z=this.stock(),b=this.book,h=b.run,d=this.session.read()
  if(!v||v.start!==d.start||v.revision!==z.revision)throw Error('Stock changed')
  if(v.ref){
   const x=d.refunds.find(t=>t.ref===v.ref&&t.pending)
   if(!x)throw Error('Already resolved')
   this.consume(x,null,v);if(x.pending)throw Error('Review remaining')
  }else{
   const {part,name,rows,unlocked,threshold,beep}=v
   const weapon=part==='Weapon'
   const allowed=weapon?['Damage','Accuracy','Economy','Range','Skill Modification']:['Defense','Durability']
   if(!['Weapon','Head','Torso','Arms','Hands','Thighs','Shins','Feet'].includes(part)||typeof name!=='string'||!name.trim()||name.length>150||weapon&&name!==b.s.active.weapon)throw Error('Equipment')
   const valid=(n,max)=>Number.isSafeInteger(n)&&n>=0&&n<=max
   if(!valid(threshold,99999)||!valid(unlocked,10)||!Array.isArray(rows)||rows.length>unlocked||new Set(rows.map(r=>r.tier)).size!==rows.length)throw Error('Tier')
   const old=z.equipment.find(e=>e.name===name&&e.part===part&&(!weapon||e.slot==null||e.slot===b.s.active.id))
   const item={part,name,unlocked,rows:rows.map(({tier,type,qty,price})=>{
    if(!tier||!valid(tier,unlocked)||!allowed.includes(type)||!valid(qty,99999)||price!==null&&(!Number.isFinite(price)||price<0||price>1e6))throw Error('Stack')
    const prev=old?.rows.find(q=>q.tier===tier&&q.type===type)
    return {tier,type,qty,price,start:prev?.start??qty}
   })}
   item.signature=this.signature(item.rows)
   item.slot=weapon?b.s.active.id:null
   item.fingerprint=weapon?b.s.active.fingerprint||'':''
   const readings=v.readings||{}
   item.readings={}
   const bounds=weapon?{crit:[2,7],eff:[0,100],pec:[0.000001,100000]}:{durability:[0,1000000],protection:[0,100000]}
   for(const [key,[min,max]] of Object.entries(bounds)){
    const val=readings[key]
    if(val==null)continue
    if(!item.signature||v.signature!==item.signature||!Number.isFinite(val)||val<min||val>max)throw Error('Recheck active tiers and measurements')
    item.readings[key]=val
   }
   const has=t=>item.rows.some(r=>r.type===t&&r.qty)
   if(item.readings.crit!=null&&!has('Accuracy')||item.readings.pec!=null&&(!has('Economy')||b.s.active.dot||b.s.active.manualWeapon||b.s.active.missingFocus)||item.readings.durability!=null&&!has('Durability'))throw Error('Incompatible reading')
   if(item.readings.protection!=null){
    if(!has('Defense')||!['Impact','Stab','Cut','Acid','Penetration','Burn','Cold','Electric','Shrapnel'].includes(readings.channel))throw Error('Protection')
    item.readings.channel=readings.channel
   }
   if(!weapon)item.projection=project(item,null,item.readings);if(old)Object.assign(old,item);else{if(z.equipment.length>=100)throw Error('Limit');z.equipment.push(item)}
   z.threshold=threshold;z.beep=!!beep;z.revision++
   for(const x of d.refunds)if(x.checkStock&&x.item===name&&x.part===part&&(!weapon||x.loadout===b.s.active.id)){x.checkStock=false;x.checkedAt=this.now()}
   if(weapon)this.reprice(name,this.now());else this.armorSnapshot(item,this.now())
  }
  this.dirtyStock=true;this.sync()
 }
 serial(fn){const p=this.tail.then(fn);this.tail=p.catch(()=>{});return p}
 sync(){this.session.read().slotState=this.book.s;this.cached=null}
 capture(line,meta){
  const h=this.book?.run
  if(this.session.read().end)return;if(!this.book){this.session.observe(line);return}if(!h||h.paused)return
  const ref=meta.generation+'-'+meta.offset
  if(h.seen?.[ref])return
  ;(h.seen??={})[ref]=true
  const rotated=meta.generation!==h.generation
  if(rotated){h.rotationReview=true;h.generation=meta.generation}
  const split=h.partial&&meta.offset===h.partial.offset&&meta.generation===h.partial.generation
  if(h.partial&&meta.offset>=h.partial.offset)delete h.partial
  this.buffer.push({mixed:!!h.mixed,ref,line,index:h.segments.length-1,seq:++h.seq,split:!!split,rotated:!!h.rotationReview,resume:h.resumeAt})
 }
 parse(){
  const h=this.book.run
this.bufferHasBreak=this.buffer.some(x=>/enhancer/i.test(x.line));  for(const entry of this.buffer){
   const {ref,line,index:captured,seq,split,rotated,resume}=entry;const index=this.bufferHasBreak?h.segments.length-1:captured;
   const before=this.session.read(),uses=before.weaponUses,damage=before.damage;const n=before.refunds.length
   this.session.observe(line)
   const after=this.session.read(),delta=after.weaponUses-uses
   if(after.refunds.length>n){const x=after.refunds.at(-1);x.ref=ref;this.consume(x,entry);if(!x.pending){
     this.dirtyStock=true
     if(h.segments.length>index+1)h.segments.at(-1).orderedBreak=ref
    }}
   if(!delta)continue
   if(delta!==1)throw Error('Unexpected attempt count')
   const at=Date.parse(line.slice(0,19).replace(' ','T')+'Z'),s=h.segments[index],next=h.segments[index+1]
   const reason=rotated?'rotation':split?'split':!Number.isFinite(at)||at<(h.latest??-Infinity)?'late':
    (index&&(at<s.boundary||at===s.boundary&&!s.orderedBreak))||(next&&at+1000>next.boundary)||(resume!=null&&at<=resume)?'boundary':
    s.slot.dot||entry.mixed?'mixed':null
   h.latest=Math.max(at,h.latest??-Infinity)
   h.events.push({ref,seq,at,captured:index,segment:reason?null:index,kind:reason?'mixed':'attempt',reason,damage:after.damage-damage})
  }
  this.buffer=[];this.sync()
 }
 async barrier(){
  await this.collector.drain()
  if(this.collector.error)throw Error('Collector not synchronized')
  const s=this.collector.state;if(!s?.path)return;const file=await stat(s.path)
  if(file.size!==s.offset)this.book.run.partial={offset:s.offset,generation:s.generation}
 }
 poll(){return this.serial(async()=>{
  if(this.session.read().end){await this.collector.poll();return}
  await this.collector.poll();if(this.book&&this.buffer.length)this.parse()
 })}
 edge(at){
  const h=this.book.run
  for(const e of h.events)if(e.kind==='attempt'&&e.at+1000>at){
   e.reason='boundary';e.kind='mixed';e.segment=null
  }
 }
 act({op,id,ref,index,kind,values,delta}){
  return this.serial(async()=>{
   const b=this.book,h=b.run
   if(!h && op==='resolve'){
    const done=b.s.hunts.at(-1)
    if(!done?.events.some(e=>e.ref===ref&&e.segment==null))throw Error('No pending event')
    b.s.current=done
    try{b.resolve(ref,index,kind)}finally{b.s.current=null}
    this.sync();return this.view()
   }
   if(op==='stock'){if(!h||h.paused||this.session.read().end)throw Error('Inactive');await this.barrier();this.parse();this.configure(values);return this.view()}
   if(!h||this.session.read().end||h.paused)throw Error('Inactive')
   await this.barrier();if(this.buffer.some(x=>/enhancer/i.test(x.line)))this.parse()
   try{
    if(op==='activate'){
     const at=this.now(),wasDot=b.s.active.dot
     if(b.activate(id,at)){this.edge(at);if(wasDot||b.s.active.dot)h.mixed=true}
    }else if(op==='mixed'){
     this.parse()
     h.mixed=!!values.enabled
     if(h.mixed)for(const e of h.events)if(e.kind==='attempt'&&e.segment===h.segments.length-1){e.kind='mixed';e.reason='mixed';e.segment=null}
    }else if(op==='move')b.move(id,delta)
    else if(op==='save'){
     const x=g.weapons.find(w=>w.name===values.weapon)
     if(!x)throw Error('Weapon')
     const old=b.s.slots[id],same=old?.weapon===x.name;if(!same){delete values.tierBase;delete values.tierEffect;delete values.enhancers}
     if(values.key&&!/^Ctrl\+Alt\+[1-9]$/.test(values.key))throw Error('Invalid shortcut');if(values.key&&Object.values(b.s.slots).some(s=>s.id!==id&&s.key===values.key))throw Error('Conflict')
     b.save({...same?old:{},...values,pec:same?old.pec:x.pec,damage:x.damage,rate:x.rate,dot:/arson/i.test(x.name)},id)
    }else if(op==='resolve')b.resolve(ref,index,kind)
    else if(op==='cast'&&b.s.active.dot)b.observe({ref:'manual-'+h.seq,kind:'paid',at:this.now()})
    else if(op==='acknowledge')h.rotationReview=false
    else throw Error('Command')
   }finally{this.parse()}
   return this.view()
  })
 }
 lifecycle(op){return this.serial(async()=>{
  const b=this.book;if(!b){await this.collector.drain();if(op==='resume'&&this.collector.error)throw Error('Unable to synchronize log');this.session[op]();return}const h=b.run
  await this.barrier();this.parse()
  if(op==='pause'){this.edge(this.now());h.paused=true;this.session.pause()}
  if(op==='resume'){h.resumeAt=this.now();h.paused=false;this.session.resume()}
  if(op==='finish'){this.session.finish();b.finish()}
  this.sync()
 })}
 view(){
  const b=this.book;if(!b)return null
  const h=b.run||b.s.hunts.at(-1)
  if(this.cached)return this.cached;return this.cached={start:this.session.read().start,stock:this.stock(),mixed:!!h.mixed,active:b.s.active,slots:b.s.order.map(i=>b.s.slots[i]),totals:b.totals(h),paused:h.paused,ended:!b.run,
   pending:h.events.filter(x=>x.segment==null),rotation:!!h.rotationReview}
 }
}
