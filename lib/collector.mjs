import { open, stat } from 'node:fs/promises';
import { resolve, extname, basename, isAbsolute } from 'node:path';
import { randomUUID, createHash } from 'node:crypto';
import { parseLog } from './domain.mjs';

const identity = s => `${s.dev}:${s.ino}:${s.birthtimeMs}`;
const digest = buffer => createHash('sha256').update(buffer).digest('hex');

// Read-only local file follower. It never writes to the game or stores raw chat.
export class Collector {
  constructor(store,{pollMs=1000,automatic=true}={}){
    this.store=store;this.state=store.collectorState();if(this.state&&!this.state.broadcastTimeFixed){
      this.state.lastBroadcast=store.db.prepare("SELECT timestamp FROM events e WHERE EXISTS (SELECT 1 FROM collector_observations o WHERE o.event_id=e.id AND collector_id=?) ORDER BY timestamp DESC,id DESC LIMIT 1").get(this.state.id)?.timestamp||null;
      this.state.broadcastTimeFixed=true;store.saveCollectorState(this.state)
    }
    this.pending=null;this.error='';this.checked=null;this.epoch=0;
    if(automatic){this.timer=setInterval(()=>this.poll(),pollMs);this.timer.unref();}
  }
  async setRegion(region){
    await this.pending;
    if(this.state){this.state={...this.state,region,regionSince:Date.now()};this.store.saveCollectorState(this.state)}
  }
  status(){const s=this.state;return {region:s?.region||"Unknown",regionSince:s?.regionSince||0,modified:this.modified,configured:!!s,enabled:!!s?.enabled,file:s?basename(s.path):null,label:s?.label||'Atlas collector',lastCheck:this.checked,lastBroadcast:s?.lastBroadcast||null,observed:s?.observed||0,ignored:s?.ignored||0,error:this.error||null,offset:s?.offset||0};}
  async configure({path,label='Atlas collector',readExisting=false,liveOnly=false}){
    if(typeof path!=='string'||!isAbsolute(path)||!['.log','.txt'].includes(extname(path).toLowerCase()))throw new Error('Choose an absolute path to the game-written .log or .txt file.');
    if(typeof label!=='string'||!label.trim()||label.length>80)throw new Error('Use a collector label between 1 and 80 characters.');
    const file=resolve(path),s=await stat(file);if(!s.isFile())throw new Error('Choose a regular log file.');
    this.epoch++;await this.pending;
    const old=this.state;
    // Reconnecting the same file resumes the saved checkpoint by default.
    const resume=!liveOnly&&old?.path===file&&old.identity===identity(s)&&old.offset<=s.size&&!readExisting;
    this.state=resume?{...old,enabled:true,label:label.trim()}:{id:old?.id||randomUUID(),path:file,label:label.trim(),enabled:true,identity:identity(s),offset:readExisting?0:s.size,generation:(old?.generation||0)+1,observed:old?.observed||0,ignored:old?.ignored||0,skip:false};
    if(!resume)await this.anchor(this.state);this.store.saveCollectorState(this.state);this.error='';await this.poll();return this.status();
  }
  async stop(){this.epoch++;await this.pending;if(this.state){this.state={...this.state,enabled:false};this.store.saveCollectorState(this.state);}return this.status();}
  async anchor(s,handle){
    const file=handle||await open(s.path,'r');
    try{const length=Math.min(128,s.offset),b=Buffer.alloc(length);await file.read(b,0,length,s.offset-length);s.anchor=digest(b);}
    finally{if(!handle)await file.close();}
  }
  async poll(){
    if(this.pending)return this.pending;
    if(!this.state?.enabled)return;
    const epoch=this.epoch;
    this.pending=this.read(epoch).catch(error=>{this.error=error.code==='ENOENT'?'Log file not found. Waiting for it to return.':error.code==='EACCES'?'The log file could not be read.':`Collection paused by a read error (${error.code||'unknown'}).`;}).finally(()=>{this.pending=null;});
    return this.pending;
  }
  // Drain complete records already waiting at a hunt boundary. Never chase ongoing writes.
  async drain(){
    if(this.pending)await this.pending;
    const target=await this.poll();
    while(target && this.state.generation===target.generation && this.state.offset<target.size){
      const offset=this.state.offset;
      if(!await this.poll() || this.state.offset<=offset)break;
    }
  }
  async read(epoch){
    const previous=this.state;if(!previous?.enabled)return;
    const file=await open(previous.path,'r');
    try{
      const s=await file.stat();if(!s.isFile())throw new Error('Not a file');
      this.modified=s.mtime.toISOString();let next={...previous};
      const probeLength=Math.min(128,next.offset),probe=Buffer.alloc(probeLength);
      if(s.size>=next.offset)await file.read(probe,0,probeLength,next.offset-probeLength);
      if(next.identity!==identity(s)||s.size<next.offset||(next.anchor&&s.size>=next.offset&&digest(probe)!==next.anchor))next={...next,identity:identity(s),offset:0,generation:next.generation+1,skip:false};
      const system=[],listings=[],kills=[];
      const amount=Math.min(1024*1024,s.size-next.offset);
      if(amount<=0){if(epoch===this.epoch){this.checked=new Date().toISOString();this.error='';}return;}
      const buffer=Buffer.alloc(amount),{bytesRead}=await file.read(buffer,0,amount,next.offset),chunk=buffer.subarray(0,bytesRead);
      const last=chunk.lastIndexOf(10);
      let consumed=last+1,events=[],ignored=0;
      if(last>=0){

        let complete=chunk.subarray(0,consumed);
        if(next.skip){const first=complete.indexOf(10);complete=complete.subarray(first+1);next.skip=false;}
        // Bound individual lines before parsing; unsupported and private text is discarded.
        let offset=next.offset+consumed-complete.length;for(const line of complete.toString('utf8').split('\n')){
          const meta={offset,generation:next.generation};offset+=Buffer.byteLength(line)+1;if(line.length>65536){ignored++;continue;}
          if(this.store.observeSystem&&/^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d \[System\]/.test(line))system.push({line,meta});
          if(this.store.observeKill){const k=parsePublicKill(line);if(k)kills.push(k)}
          if(this.store.observeTrade&&line.length<850){
            const m=/^(\d{4}-\d\d-\d\d) (\d\d:\d\d:\d\d) \[(#(?:trade|cyrene-trade|monriatrade|calytrade|arktrade|cyrenetrade|nitrade|rocktrading|toulan_trade))\] \[([^\]\r\n]{1,100})\] (.{1,600})\r?$/i.exec(line);
            if(m&&m[5].trim())listings.push({timestamp:m[1]+'T'+m[2]+'Z',channel:m[3].toLowerCase(),actor:m[4].trim(),message:m[5].trim()});
          }
          const parsed=parseLog(line);events.push(...parsed.events);ignored+=parsed.ignored;
        }
      }else if(bytesRead>65536){consumed=bytesRead;ignored=next.skip?0:1;next.skip=true;}
      if(!consumed)return; // A partial line is reread from its start on the next poll.
      next.offset+=consumed;next.observed+=events.length;next.ignored+=ignored;
      if(events.length)next.lastBroadcast=events.at(-1).timestamp;
      await this.anchor(next,file);
      if(epoch!==this.epoch)return;
      this.store.collect(events,next);this.state=next;
      for(const x of system)this.store.observeSystem(x.line,x.meta);
      for(const row of kills)this.store.observeKill(row);
      for(const row of listings)this.store.observeTrade(row);
      this.checked=new Date().toISOString();this.error='';
      return {size:s.size,generation:next.generation};
    }finally{await file.close();}
  }
  async close(){clearInterval(this.timer);this.epoch++;await this.pending;}
}

export function parsePublicKill(line){
  if(line.length>640||!line.includes(' killed '))return null;
  const m=/^(\d{4}-\d\d-\d\d) (\d\d:\d\d:\d\d) \[(?:System|Local)\] \[\] ([^<>\x00-\x1f]{1,100}?) killed ([^<>\x00-\x1f]{1,100}?) using an? ([^<>\x00-\x1f]{1,240})\r?$/.exec(line);
  if(!m)return null;
  const parts=m.slice(3).map(v=>v.trim().replace(/^\[(.*)\]$/,'$1').trim());
  if(parts.some(v=>!v||/[\[\]]/.test(v)||v.startsWith('a creature')))return null;
  const [attacker,defender,weapon]=parts;
  return {timestamp:m[1]+'T'+m[2]+'Z',attacker,defender,weapon};
}
