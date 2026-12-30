import {createRequire} from 'node:module'
import {stat} from 'node:fs/promises'
const require=createRequire(import.meta.url),{SlotBook}=require('./slots.cjs'),g=require('../tools/gear.json')
export class Segments {
 constructor(session,collector,now=Date.now){
  this.session=session;this.collector=collector;this.now=now;this.tail=Promise.resolve();this.buffer=[]
 }
 begin(snapshot){
  this.cached=null;this.buffer=[];this.book=snapshot?new SlotBook(snapshot):null
  if(!this.book)return
  const h=this.book.run
  if(!h&&this.session.read().end){this.sync();return}
  h.seen={};h.generation=this.collector.state?.generation
  if(h.segments.at(-1).slot.dot)h.mixed=true
  this.sync()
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
  for(const entry of this.buffer){
   const {ref,line,index,seq,split,rotated,resume}=entry
   const before=this.session.read(),uses=before.weaponUses,damage=before.damage
   this.session.observe(line)
   const after=this.session.read(),delta=after.weaponUses-uses
   if(!delta)continue
   if(delta!==1)throw Error('Unexpected attempt count')
   const at=Date.parse(line.slice(0,19).replace(' ','T')+'Z'),s=h.segments[index],next=h.segments[index+1]
   const reason=rotated?'rotation':split?'split':!Number.isFinite(at)||at<(h.latest??-Infinity)?'late':
    (index&&at<=s.boundary)||(next&&at+1000>next.boundary)||(resume!=null&&at<=resume)?'boundary':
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
   if(!h||this.session.read().end||h.paused)throw Error('Inactive')
   await this.barrier()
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
     const old=b.s.slots[id],same=old?.weapon===x.name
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
  if(this.cached)return this.cached;return this.cached={start:this.session.read().start,mixed:!!h.mixed,active:b.s.active,slots:b.s.order.map(i=>b.s.slots[i]),totals:b.totals(h),paused:h.paused,ended:!b.run,
   pending:h.events.filter(x=>x.segment==null),rotation:!!h.rotationReview}
 }
}
