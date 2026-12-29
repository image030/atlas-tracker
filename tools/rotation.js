// Only a single direct weapon can use the estimated hit count.
function isDotKit(k){return !!k.dot||/arson|damage over time/i.test(k.weapon||'')}
function mixedDamage(run){return !!run.mixedDamage||run.kits.some(isDotKit)}
function directCount(run,hits){
 const k=run.kits[0];
 return Number.isInteger(hits)&&run.kits.length===1&&!run.timed&&!mixedDamage(run)&&k.count==null&&!run.intervals.length
}
function rotationTotals(run, now,attempts) {
 const rows=run.kits.map(k=>({kit:k,ms:0,expected:0,uses:0,ped:0}));
 for(const s of mixedDamage(run)?[]:run.intervals){
  const row=rows[s.index], k=row.kit;
  const end=s.end??now, ms=Math.max(0,end-s.start);
  row.ms+=ms;
  const cuts=[s.start,...run.pills.flatMap(p=>[p.start,p.end]).filter(t=>t>s.start&&t<end).sort((a,b)=>a-b),end];
  for(let i=1;i<cuts.length;i++){
   const reload=projected(k,run.pills,cuts[i-1],{reload:s.petReload||0}).reload;
   row.expected+=k.rate*Math.max(0,cuts[i]-cuts[i-1])*(1+reload/100)/60000
  }
 }
 let total=run.extra+(run.healCost||0)+run.pills.reduce((n,p)=>n+p.cost,0);
 for(const row of rows){
  const k=row.kit;
  row.uses=mixedDamage(run)?(k.count??0):directCount(run,attempts)?attempts:k.count??(Math.round(row.expected)+(k.prior||0));
  row.ped=row.uses*k.pec/100;
  total+=row.ped;
 }
 if(typeof data!=='undefined'&&data?.slotView&&run.kits[0]?.slotTag){
 const t=data.slotView.totals
 total-=rows.reduce((n,r)=>n+r.ped,0)
 rows[0].uses=t.rows.reduce((n,r)=>n+r.uses,0);rows[0].ped=t.knownWeaponPED
 total+=t.knownWeaponPED
}
return {rows,total:Number(total.toFixed(6))};
}
function petEffect(name,e){
 const value=e?.value||0;
 const r={damage:0,critical:0,description:'No combat passive selected.'};
 if(!e)return r;
 r.description=e.name+(e.value!=null?' '+value+(e.unit||''):'')+(e.description?' · '+e.description:'');
 if(e.name==='Reload Speed Increased')r.reload=value;
 else if(e.name==='Critical Chance Added')r.chance=value;
 else if(e.name==='Damage Done Increased'){
  r.damage=value;
  r.description='+'+value+'% damage';
  if(name==='Epic Jellyworm')r.description+=' · Power Up V'+(value-1)+(value>2?' · +'+(value===4?15:10)+'% incoming damage':'')+' · Lose 5% max HP every 5s';
 }else if(e.name==='Critical Damage Added'){
  r.critical=value;r.description='+'+value+'% critical damage only';
 }else if(e.name==='Electrotherapy')r.description='+50% healing received · Lose 20% max HP every 10s';
 else if(e.name==='Damage Taken Decreased')r.description='−'+value+'% incoming damage';
 else if(e.name==='Critical Damage Taken Decreased')r.description='−'+value+'% incoming critical damage';
 return r
}
function expectedHit(max,hit,bonus,chance,crit,effect){
 const damage=max*(1+(bonus+effect.damage)/100);
 const avg=damage*hit/100*(.75+chance/100*(1+(crit+effect.critical)/100));
 return {damage,avg}
}
if(typeof module!=='undefined')module.exports={rotationTotals,petEffect,expectedHit};

