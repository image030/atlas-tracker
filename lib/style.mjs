import {spawn} from 'node:child_process';
import {readFileSync,writeFileSync,mkdirSync} from 'node:fs';
import {dirname,join} from 'node:path';

export function highlights(){
 let name='',seq=0;const normalize=x=>String(x||'').normalize("NFC").trim().replace(/\s+/g,' ').toLowerCase();
 const list=[];
 return {
  select(value){name=normalize(value).slice(0,100);list.length=0},
  read:()=>list,
  observe(events,now=Date.now(),record=()=>{}){
   if(!name)return;
   for(const e of events){
    if(e.team||normalize(e.actor)!==name||!['Hunting','Mining','Crafting','Construction','Fishing','Exploration'].includes(e.activity))continue;
    if(!(Math.abs(now-Date.parse(e.timestamp))<30000))continue;
    const key=[name,e.timestamp,e.activity,e.target,e.value,e.hof,e.ath,e.occurrence||0].join('|');
    if(list.some(x=>x.key===key))continue;
    list.push({id:++seq,key,time:now,kind:e.ath?'ATH':e.hof?'HoF':'Global',target:e.target,ped:e.value/10000});
    record({...list.at(-1),timestamp:e.timestamp});
    if(list.length>16)list.shift()
   }
  }
 }
}
export function appearance(input={}){
 const validOrder=(arr,keys)=>[...new Set(arr.filter(x=>keys.includes(x)))];
 const blocks=['hub','encounters','deck','combat'];
 const cards=['loot','ret','net','time','average','rolling','actual','cost','lastLoot','lastCost','budgetLeft','markup'];
 return {
  ...(input.slimMode===true?{slimMode:true}:{}),
  ...(input.hideReturnChart===true?{hideReturnChart:true}:{}),
  ...(['day','month','run'].includes(input.chartGrouping)?{chartGrouping:input.chartGrouping}:{}),
  ...(input.returnsPanel===true?{returnsPanel:true}:{}),
  ...(['all','year','month','week','custom'].includes(input.huntRange?.period)?{huntRange:{period:input.huntRange.period,...Object.fromEntries(['from','to'].map(k=>[k,/^\d{4}-\d{2}-\d{2}$/.test(input.huntRange[k])?input.huntRange[k]:'']))}}:{}),
  ...(input.markupPanel===true?{markupPanel:true}:{}),
  ...(input.budgetSound===false?{budgetSound:false}:{}),
  ...(Array.isArray(input.cardOrder)?{cardOrder:validOrder(input.cardOrder,cards)}:{}),
  ...(Array.isArray(input.blockOrder)?{blockOrder:validOrder(input.blockOrder,blocks)}:{}),
  ...(Array.isArray(input.hideBlocks)?{hideBlocks:validOrder(input.hideBlocks,blocks)}:{}),
  top:Array.isArray(input.top)?validOrder(input.top,cards):['loot','ret','net','time'],
  theme:['Midnight','Solar','Rose','Lagoon','Ember','Nebula','Glacier'].includes(input.theme)?input.theme:'Midnight',
  size:[9,11,13,16].includes(input.size)?input.size:11,
  opacity:Number.isInteger(input.opacity)?Math.max(0,Math.min(100,input.opacity)):90,
  fx:input.fx!==false, badge:String(input.badge||'').replace(/[\x00-\x1f]/g,'').slice(0,24),
  ...(input.huntLoot===true?{huntLoot:true}:{}),...(input.panelLoadouts===true?{panelLoadouts:true}:{}),hidden:Array.isArray(input.hidden)?input.hidden.filter(x=>['Loot chart','Combat','Returns','Last drop','Buff','Loadouts',...['TT return','TT gain/loss','TT loot','DPS','TT spend','Timer','DPP','Buffs','Kills','Crit %','Markup %','Pet','Quick buffs'].map(n=>'Banner:'+n)].includes(x)):[]
 }
}
export function styleService(file,alerts){
 const personalFile=file&&join(dirname(file),'local-avatar.json')
 let avatar=''
 try{const v=JSON.parse(readFileSync(personalFile));if(typeof v==='string'&&v.length<=100){avatar=v;alerts.select(v)}}catch{}
 const path=file&&join(dirname(file),'appearance.json');
 const libraryFile=file&&join(dirname(file),'buff-library.json');
 let library={favorites:[],custom:[]};
 try{if(libraryFile)library=JSON.parse(readFileSync(libraryFile,'utf8'))}catch{}
 let prefs=appearance(),child,state={open:false},last=0;
 try{if(path)prefs=appearance(JSON.parse(readFileSync(path,'utf8')))}catch{}
 const stop=()=>{state={open:false};child?.kill();child=null};
 return {stop,async route(op,req,res,host,base){
  res.setHeader('Content-Type','application/json');
  const reply=(obj,status=200)=>{res.statusCode=status;res.end(JSON.stringify(obj))};
  if(req.method==='GET'&&op==='library')return reply(library);
  if(req.method==='GET'&&op==='personal'){res.setHeader('Cache-Control','no-store');return reply({avatar})}if(req.method==='GET'&&op==='style')return reply(prefs);
  if(req.method==='GET'&&op==='panel')return reply(Date.now()-last<15000?state:{open:false});
  if(req.method!=='POST'||req.headers.origin!=='http://'+host||req.headers['content-type']!=='application/json')return reply({},403);
  try{
   let n=0;const chunks=[];
   for await(const b of req){n+=b.length;if(n>(op==='library'?64000:op==='panel'?262144:8192))return reply({},413);chunks.push(b)}
   const input=JSON.parse(Buffer.concat(chunks).toString());
   if(op==='library'){
    if(!Array.isArray(input.favorites)||input.favorites.length>100||!input.favorites.every(x=>typeof x==='string'&&x.length<=200)||
       !Array.isArray(input.custom)||input.custom.length>100||!input.custom.every(x=>['pill','food','pet'].includes(x.slot)&&typeof x.name==='string'&&x.name.trim()&&x.name.length<=48&&typeof x.note==='string'&&x.note.length<=120&&typeof x.stat==='string'&&Number.isFinite(x.value)&&x.value>=0&&x.value<=500&&Number.isFinite(x.seconds)&&x.seconds>=1&&x.seconds<=604800))return reply({},400);
    const next={favorites:input.favorites,custom:input.custom};
    if(libraryFile){mkdirSync(dirname(libraryFile),{recursive:true});writeFileSync(libraryFile,JSON.stringify(next))}
    library=next;return reply(library)
   }
   if(op==='personal'){const value=String(input.avatar||'').trim().replace(/\s+/g,' ').slice(0,100)
   if(personalFile){mkdirSync(dirname(personalFile),{recursive:true});writeFileSync(personalFile,JSON.stringify(value))}
   alerts.select(value);avatar=value;return reply({avatar})}
   if(op==='style'){
    prefs=appearance(input);
    if(path){mkdirSync(dirname(path),{recursive:true});writeFileSync(path,JSON.stringify(prefs))}
    return reply(prefs)
   }
   if(input.close){stop();return reply({open:false})}
   const color=x=>/^#[a-f0-9]{6}$/i.test(x)?x:'#133447';
   last=Date.now();
   state={...appearance(input),open:true,bg:color(input.bg),accent:color(input.accent),lines:Array.from({length:9},(_,i)=>String(input.lines?.[i]||'').slice(0,i===4||i===7?65536:120))};
   if(!child&&input.start&&process.platform==='win32'){
    const script=readFileSync(new URL('../tools/atlas-hud.ps1',import.meta.url),'utf8').replace(/^\uFEFF/,'');
    const {SystemRoot,TEMP,TMP,PATH,USERPROFILE,LOCALAPPDATA,APPDATA}=process.env;
    const proc=spawn(join(SystemRoot,'System32','WindowsPowerShell','v1.0','powershell.exe'),['-NoProfile','-NonInteractive','-STA','-Command',script],{windowsHide:true,stdio:'ignore',env:{SystemRoot,TEMP,TMP,PATH,USERPROFILE,LOCALAPPDATA,APPDATA,ATLAS_PANEL:'http://'+host+base+'panel'}});
    child=proc;
    const clear=()=>{if(child===proc)child=null};
    proc.once('error',clear);proc.once('exit',clear)
   }
   reply({open:!!child})
  }catch{reply({},400)}
 }}
}
