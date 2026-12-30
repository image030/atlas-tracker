import {Segments} from '../lib/segments.mjs';
import {pathToFileURL} from 'node:url';
import {highlights} from '../lib/style.mjs';
const alerts=highlights();
import {homedir} from 'node:os';
import {join} from 'node:path';
import {setTimeout as wait} from 'node:timers/promises';
import {Collector} from '../lib/collector.mjs';
import {hunt,dashboard} from '../lib/hunt.mjs';
import {spawn} from 'node:child_process';
export async function launch(player){
let running=!player,coverage=false,waiting=false,rejected=false,activeRequest;
const session=hunt();
const desktop=!!player&&process.env.ATLAS_DESKTOP_REPORTER==='1';
let gate=desktop?'idle':'granted',retryGate=0,backgroundLog='';
let share=process.env.ATLAS_SHARE==='yes'||(!process.env.ATLAS_SHARE&&!!process.env.ATLAS_WITNESS_KEY);
let sharing=share?'Connecting to Atlas':'Private only';
const endpoint=share||desktop?new URL('/api/witness',process.env.ATLAS_URL||'https://entropiaatlas.com'):null;
let key=process.env.ATLAS_WITNESS_KEY;
if(endpoint&&endpoint.protocol!=='https:'&&!(endpoint.protocol==='http:'&&['127.0.0.1','localhost'].includes(endpoint.hostname)))throw Error('Use HTTPS for hosted collection.');
if(share&&!/^[a-f0-9]{64}$/.test(key||''))throw Error('Set ATLAS_WITNESS_KEY to your approved tracker key.');
let region=process.env.ATLAS_REGION||'Unknown';
if(share&&!player&&process.stdin.isTTY){
 process.stdin.setEncoding('utf8');
 process.stdin.on('data',line=>{region=line.trim().slice(0,40)||'Unknown';console.log('Observer location updated for next report.');});
 console.log('After travelling, enter your new planet here. Use Unknown to clear it.');
}
const trade=(share||desktop)&&process.env.ATLAS_TRADE==='yes',listings=[],kills=[],queue=[];
let second=''
const occurrences=new Map()
function numberOccurrence(e){
 if(second!==e.timestamp){second=e.timestamp;occurrences.clear()}
 const signature=JSON.stringify(e)
 const occurrence=occurrences.get(signature)||0
 occurrences.set(signature,occurrence+1)
 return {...e,occurrence}
}
function fresh(row,now=Date.now()){
 const age=now-Date.parse(row.timestamp);
 return age>=-15000 && age<=120000;
}
function prune(rows,now){
 for(let i=rows.length-1;i>=0;i--)if(!fresh(rows[i],now))rows.splice(i,1);
}
// While a request is in flight, a full queue may roll over or sharing may restart.
function acknowledge(rows,sent){
 for(const row of sent)if(rows[0]===row)rows.shift();
}
const collector=new Collector({
 observeSystem:(line,meta)=>{if(running)ledger.capture(line,meta)},
 observeKill:player&&(share||desktop)?row=>{if(!share||gate==="occupied"||rejected||!player.share||(!running&&!coverage))return;if(fresh(row))kills.push(row);if(kills.length>200)kills.shift()}:null,
 observeTrade:trade?row=>{if(!share||gate==="occupied"||rejected)return;if(player&&(!player.share||(!running&&!coverage)))return;if(fresh(row))listings.push(row);if(listings.length>500)listings.shift()}:null,
 collectorState:()=>null,saveCollectorState(){},
 collect(events){
   events=events.map(numberOccurrence);
   if(running&&session.read().pausedAt==null&&!session.read().end)alerts.observe(events,Date.now(),session.win);
   if(gate==="occupied"||rejected||!share||player&&(!player.share||(!running&&!coverage)))return;
   for(const e of events)if(fresh(e))queue.push(e);
   if(queue.length>5000)queue.splice(0,queue.length-5000)
 }
},{automatic:false});
if(!player)try{await collector.configure({path:process.env.ATLAS_LOG||join(homedir(),'Documents','Entropia Universe','chat.log')});}catch{console.error('Cannot open the selected log. Enable main chat logging and check the file location.');process.exit(1)}
const ledger=new Segments(session,collector);let reported=0,lastSync=null;
const historyFile=join(process.env.LOCALAPPDATA||homedir(),'EntropiaAtlas','hunts.sqlite');
const start=async (path,paused,book)=>{
 if(!path&&paused){await setCoverage(null);session.restore(paused);ledger.begin(paused.slotState);running=true;return}
 await collector.configure({path,liveOnly:!!paused||!running&&!coverage});
 if(desktop)backgroundLog=path;
 if(paused)session.restore(paused);else session.reset();ledger.begin(paused?.slotState||book);running=true;waiting=false;coverage=false
};
async function setCoverage(path){
 if(path){
  if(rejected||!player?.share||!share||running)throw Error('Coverage unavailable');
  await collector.configure({path,liveOnly:!coverage});coverage=true;waiting=false;backgroundLog=path;
 }else{
  backgroundLog="";activeRequest?.abort();waiting=false;coverage=false;queue.length=0;listings.length=0;kills.length=0;
  if(!running)await collector.stop();else if(desktop)backgroundLog=collector.state?.path||'';
 }
}
async function restoreReporting(){
 const path=player?.share&&backgroundLog;
 if(!share||!path||running||coverage||rejected)return;
 try{await setCoverage(path);waiting=false}
 catch{waiting=true}
}
const routes=player?{ledger,slots:player.slots,html:player.html,route:(op,req,res,host,history)=>player.route(op,req,res,host,start,share,running,coverage,setCoverage,history)}:null;
const {url}=await dashboard(session,()=>({slotView:ledger.view(),running,coverage,waiting,rejected,relayBusy:gate==='occupied',sharing:gate==='occupied'?'Standalone Relay open · Tracker reporting paused':player&&(!share||!player.share)?'Private only':sharing,error:collector.error,queued:queue.length+listings.length+kills.length,region,reported,lastSync}),historyFile,alerts,routes,async op=>{
 if(op==='discard'&&player){ledger.book=null;ledger.buffer=[];ledger.cached=null;
  if(desktop&&share&&player.share&&backgroundLog&&!rejected){
   running=false;coverage=true;return
  }
  running=false;coverage=false;
  queue.length=0;listings.length=0;kills.length=0;await collector.stop();return;
 }
 if(player&&['pause','resume','finish'].includes(op))return ledger.lifecycle(op).then(()=>{if(ledger.book&&ledger.dirtyStock){player.slots.store(ledger.book);ledger.dirtyStock=false}});
 await collector.drain();
 if(op==='resume'&&collector.error)throw Error('Unable to synchronize log');
});
console.log((player?'Atlas setup: ':'Hunt dashboard: ')+url+'\nKeep this window open. Press Ctrl+C to stop.');
if(process.env.ATLAS_OPEN!=='no'&&(process.stdin.isTTY||process.env.ATLAS_OPEN==='yes')&&process.platform==='win32')spawn('explorer.exe',[url],{windowsHide:true,stdio:'ignore'}).on('error',()=>console.log('Open the dashboard address above.'));
setInterval(()=>ledger.poll().then(()=>{if(ledger.dirtyStock&&player&&ledger.book){player.slots.store(ledger.book);ledger.dirtyStock=false}}).catch(()=>{collector.error="Stock or log sync failed. Check available storage."}),player?250:1000);
if(desktop){
 const {createInterface}=await import('node:readline')
 const input=createInterface({input:process.stdin})
 input.on('close',()=>process.exit(0))
 input.on('line',line=>{
  if(/^linked [a-f0-9]{64}$/.test(line)&&(!share||rejected)){
   key=line.slice(7);share=true;rejected=false;sharing='Connected to Atlas'
   console.log('Reporter linked')
  }
  if(gate==='pending'&&(line==='granted'||line==='occupied')){
   gate=line;retryGate=Date.now()+5000
   if(line==='occupied'){queue.length=listings.length=kills.length=0}
   else sharing='Connecting to Atlas'
  }
 })
}
if(share||desktop)run().catch(()=>{sharing="Upload stopped";console.error(sharing)});
async function run(){
let last=0,failures=0;
for(;;){
 if(waiting)await restoreReporting();
 if(desktop){
  if(!share||rejected||!player.share||(!running&&!coverage)){
   if(gate!=='idle'){console.log('Reporter release');gate='idle'}
   await wait(500);continue
  }
  if(gate!=='granted'){
   if(gate==='idle'||gate==='occupied'&&Date.now()>=retryGate){gate='pending';console.log('Reporter acquire')}
   await wait(200);continue
  }
 }
 if(player&&((!running&&!coverage)||!player.share)){queue.length=0;listings.length=0;kills.length=0;await wait(1000);continue}
 await ledger.poll();
 if(collector.error){console.warn(collector.error);await wait(10000);continue}
 if(player&&(!player.share||(!running&&!coverage))){queue.length=0;listings.length=0;kills.length=0;continue}
 const now=Date.now();prune(queue,now);prune(listings,now);prune(kills,now);
 if(queue.length||listings.length||kills.length||Date.now()-last>=30000){
   const events=queue.slice(0,25),trades=listings.slice(0,8),fights=kills.slice(0,8);
   try{
     activeRequest=new AbortController();
     const res=await fetch(endpoint,{method:'POST',redirect:'error',headers:{authorization:'Bearer '+key,'content-type':'application/json'},body:JSON.stringify({events,region,...(fights.length?{kills:fights}:{}),...(trades.length?{trades}:{})}),signal:AbortSignal.any([activeRequest.signal,AbortSignal.timeout(10000)])});
     if(res.status===401||res.status===403){rejected=true;await setCoverage(null);sharing='Key rejected · private only';console.error(sharing);if(desktop)continue;break}
     if(res.status===400){console.warn('Invalid batch skipped');acknowledge(queue,events);acknowledge(listings,trades);acknowledge(kills,fights)}
     else if(!res.ok)throw Error();
     else{failures=0;const data=await res.json();if(Number.isSafeInteger(data.trackerUpdate)&&data.trackerUpdate>0)console.log('Atlas priority: '+data.trackerUpdate);reported+=(Number(data.accepted)||0)+(Number(data.listed)||0);lastSync=Date.now();sharing=trade?"Public events, PvP + trade enabled":"Public broadcasts enabled";acknowledge(queue,events);acknowledge(listings,trades);acknowledge(kills,fights);if(!last)console.log('Connected to Atlas.');last=Date.now();if(events.length)console.log(data)}
   }catch{if(!activeRequest?.signal.aborted){sharing='Sharing offline · retrying';console.warn('Collector unreachable. Retrying.');await wait(Math.min(57000,2000*2**Math.min(5,failures++)))}}finally{activeRequest=null}
 }
 await wait(1000)
}

}

}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url)await launch();
