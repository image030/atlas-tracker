import {readFileSync,writeFileSync,renameSync,mkdirSync,existsSync} from 'node:fs'
import {join} from 'node:path'
import {createRequire} from 'node:module'
const req=createRequire(import.meta.url),{SlotBook}=req('./slots.cjs'),gear=req('../tools/gear.json')
export function catalog(dir){
 mkdirSync(dir,{recursive:true})
 const file=join(dir,'private-slots-v1.json')
 const store=book=>{
  const {slots,next,order}=book.s
  writeFileSync(file+'.new',JSON.stringify({version:1,stock:book.s.stock,next,order,slots}))
  renameSync(file+'.new',file)
 }
 const load=()=>{
  const b=new SlotBook()
  if(existsSync(file)){
   const saved=JSON.parse(readFileSync(file))
   if(saved.version!==1||!saved.order.every(id=>saved.slots[id]?.id===id))throw Error('Unsupported slot archive')
   Object.assign(b.s,saved)
  }
  return b
 }
 function importOne(b,p,prefer=false){
  if(p.kits?.length!==1)return
  const k=p.kits[0],w=gear.weapons.find(x=>x.name===k.weapon)
  if(!w||!Number.isFinite(k.pec)||k.pec<=0)return
  const label=p.name?.trim()||k.name||k.weapon,source=label.toLowerCase(),old=Object.values(b.s.slots).find(x=>x.source===source)
  const fingerprint=JSON.stringify([k.weapon,k.amp,k.enhancers,k.pec,k.scope,k.sight,k.sight2,k.armor,k.plate,k.left,k.right,k.pet,k.passive,k.gear,k.focus,k.matrix,k.chip,k.healer,k.healChip,k.dot,k.implant,k.maxBase,k.out])
  if(old&&(!prefer||old.fingerprint===fingerprint))return old.id
  return b.save({...k,name:label,damage:w.damage,source,fingerprint,hotkey:'',key:old?.key||'',dot:k.dot||/arson/i.test(k.weapon),rings:[k.left,k.right].filter(Boolean).join(' / ')},old?.id)
 }
 function begin(profiles,input,preview=false){
  const b=load()
  for(const p of profiles)importOne(b,p)
  const id=importOne(b,input,true)
  if(!preview)store(b)
  if(!id)return null
  b.start(id)
  return b.s
 }
 return {load,store,begin}
}
