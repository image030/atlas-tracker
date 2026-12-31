import {openSync,closeSync,fstatSync,existsSync,readFileSync,mkdirSync,renameSync,writeFileSync} from 'node:fs';
import {homedir} from 'node:os';
import {join,isAbsolute} from 'node:path';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {randomUUID} from 'node:crypto';
const folder=join(process.env.LOCALAPPDATA||homedir(),'EntropiaAtlas');
const file=join(folder,'profiles.json');
let config={profiles:[],share:false,selected:''};
try{config=JSON.parse(readFileSync(file,'utf8'))}catch(e){if(e.code!=='ENOENT')throw e}
const staleSharing=config.share===true||'resumeReports' in config||'reportLog' in config;
config.share=false; // Sharing requires a manual choice on each launch.
delete config.resumeReports;delete config.reportLog;
function save(next){
 mkdirSync(folder,{recursive:true});
 const tmp=file+'.'+randomUUID();
 // Never persist an active sharing session, even when saving a loadout.
 writeFileSync(tmp,JSON.stringify({...next,share:false}));renameSync(tmp,file);config=next
}
if(staleSharing){
 try{save(config)}catch{console.warn('Could not clear previous sharing preferences. Sharing remains off.')}
}
const standardLog=join(homedir(),'Documents','Entropia Universe','chat.log');
function readableLog(path){
 if(!isAbsolute(path)||!/[.](log|txt)$/i.test(path)||/^[\\/]{2}/.test(path))return false;
 let fd;
 try{fd=openSync(path,'r');return fstatSync(fd).isFile()}
 catch{return false}
 finally{if(fd!==undefined)closeSync(fd)}
}
let busy=false;
const paired=process.env.ATLAS_PAIRED==='1';
if(paired){
 delete process.env.ATLAS_WITNESS_KEY;
 delete process.env.ATLAS_DESKTOP_REPORTER;
}
import {Segments} from '../lib/segments.mjs'
import {hunt} from '../lib/hunt.mjs'
import {catalog} from '../lib/state.mjs';const slots=catalog(folder)
const player={slots,
 html:readFileSync(new URL('./setup.html',import.meta.url),'utf8'),
 get share(){return config.share},
 async route(op,req,res,host,start,ready,running,coverage,setCoverage,history){
  const reply=(obj,status=200)=>{res.writeHead(status,{'Content-Type':'application/json'});res.end(JSON.stringify(obj))};
  const info=()=>reply({...config,paired,lastLog:config.lastLog||(!process.env.ATLAS_TEST&&existsSync(standardLog)?standardLog:''),ready,running,coverage});
  if(op==='profiles'&&req.method==='GET')return info();
  if(req.method!=='POST'||req.headers.origin!=='http://'+host||req.headers['content-type']!=='application/json')return reply({},403);
  if(busy)return reply({error:'Please wait for the current action.'},409);
  busy=true;
  try{
   if(op==='browse'){
    const cmd="Add-Type -AssemblyName System.Windows.Forms; [Console]::OutputEncoding=[Text.Encoding]::UTF8; $f=New-Object Windows.Forms.OpenFileDialog; $f.Filter='Entropia log|*.log;*.txt';if($f.ShowDialog() -eq 'OK'){[Console]::Write($f.FileName)}";
    const {stdout}=await promisify(execFile)('powershell.exe',['-NoProfile','-STA','-Command',cmd],{windowsHide:true});
    const path=stdout.trim();
    if(path&&readableLog(path))save({...config,lastLog:path});
    return reply({path})
   }
   const chunks=[];let n=0;
   for await(const b of req){n+=b.length;if(n>64000)return reply({},413);chunks.push(b)}
   const input=JSON.parse(Buffer.concat(chunks).toString());
   if(op==='load-stock'){
    const p=config.profiles.find(p=>p.name===input.name)
    if(!p||p.kits?.length!==1||p.kits[0].weapon!==input.weapon||running||history?.paused())return reply({error:'Save and select one weapon first. Finish or discard any paused hunt.'},409)
    const snapshot=slots.begin(config.profiles,p,true)
    if(!snapshot)return reply({error:'A priced weapon is required.'},409)
    const session=hunt(),ledger=new Segments(session,{state:{generation:0}})
    ledger.begin(snapshot)
    if(input.values){
     if(input.values.ref||input.values.part!=='Weapon'||input.fingerprint!==ledger.book.s.active.fingerprint)return reply({},409)
     ledger.configure({...input.values,start:session.read().start})
     slots.store(ledger.book)
    }
    return reply(ledger.view())
   }
   if(op==='log-check'||(op==='preferences'&&typeof input.lastLog==='string')){
    const path=String(input.lastLog||'').trim().replace(/^"|"$/g,'');
    if(!readableLog(path))return reply({error:'Choose a readable chat.log file.'},400);
    if(op==='log-check')return reply({readable:true});
    save({...config,lastLog:path});return info()
   }
   if(op==='preferences'){
    const share=ready&&input.share===true;
    save({...config,publicReporting:true,share});
    if(!config.share){await setCoverage(null);coverage=false}
    return info()
   }
   if(op==='coverage'){
    if(input.stop===true){await setCoverage(null);return reply({coverage:false})}
    if(!ready||!config.share||running)return reply({error:'Broadcast sharing is unavailable.'},409);
    const file=String(input.file||'').trim();
    if(!isAbsolute(file)||!/[.](log|txt)$/i.test(file)||/^[/\\]{2}/.test(file))return reply({error:'Select your local chat.log.'},400);
    if(!readableLog(file))return reply({error:'Choose a readable log.'},400);
    save({...config,lastLog:file});
    await setCoverage(file);
    return reply({coverage:true})
   }
   if(op==='start'&&running)return reply({error:'A hunt is already running.'},409);
   if('key' in input||'address' in input||'trade' in input)return reply({error:'Unsupported setting.'},400);
   if(op==='start'&&input.reviewId){
    const paused=history?.paused();
    if(!paused||paused.state.start!==input.reviewId)return reply({error:'Paused hunt unavailable.'},409);
    await start(null,paused.state);
    return reply({started:true,ui:paused.ui,state:paused.state});
   }
   const path=String(input.file||'').trim().replace(/^"|"$/g,'');
   if((path||op==='start')&&(!isAbsolute(path)||!/[.](log|txt)$/i.test(path)||/^[\\/]{2}/.test(path)))return reply({error:'Choose a local chat.log file first.'},400);
   if(op==='start'&&!readableLog(path))return reply({error:'Cannot read the chat log. Use Browse to choose it again.'},400);
   const name=String(input.name||'').trim().slice(0,40);
   const profile={name,file:path,passive:String(input.passive||'').slice(0,90),pet:String(input.pet||'').slice(0,50),out:!!input.out,reload:Math.min(500,Math.max(0,+input.reload||0)),budget:Math.max(0,+input.budget||0),kits:[]};
   for(const k of (input.kits||[]).slice(0,24)){
    if(typeof k.weapon!=='string'||typeof k.name!=='string'||(!(k.pec>0)&&!(k.manualWeapon===true&&(k.weapon===`Exceptional Elite Argonaut's Claw (L)`||k.matrix==='Mayhem Onslaught Matrix'||k.weapon==='Verdict of Choraxis-25 (L)')&&k.pec===null)&&!(k.missingFocus===true&&k.focus&&k.pec===null))||JSON.stringify(k).length>4096)return reply({error:'Check the loadout.'},400);
    profile.kits.push({...k,count:k.dot?0:null,uses:null})
   }
   if(op==='profiles'&&!name)return reply({error:'Enter a loadout name first.'},400);
   let next=config;
   if(name){
    const key=name.toLowerCase(),profiles=config.profiles.filter(x=>x.name.toLowerCase()!==key);
    if(profiles.length>=50)return reply({error:'Up to 50 profiles can be saved.'},400);
    next={...config,profiles:[profile,...profiles],selected:name}
   }
   if(op==='start'){
    const paused=history?.paused();
    if(paused?.state.end)return reply({error:'Review and save the finished hunt first.'},409);
    if(input.resumeId){
     if(!paused||paused.state.start!==input.resumeId)return reply({error:'Paused hunt unavailable.'},409);
     await start(path,paused.state);
     save({...config,lastLog:path});
     return reply({started:true,ui:paused.ui,state:paused.state});
    }
    if(paused&&paused.state.start!==input.replaceId)return reply({error:'Resume or discard the paused hunt first.'},409);
    await start(path,null,slots.begin(config.profiles,profile));
    if(paused)history.clearPause();
    try{save({...next,lastLog:path,selected:name})}catch{return reply({started:true,saveFailed:true})}
    return reply({started:true})
   }
   save(next)
   return info()
  }catch{return reply({error:op==='start'?'Could not start. Check the log path and local file permissions.':'Unable to save or open the profile. Check local permissions.'},400)}
  finally{busy=false}
 }
};
process.env.ATLAS_TRADE='yes';
process.env.ATLAS_SHARE=process.env.ATLAS_URL&&/^[a-f0-9]{64}$/.test(process.env.ATLAS_WITNESS_KEY||'')?'yes':'no';
const {launch}=await import('./volunteer.mjs');
await launch(player);