function modifiers(parts,melee=false){
 const result={reload:0,critChance:0,critBonus:0,bonus:0,steal:0};
 for(const part of parts)for(const e of part?.effects||[]){
  const key=melee&&e.name==='Melee Attack Speed'?'reload':{'Reload Speed Increased':'reload','Critical Chance Added':'critChance','Critical Damage Added':'critBonus','Damage Done Increased':'bonus','Lifesteal Added':'steal'}[e.name];
  const value=parseFloat(e.value);
  if(key&&Number.isFinite(value))result[key]+=e.negative?-Math.abs(value):value
 }
 return result
}
function activateBuff(run,slot,item,t){
 for(const p of run.pills)if(p.slot===slot&&p.end>t){p.end=t;p.cancelled=true}
 if(item)run.pills.push({slot,name:item.name,start:t,end:t+item.seconds*1000,cost:0,...modifiers([item])})
}
// https://api.entropianexus.com/effects · item, action, overall bonus ceilings (%).
const caps={reload:[15,20,30],critChance:[5,4,10],critBonus:[100,60,350],steal:[10,15,20]};
function armorTier(set,count){
 if(!set)return;
 const chosen=new Map();
 for(const effect of set.effects){
  const m=/^(\d+) pieces? · (.+)$/.exec(effect.name),threshold=m?Number(m[1]):7,name=m?m[2]:effect.name;
  if(count>=threshold&&threshold>(chosen.get(name)?.threshold||0))chosen.set(name,{...effect,name,threshold})
 }
 return {name:set.name+' ('+count+' pieces)',effects:[...chosen.values()],label:chosen.size?'':set.effects.length?'No bonus at this count':'No set bonus recorded'}
}
function projected(k,pills,t,pet={}){
 const item={reload:(k.reload||0)+(pet.reload||0),critChance:Math.max(0,(k.critChance??2)-2)+(pet.chance||0),critBonus:(k.critBonus||0)+(pet.critical||0),steal:k.steal||0};
 const action={reload:0,critChance:0,critBonus:0,steal:0};
 let bonus=(k.bonus||0)+(pet.damage||0);
 for(const p of pills)if(p.start<=t&&t<p.end){
  bonus+=p.bonus||0;
  for(const key of Object.keys(caps))action[key]+=p[key]||0
 }
 const applied={};
 for(const [key,[gearLimit,actionLimit,total]] of Object.entries(caps)){
  applied[key]=Math.min(total,Math.min(gearLimit,item[key])+Math.min(actionLimit,action[key]))
 }
 const critChance=2+applied.critChance,critical=applied.critBonus+(k.specialCrit||0);
 const {avg,damage}=expectedHit(k.maxBase,k.hitRate,bonus,critChance,critical,{damage:0,critical:0});
 const rate=k.rate*(1+applied.reload/100);
 return {avg,damage,rate,dps:avg*rate/60,critChance,critBonus:critical,reload:applied.reload,bonus,applied,item,action}
}

function chipStatus(chip,cast,now){
 if(!cast||cast.cancelled||now<cast.start||now>=cast.end)return null;
 if(chip.label)return {label:chip.label,next:Math.ceil((cast.end-now)/1000)};
 const period=chip.stackSeconds*1000;
 const remaining=cast.end-now,stacks=Math.ceil(remaining/period);
 return {stacks,bonus:stacks*chip.perStack,next:Math.ceil((remaining-(stacks-1)*period)/1000)}
}

function reviewTotals(base,repair,other,lines){
 const values=lines.map(x=>x.include?x.qty*x.unit*x.markup/100-x.refund:0);
 return {values,total:+(base+repair+other+values.reduce((a,b)=>a+b,0)).toFixed(6)};
}
function killPrice(k,rotation){
 if(!rotation?.kits?.length||!rotation.intervals||rotation.kits[0].unpriced||rotation.kits[0].manualWeapon||rotation.kits[0].missingFocus||!directCount(rotation,k.hits)||!(rotation.kits[0].pec>0))return null;
 return +(rotation.kits[0].pec*(k.uses??k.hits)/100).toFixed(6);
}
if(typeof module!=='undefined')Object.assign(module.exports,{reviewTotals,killPrice});
