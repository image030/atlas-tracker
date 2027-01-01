import {styleService,highlights} from './style.mjs';
import {namedEnhancerBreak} from './enhancers.mjs';
import {createServer} from 'node:http';
import {randomBytes} from 'node:crypto';
import {readFileSync,mkdirSync,existsSync} from 'node:fs';
import {DatabaseSync} from 'node:sqlite';
import {dirname} from 'node:path';

// Open only on explicit save or when a local history exists.
let goalCatalog;
function catalog(){
 const path=new URL('../tools/gear.json',import.meta.url);
 if(!existsSync(path))return {};
 return goalCatalog??=JSON.parse(readFileSync(path));
}
function huntCounts(kills,wins){
 return {kills,globals:wins.filter(w=>w.kind==='Global').length,hofs:wins.filter(w=>w.kind==='HoF').length,aths:wins.filter(w=>w.kind==='ATH').length}
}
export function journal(file,gear=catalog()){
 let db,defaults;
 function open(){
  if(!db){
   mkdirSync(dirname(file),{recursive:true});
   const connection=new DatabaseSync(file);
   connection.exec('PRAGMA busy_timeout=2000; CREATE TABLE IF NOT EXISTS hunts(start INTEGER PRIMARY KEY, summary TEXT NOT NULL, detail TEXT NOT NULL)');
   connection.exec('CREATE TABLE IF NOT EXISTS paused_hunt(id INTEGER PRIMARY KEY, payload TEXT NOT NULL)');
   connection.exec('CREATE TABLE IF NOT EXISTS loot_markup(item TEXT PRIMARY KEY, rate TEXT NOT NULL)');
   db=connection;
  }
  return db;
 }
 return {
  defaults(items){
   if(!items||!existsSync(file))return {};
   defaults??=new Map(open().prepare('SELECT item,rate FROM loot_markup').all().map(row=>[row.item,JSON.parse(row.rate)]));
   return Object.fromEntries(Object.keys(items).filter(key=>defaults.has(key)).map(key=>[key,defaults.get(key)]))
  },
  checkpoint(state,ui){
   if(state.end?!ui?.pendingReview:!state.pausedAt)throw Error('Pause first');
   open().prepare('INSERT OR REPLACE INTO paused_hunt VALUES(1,?)').run(JSON.stringify({state,ui}));
  },
  paused(){return existsSync(file)?JSON.parse(open().prepare('SELECT payload FROM paused_hunt WHERE id=1').get()?.payload||'null'):null},
  clearPause(){if(existsSync(file))open().exec('DELETE FROM paused_hunt')},
  goals(input,now=Date.now()){
   if(!input&&!existsSync(file))return {goals:[],skills:[]};
   const conn=open();
   conn.exec('CREATE TABLE IF NOT EXISTS skill_goals(id INTEGER PRIMARY KEY, payload TEXT NOT NULL)');
   const goals=conn.prepare('SELECT id,payload FROM skill_goals ORDER BY id').all().map(r=>({...JSON.parse(r.payload),id:r.id}));
   if(input){
    const valid=n=>Number.isFinite(n)&&n>=0&&n<=1e7;
    const g=goals.find(x=>x.id===input.id);
    if(input.op==='add'){
     const {kind,base,target}=input,name=String(input.name||'').trim();
     if(!['skill','profession'].includes(kind)||!name||name.length>150||!valid(base)||!valid(target)||target<=base||goals.length>=50||goals.some(x=>x.kind===kind&&x.name.toLowerCase()===name.toLowerCase()))throw Error('Invalid goal');
     conn.prepare('INSERT INTO skill_goals(payload) VALUES (?)').run(JSON.stringify({kind,name,base,target,since:now,checks:[]}));
    }else if(g&&input.op==='delete')conn.prepare('DELETE FROM skill_goals WHERE id=?').run(g.id);
    else if(g&&input.op==='check'&&g.kind==='profession'&&valid(input.value)){
     g.checks.push({at:now,value:input.value});
     conn.prepare('UPDATE skill_goals SET payload=? WHERE id=?').run(JSON.stringify(g),g.id);
    }else throw Error('Invalid action');
    return this.goals();
   }
   const skills=new Set(),hunts=[];
   for(const h of conn.prepare("SELECT start,json_extract(detail,'$.end') AS finish,json_extract(detail,'$.pausedMs') AS paused,json_extract(detail,'$.skills') AS gains FROM hunts ORDER BY start").iterate()){
    const amounts=new Map();
    for(const x of Object.values(JSON.parse(h.gains||'{}')||{})){
     skills.add(x.name);
     const k=x.name.toLowerCase(),a=amounts.get(k)||{points:0,unknown:0};
     a.points+=x.amount||0;a.unknown+=x.unknown||0;amounts.set(k,a);
    }
    hunts.push({...h,gains:amounts});
   }
   for(const g of goals){
    const checks=g.checks;
    delete g.checks;
    if(g.kind==='profession'){
     const name=g.name.toLowerCase(),weapon=gear.weapons?.find(w=>name===w.name.toLowerCase()+' (hit)'||name===w.name.toLowerCase()+' (damage)');
     const role=weapon?.roles?.[name.endsWith(' (hit)')?0:1]||g.name;
     g.role=Object.keys(gear.professions||{}).find(k=>k.toLowerCase()===role.toLowerCase());
     if(!g.role){g.series=checks;continue}
     const weights=gear.professions[g.role];
     g.series=[];
     let value=g.base,i=0;
     const correct=()=>{const c=checks[i++];value=c.value;g.series.push({...c,correction:true})};
     for(const h of hunts){
      if(h.start<g.since)continue;
      while(i<checks.length&&checks[i].at<=h.finish)correct();
      if(i&&checks[i-1].at>h.start)continue;
      let delta=0,unknown=0;
      for(const [skill,weight,multiplier] of weights){
       const a=h.gains.get(skill.toLowerCase());
       if(a){delta+=a.points*weight*multiplier/10000;unknown+=a.unknown}
      }
      value=+(value+delta).toFixed(12);
      g.series.push({at:h.finish,value,unknown,ms:Math.max(0,h.finish-h.start-(h.paused||0))});
     }
     while(i<checks.length)correct();
    }else{
     g.series=[];
     let value=g.base;
     for(const h of hunts)if(h.start>=g.since){
      const a=h.gains.get(g.name.toLowerCase());
      value=Math.round((value+(a?.points||0))*1e8)/1e8;
      g.series.push({at:h.finish,value,unknown:a?.unknown||0,ms:Math.max(0,h.finish-h.start-(h.paused||0))});
     }
    }
   }
   return {goals,skills:[...skills].sort()};
  },
  returns(){
   if(!existsSync(file))return [];
   const conn=open()
   const legacy=conn.prepare("SELECT json_array_length(detail,'$.kills') kills,json_extract(detail,'$.wins') wins FROM hunts WHERE start=?")
   return conn.prepare("SELECT start,json_extract(summary,'$.loot') loot,json_extract(summary,'$.adjusted') adjusted,json_extract(summary,'$.spendPED') spendPED,json_extract(summary,'$.counts') counts FROM hunts ORDER BY start").all().map(({counts,...row})=>{
    if(counts)return {...row,...JSON.parse(counts)}
    const old=legacy.get(row.start)
    return {...row,...huntCounts(old.kills,JSON.parse(old.wins||'[]'))}
   })
  },
  list(){return !existsSync(file)?[]:open().prepare('SELECT summary FROM hunts ORDER BY start DESC LIMIT 100').all().map(row=>JSON.parse(row.summary))},
  save(state,input,remember=true){
   if(!state.end||input.start!==state.start)throw Error('Finish this hunt first');
   const {start,end,loot,damage,hits,items}=state;
   const spend=Number(input.spendPED);
   if(!Number.isFinite(spend)||spend<0||spend>1e10)throw Error('Check spend');
   const rates={};let adjusted=0;
   for(const [key,item] of Object.entries(items)){
    const raw=input.rates?.[key]??100;
    if(typeof raw==='object'){
     const {mode,ped}=raw,units=Math.round(ped*10000);
     if(!['each','stack'].includes(mode)||!Number.isFinite(ped)||ped<0||ped>1e7||Math.abs(units/10000-ped)>1e-9)throw Error('Check TT plus markup');
     rates[key]={mode,ped};
     adjusted+=item.value+units*(mode==='each'?item.qty:1);
     if(!Number.isSafeInteger(adjusted))throw Error('Check markup total');
     continue
    }
    const rate=Number(raw);
    if(!Number.isFinite(rate)||rate<0||rate>1e7)throw Error('Check markup');
    if(rate!==100)rates[key]=rate;
    adjusted+=Math.round(item.value*rate/100);
   }
   const build=input.build||null;
   if(build&&(typeof build.weapon!=='string'||JSON.stringify(build).length>4096))throw Error('Check weapon');
   const summary={start,end,counts:huntCounts(state.kills?.length??0,state.wins||[]),pausedMs:state.pausedMs||0,weapons:[...new Set((input.rotation?.kits||[]).map(k=>k.weapon).filter(Boolean))],loot,damage,hits,adjusted,spendPED:spend||null,build,label:String(input.label||'').trim().slice(0,70)};
   const inc=state.combat?.incoming
   summary.blocks=inc?.partialBlocks?null:inc?.blocks??null
   summary.blockedCrits=inc?.partialBlocks?null:inc?.blockedCrits??null
   const detail=JSON.stringify({...summary,stock:state.slotState?.stock,slotState:state.slotState,kills:state.kills||[],additional:input.additional||state.additional||null,conversions:state.conversions,noLoot:state.noLoot,combat:state.combat,skills:state.skills||{},refunds:state.refunds||[],wins:state.wins||[],rotation:input.rotation,items,rates,unitsPerPED:10000});
   if(Buffer.byteLength(detail)>16000000)throw Error('Use export for this hunt');
   const conn=open();
   conn.exec('BEGIN IMMEDIATE');
   try{
    conn.prepare('INSERT OR REPLACE INTO hunts VALUES(?,?,?)').run(start,JSON.stringify(summary),detail);
    if(remember){
     const put=conn.prepare('INSERT OR REPLACE INTO loot_markup VALUES(?,?)'),clear=conn.prepare('DELETE FROM loot_markup WHERE item=?');
     for(const key of Object.keys(items)){
      if(!key.startsWith('item:')||input.rates?.[key]==null)continue;
      if(Object.hasOwn(rates,key))put.run(key,JSON.stringify(rates[key]));
      else clear.run(key)
     }
    }
    conn.exec('COMMIT');defaults=undefined
   }catch(error){conn.exec('ROLLBACK');throw error}
  },
  reprice(id,rates){
   const saved=JSON.parse(this.detail(id));
   this.save(saved,{...saved,rates},false)
  },
  detail(id){return open().prepare('SELECT detail FROM hunts WHERE start=?').get(id)?.detail},
  close(){db?.close()}
 }
}
function newCombat(){
 return {out:{hits:0,crits:0,damage:0,peak:0,critDamage:0,evades:0,dodges:0,deflects:0,misses:0},
  incoming:{blocks:0,blockedCrits:0,hits:0,crits:0,damage:0,peak:0,critDamage:0,evades:0,dodges:0,deflects:0,misses:0},
  healed:0,heals:0,deaths:0}
}
// One terminal outcome per message. A critical hit is also a landed hit.
function combatEvent(c,msg){
 const hit=/^(Critical hit\s*[-–:]\s*(?:Additional damage|Armor penetration|Armour penetration)[!.:]?\s*)?You (inflicted|took|take|received|suffered|were hit for) (\d{1,8}(?:\.\d+)?) points? of (critical )?damage[.!]?$/i.exec(msg);
 if(hit){
  const row=hit[2].toLowerCase()==='inflicted'?c.out:c.incoming,n=Number(hit[3]);
  // A zero incoming damage line is evidence of an outcome, not its cause.
  if(row===c.incoming&&n===0){
   if(row.blocks==null){row.partialBlocks=true;row.blocks=0;row.blockedCrits=0}
   row.blocks++
   if(hit[1]||hit[4])row.blockedCrits++
   return null
  }
  row.hits++;row.damage=+(row.damage+n).toFixed(6);row.peak=Math.max(row.peak,n);
  if(hit[1]||hit[4]){row.crits++;row.critDamage=+(row.critDamage+n).toFixed(6)}
  return row===c.out?n:null
 }
 const avoided=/^(?:(?:The )?target (dodged|evaded|deflected) your attack|Your attack was (dodged|evaded|deflected)|You (dodged|evaded|deflected) the attack)[.!]?$/i.exec(msg);
 if(avoided){
  const key={evaded:'evades',dodged:'dodges',deflected:'deflects'}[(avoided[1]||avoided[2]||avoided[3]).toLowerCase()];
  (avoided[3]?c.incoming:c.out)[key]++;return null
 }
 if(/^Damage deflected[.!]?$/i.test(msg))c.incoming.deflects++;
 else if(/^You missed(?: (?:the|your) target)?[.!]?$/i.test(msg))c.out.misses++;
 else if(/^You were killed by .+/i.test(msg))c.deaths++;
 else{
  const heal=/^You (?:(?:healed yourself|regenerated|restored|recovered|were healed)[,:]?\s+(?:for )?(\d+(?:\.\d+)?) points?(?: of health)?|received (\d+(?:\.\d+)?) points? of healing)[.!]?$/i.exec(msg);
  if(heal){c.healed=+(c.healed+Number(heal[1]||heal[2])).toFixed(6);c.heals++}
 }
 return null
}
export function hunt(){
 let state,pending=[],breaks=[],events=[];
 // Count outgoing outcomes only. Critical hits already contribute one damage message.
 function weaponUses(){
  const o=state.combat.out;
  return state.hits+o.evades+o.dodges+o.deflects+o.misses
 }
 // A receipt burst after outgoing damage closes one estimated encounter.
 // Hold ambiguous refunds outside the encounter ledger until matching expires.
 function encounter(receipt,time,waiting=false){
  const entry={receipt,time,hit:state.hits,uses:weaponUses(),damage:state.damage,last:state.lastHit,waiting};
  events.push(entry);drainEvents();return entry
 }
 function drainEvents(){
  while(events.length&&!events[0].waiting){
   const event=events.shift();
   if(!event.refund)closeEncounter(event)
  }
 }
 function closeEncounter({receipt,time,hit,uses,damage,last,nextHit}){
  // Keep the latest receipt burst independently of the 25-row feed and estimated kills.
  if(receipt){
   const previous=state.lastDrop;
   if(!previous||previous.through!==hit||Math.abs(time-previous.at)>2000)
    state.lastDrop={at:time,through:hit,loot:0,drops:[]};
   state.lastDrop.drops.push(receipt);
   state.lastDrop.loot+=receipt.value;
  }
  const first=state.firstHit??last;
  if(!hit)return;
  const rows=state.kills;
  let row=rows.at(-1);
  if(row?.through!==hit){
   if(row&&row.through>hit)return;
   row={through:hit,throughUses:uses,uses:uses-(row?.throughUses??row?.through??0),hits:hit-(row?.through||0),damage:+(damage-(row?.total||0)).toFixed(4),total:damage,elapsedMs:last>first?last-first:null,seconds:Math.max(1,(last-first)/1000+1),at:time,loot:0,drops:[]};
   rows.push(row);
   state.firstHit=nextHit??null;
  }
  if(Math.abs(time-row.at)>2000)return;
  if(receipt){row.loot+=receipt.value;row.drops.push(receipt)}
 }
 function book(receipt){
  const {name,qty,value}=receipt,key='item:'+name;
  const x=state.items[key]??={name,qty:0,value:0};
  x.qty+=qty;x.value+=value;state.loot+=value;
  state.recent.unshift(receipt);state.recent.length=Math.min(25,state.recent.length)
 }
 function flush(force=false,time=null){
  const now=Date.now();
  pending=pending.filter(p=>{
   const expired=force||now-p.wall>1600||(time!=null&&time-p.time>1000);
   if(!p.posted&&(expired||now-p.wall>=500)){book(p.receipt);p.posted=true}
   if(expired)p.entry.waiting=false;
   return !expired
  });
  drainEvents();
  breaks=breaks.filter(p=>!force&&now-p.wall<=1600&&(time==null||time-p.time<=1000))
 }
 function match(list,time,value){
  const i=list.findIndex(p=>value>0&&p.time===time&&p.receipt.value===value);
  if(i>=0)return list.splice(i,1)[0]
 }
 function recordBreak(msg,time,clock){
  const kind=/accuracy/i.test(msg)?'Accuracy':/damage enhancer/i.test(msg)?'Damage':'Other';
  const amount=/You received\s+([0-9]+(?:\.[0-9]+)?)\s*PED/i.exec(msg);
  const value=amount?Math.round(Number(amount[1])*10000):0;
  const left=/You have (\d+) enhancers? remaining on the item/i.exec(msg);
  if(left&&state.refunds.some(x=>x.stamp===time&&x.source===msg.slice(0,600))){return}
  const p=match(pending,time,value);
  if(p){p.entry.refund=true;p.entry.waiting=false;drainEvents()}
  if(p?.posted){
   const x=state.items['item:Shrapnel'];
   x.qty-=p.receipt.qty;x.value-=p.receipt.value;state.loot-=p.receipt.value;
   if(!x.qty)delete state.items['item:Shrapnel'];
   state.recent=state.recent.filter(x=>x!==p.receipt)
  }
  const receipt={kind,time:clock,name:'Shrapnel',value:p?.receipt.value??value,qty:p?.receipt.qty??null};
  const named=namedEnhancerBreak(msg)
  const remaining=/You have (\d+) enhancers? remaining on the item/i.exec(msg)
  Object.assign(receipt,{stamp:time,source:msg.slice(0,600),pending:'Confirm source'})
  if(named)Object.assign(receipt,named,{remaining:remaining?Number(remaining[1]):null})
  if(p&&pending.some(q=>q.time===time&&q.receipt.value===value))receipt.reviewReceipt=true
  state.refunds.push(receipt);
  if(!p&&value)breaks.push({time,wall:Date.now(),receipt})
 }
 function reset(){events=[];pending=[];breaks=[];state={lastDrop:null,kills:[],firstHit:null,lastHit:null,pausedAt:null,pausedMs:0,noLoot:0,conversions:0,combat:newCombat(),skills:{},refunds:[],wins:[],start:Date.now(),end:null,items:{},loot:0,hits:0,damage:0,seconds:[],recent:[]}}
 reset();
 function resume(){
  if(state.pausedAt!=null){state.pausedMs+=Math.max(0,Date.now()-state.pausedAt);state.pausedAt=null}
 }
 return {reset,resume,
 restore(saved){if(!saved?.pausedAt&&!saved?.end)throw Error('Invalid paused hunt');reset();state={...state,...saved}},
 pause(){if(!state.end&&state.pausedAt==null){flush(true);state.pausedAt=Date.now()}},
 win(event){if(!state.end&&state.pausedAt==null&&event.time>=state.start&&Date.parse(event.timestamp)>=Math.floor(state.start/1000)*1000&&!state.wins.some(x=>x.key===event.key))state.wins.push(event)},
 finish(){flush(true);resume();state.end??=Date.now()},read(){flush();state.weaponUses=weaponUses();return state},
 observe(line){
  if(state.end||state.pausedAt!=null)return;
  const m=/^\d{4}-\d\d-\d\d (\d\d:\d\d:\d\d) \[System\]:?\s+(?:\[\]\s*)?(.+?)\s*$/.exec(line);
  if(!m)return;
  const time=Date.parse(line.slice(0,19).replace(' ','T')+'Z');
  const msg=m[2].trim();
  if(msg.startsWith('['))return;
  flush(false,time);
  if(/\benhancers?\b/i.test(msg)&&/\b(?:broke|broken|breaks|shattered|destroyed|worn out)\b/i.test(msg)){
   recordBreak(msg,time,m[1]);return
  }
  const improved=/^Your (.{1,100}?) (?:skill )?has improved by (\d+(?:\.\d+)?)[.!]?$/i.exec(msg);
  const gain=/^You (?:have )?gained (?:(\d+(?:\.\d+)?) )?(?:experience in (?:your )?(.{1,100}?)(?: skill)?|([a-z][a-z &()'-]{1,65}))[.!]?$/i.exec(msg);
  if(gain||improved){
   const name=(improved?.[1]||gain[2]||gain[3]).trim().replace(/\s+/g,' '),amount=improved?.[2]||gain?.[1];
   const row=state.skills['skill:'+name]??={name,gains:0,amount:0,unknown:0};
   row.gains++;if(amount)row.amount=+(row.amount+Number(amount)).toFixed(8);else row.unknown++;
   return
  }
  const amount=combatEvent(state.combat,msg);
  if(amount!==null){
   state.firstHit??=time-state.pausedMs;state.lastHit=time-state.pausedMs;
   for(const p of events)if(p.hit===state.hits)p.nextHit=state.lastHit;
   state.hits++;const second=Math.floor((Date.now()-state.pausedMs)/1000);
   state.damage=state.combat.out.damage;
   if(state.seconds.at(-1)?.[0]===second)state.seconds.at(-1)[1]+=amount;
   else state.seconds.push([second,amount]);
   if(state.seconds.length>60)state.seconds.shift();
   return}
  if(/^(?:No loot|(?:The )?.{1,150} carried no loot)[.!]?$/i.test(msg)){state.noLoot++;encounter(null,time);return}
  const item=/^You received\s+(.{1,190}?)\s+Value:\s*(\d{1,9}(?:\.\d{1,4})?)\s*PED[.!]?$/i.exec(msg);
  if(!item||item[1].startsWith('enhancer '))return;
  const parts=/^(.+?)\s+x\s*(?:\((\d{1,10})\)|(\d{1,10}))$/i.exec(item[1]);
  let name=(parts?.[1]||item[1]).trim().replace(/^"(.+)"$/,'$1').replace(/^\[(.+)\]$/,'$1');
  const qty=parts?Number(parts[2]||parts[3]):1,printed=Math.round(Number(item[2])*10000);
  const places=item[2].split('.')[1]?.length||0;
  // Only reconcile explicit Shrapnel quantities compatible with rounding or truncation at the displayed precision.
  const scale=10**(4-places),known=!!parts&&/^Shrapnel$/i.test(name)&&(Math.floor(qty/scale)*scale===printed||Math.round(qty/scale)*scale===printed)
  const value=known?qty:printed;
  if(!name||!qty)return;
  if(/^Universal Ammo$/i.test(name)){state.conversions+=value;return}
  if(/^Shrapnel$/i.test(name))name='Shrapnel';
  const receipt={time:m[1],name,qty,value,places:known?4:places};
  if(known&&printed!==value)receipt.displayed=printed
  if(name==='Shrapnel'){
   const p=match(breaks,time,value);
   if(p)Object.assign(p.receipt,receipt);
   else if(state.refunds.some(x=>x.stamp===time&&x.value===value&&x.qty!=null)){
    for(const x of state.refunds)if(x.stamp===time&&x.value===value)x.reviewReceipt=true
    pending.push({time,wall:Date.now(),receipt,entry:encounter(receipt,time,true)})
   }
   else pending.push({time,wall:Date.now(),receipt,entry:encounter(receipt,time,true)});
   return
  }
  book(receipt);encounter(receipt,time)
 }}
}
export async function dashboard(session,status,historyFile,alerts=highlights(),player=null,drain=async()=>{}){
 const styles=styleService(historyFile,alerts);
 const path='/'+randomBytes(24).toString('hex')+'/';
 const html=readFileSync(new URL('../tools/hunt.html',import.meta.url),'utf8').replace('<!--PLAYER-->',()=>player?.html||'');
 const history=historyFile?journal(historyFile):null;
 const server=createServer(async(req,res)=>{
  res.setHeader('Cache-Control','no-store');
  res.setHeader('Referrer-Policy','no-referrer');
  res.setHeader('Content-Security-Policy',"default-src 'none'; img-src 'self' blob:; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'");
  const host='127.0.0.1:'+server.address().port;
  if(req.headers.host!==host||!req.url.startsWith(path)){res.writeHead(404);return res.end()}
  const op=req.url.slice(path.length);
  if(op==='slots'&&player?.ledger&&req.method==='POST'&&req.headers.origin==='http://'+host&&req.headers['content-type']==='application/json'){
   try{
    const chunks=[];let n=0
    for await(const x of req){n+=x.length;if(n>64000)throw Error();chunks.push(x)}
    const cmd=JSON.parse(Buffer.concat(chunks).toString());const view=await player.ledger.act(cmd);if(['resolve','stock'].includes(cmd.op)&&session.read().end){const p=history.paused();if(p?.state.start===session.read().start)history.checkpoint(session.read(),p.ui)}if(['save','move','stock'].includes(cmd.op))player.slots.store(player.ledger.book);return res.end(JSON.stringify(view))
   }catch{res.writeHead(409);return res.end('{}')}
  }
  if(player&&history&&op==='paused'&&req.method==='GET'){
   try{
    const p=history.paused();
    res.setHeader('Content-Type','application/json');
    return res.end(JSON.stringify(p?{start:p.state.start,label:p.ui?.label,at:p.state.end||p.state.pausedAt,finished:!!p.state.end,loot:p.state.loot}:null));
   }catch{res.writeHead(500);return res.end('{}')}
  }
  if(player&&['load-stock','profiles','preferences','log-check','browse','start','coverage'].includes(op))return player.route(op,req,res,host,history);
  if(['style','personal','panel','library'].includes(op))return styles.route(op,req,res,host,path);
  if(history&&op==='history-returns'&&req.method==='GET'){
   try{res.setHeader('Content-Type','application/json');return res.end(JSON.stringify(history.returns()))}
   catch{res.writeHead(500);return res.end()}
  }
  if(history&&op==='goals'){
   res.setHeader('Content-Type','application/json');
   try{
    if(req.method==='GET')return res.end(JSON.stringify(history.goals()));
    if(req.method!=='POST'||req.headers.origin!=='http://'+host||req.headers['content-type']!=='application/json'){res.writeHead(403);return res.end('{}')}
    const parts=[];let n=0;
    for await(const b of req){if((n+=b.length)>2048)throw Error();parts.push(b)}
    return res.end(JSON.stringify(history.goals(JSON.parse(Buffer.concat(parts).toString()))));
   }catch{res.writeHead(400);return res.end('{}')}
  }
  if(history&&(op==='history'||/^history\/\d+$/.test(op))){
   res.setHeader('Content-Type','application/json');
   try{
    if(req.method==='GET'&&op!=='history'){
     const detail=history.detail(Number(op.slice(8)));
     if(!detail)res.statusCode=404;
     return res.end(detail||'{}');
    }
    if(req.method==='POST'&&req.headers.origin==='http://'+host&&req.headers['content-type']==='application/json'){
     const chunks=[];let n=0;
     for await(const b of req){n+=b.length;if(n>150000)throw Error('Invalid size');chunks.push(b)}
     const input=JSON.parse(Buffer.concat(chunks).toString());
     if(op==='history'){
      const state=session.read(),p=history.paused()
      if(p?.state.end&&state.start!==p.state.start)throw Error('Wrong hunt')
      history.save(state,input)
      if(p?.state.end)history.clearPause()
     }
     else history.reprice(Number(op.slice(8)),input.rates);
    }else if(req.method!=='GET'){res.statusCode=403;return res.end('{}')}
    return res.end(JSON.stringify(history.list()))
   }catch{res.statusCode=400;return res.end('{}')}
  }
  if(req.method==='GET'&&op==='frontier'){
   const asset=new URL('../tools/atlas-flight.png',import.meta.url);
   res.writeHead(200,{'Content-Type':'image/png'});
   return res.end(readFileSync(asset));
  }
  if(req.method==='GET'&&op==='logo'){
   try{const img=readFileSync(new URL('../tools/atlas-logo-v4.png',import.meta.url));res.writeHead(200,{'Content-Type':'image/png'});return res.end(img)}
   catch{res.writeHead(404);return res.end()}
  }
  if(req.method==='GET'&&op==='rotation.js'){
   res.writeHead(200,{'Content-Type':'text/javascript'});
   return res.end(readFileSync(new URL('../tools/rotation.js',import.meta.url)));
  }
  if(req.method==='GET'&&op==='gear'){
   try{const b=readFileSync(new URL('../tools/gear.json',import.meta.url));res.writeHead(200,{'Content-Type':'application/json'});return res.end(b)}
   catch{res.writeHead(404);return res.end()}
  }
  if(req.method==='GET'&&!op){res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'});return res.end(html)}
  if(req.method==='POST'&&req.headers.origin==='http://'+host&&['finish','reset','pause','resume','discard'].includes(op)){
   try{
    let ui={};
    if((op==='pause'||op==='finish')&&player&&history){
     let size=0;const chunks=[];
     for await(const b of req){size+=b.length;if(size>2000000)throw Error();chunks.push(b)}
     if(size)ui=JSON.parse(Buffer.concat(chunks).toString());
    }
    if(player&&history&&op==='finish'&&ui.pendingReview&&ui.start!==session.read().start)throw Error('Stale hunt')
    if(player&&history&&session.read().end&&['pause','resume','finish'].includes(op))throw Error('Already finished')
    const pending=player&&history&&history.paused()
    if(pending?.state.end&&!['discard'].includes(op))throw Error('Review pending')
    await drain(op);
    if(op==='discard')session.reset();else if(!player?.ledger||op==='reset')session[op]();
    if(player&&history){
     if(op==='pause'||op==='finish'&&ui.pendingReview)history.checkpoint(session.read(),ui);
     else history.clearPause();
    }
   }catch{res.writeHead(503);return res.end('{}')}
  }
  else if(req.method!=='GET'||op!=='state'){res.writeHead(403);return res.end()}
  res.writeHead(200,{'Content-Type':'application/json'});  const current=session.read();
  let lootDefaults;
  try{if(history)lootDefaults=history.defaults(current.items)}catch{lootDefaults=null}
  res.end(JSON.stringify({...current,slotState:undefined,...status(),highlights:alerts.read(),lootDefaults}))
 });
 server.on('close',()=>{styles.stop();history?.close()});
 await new Promise((ok,fail)=>server.once('error',fail).listen(0,'127.0.0.1',ok));
 return {server,url:'http://127.0.0.1:'+server.address().port+path}
}
