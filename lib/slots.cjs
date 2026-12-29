class SlotBook {
 constructor(state){this.s=state?structuredClone(state):{next:1,order:[],slots:{},hunts:[],active:null}}
 save(values,id){
  if(!values.name?.trim()||!values.weapon)throw Error('Choose a name and weapon')
  if(values.pec!=null&&(!Number.isFinite(values.pec)||values.pec<=0))throw Error('Invalid cost')
  const s=this.s
  if(id==null){id=s.next++;s.order.push(id)}else if(!s.slots[id])throw Error('Unknown slot')
  s.slots[id]={...structuredClone(values),id,revision:(s.slots[id]?.revision||0)+1}
  return id
 }
 move(id,delta){let a=this.s.order,i=a.indexOf(id);if(i<0||i+delta<0||i+delta>=a.length)return;a.splice(i,1);a.splice(i+delta,0,id)}
 get run(){return this.s.current}
 start(id){if(!this.s.slots[id])throw Error("Missing slot");if(this.run)throw Error('Already running');this.s.current={segments:[],events:[],buffs:[],paused:false,seq:0};this.s.active=null;this.activate(id)}
 activate(id,boundary=null){
  const s=this.s,h=this.run,v=s.slots[id]
  if(!v||h?.paused||s.active?.id===id&&s.active.revision===v.revision)return false
  s.active=structuredClone(v)
  if(h){let n=++h.seq;if(h.segments.length)h.segments.at(-1).end=n
   h.segments.push({boundary,from:n,end:null,slot:structuredClone(v)})}
  return true
 }
 observe({damage=0,kind='attempt',uncertain=false,at,ref}){
  let h=this.run;if(!h||h.paused||!Number.isFinite(damage)||damage<0||!Number.isFinite(at)||!ref||h.events.some(e=>e.ref===ref))return false
  if(!['attempt','paid','tick','mixed'].includes(kind))throw Error('Unknown evidence')
  let segment=h.segments.length-1,slot=h.segments[segment].slot
  const late=at<(h.latest??-Infinity);h.latest=Math.max(at,h.latest??-Infinity)
  const b=h.segments[segment].boundary; if(uncertain||late||(segment>0&&kind==='attempt'&&(b==null||at<=b))||kind==='mixed'||kind==='attempt'&&slot.dot)segment=null
  h.events.push({seq:++h.seq,segment,damage,kind,ref,at});return true
 }
 resolve(ref,segment,kind){
  let h=this.run,e=h?.events.find(x=>x.ref===ref)
  if(!e||!h.segments[segment]||!['paid','tick'].includes(kind))throw Error('Invalid correction')
  ;(h.audit??=[]).push({ref,previous:e.segment,kind:e.kind,segment,next:kind})
  Object.assign(e,{segment,kind})
 }
 totals(h=this.run){
  const rows=h.segments.map(x=>({slot:x.slot,uses:0,damage:0,estimated:0}));let pending=0,damage=0
  for(const e of h.events){damage+=e.damage;if(e.segment==null){pending++;continue}
   const r=rows[e.segment];r.damage+=e.damage;if(e.kind!=='tick')r.uses++;if(e.kind==='attempt')r.estimated++}
  let charge=0,unknown=0
  for(const r of rows){if(r.uses&&r.slot.pec==null){unknown++;r.ped=null;continue}
   const units=Math.round((r.slot.pec||0)*1e6)*r.uses;charge+=units;r.ped=units/1e8}
  return {rows,damage,pending,unknown,knownWeaponPED:charge/1e8,weaponPED:pending||unknown?null:charge/1e8}
 }
 finish(){let h=this.run;h.segments.at(-1).end=++h.seq;this.s.hunts.push(structuredClone(h));this.s.current=null}
}
function bind(slots,reserved=[],register=()=>false){
 const used=new Set(reserved.map(k=>k.toLowerCase())),keys=new Map,errors=[]
 for(const s of slots){if(!s.key)continue
  let k=s.key.toLowerCase()
  if(!/^(ctrl\+alt|ctrl\+shift|alt\+shift)\+[1-9]$/.test(k)||used.has(k)||!register(k)){errors.push(s.id);continue}
  used.add(k);keys.set(k,s.id)}
 return {keys,errors}
}
function shortcut(book,bindings,key,{repeat=false,editing=false}={}){
 return !!book.run&&!repeat&&!editing&&book.activate(bindings.keys.get(key.toLowerCase()))
}
function lastMob(row){return row?.elapsedMs>0?row.damage*1000/row.elapsedMs:null}
function lastDrop(d,detail=false){
 if(!d)return 'Waiting for loot…'
 const items=new Map
 for(const x of d.drops){const row=items.get(x.name)||{qty:0,value:0};row.qty+=x.qty;row.value+=x.value;items.set(x.name,row)}
 return ['Total '+(d.loot/10000).toFixed(4)+' PED',...[...items].map(([n,x])=>(detail?x.qty+' × ':'')+n+' · '+(x.value/10000).toFixed(4)+' PED')].join('\n')
}
if(typeof module!=='undefined')module.exports={SlotBook,bind,shortcut,lastMob,lastDrop}

