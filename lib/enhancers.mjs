// Display wrappers and typographical whitespace vary between game chat and catalog.
// Keep the full item identity, including variant/suffix; never match prefixes or fuzzy names.
export function unwrapEnhancerName(raw){
 let name=typeof raw==='string'?raw.trim().normalize('NFC'):'';
 for(let i=0;i<2;i++){
  if((name.startsWith('[')&&name.endsWith(']'))||(name.startsWith('"')&&name.endsWith('"'))||(name.startsWith('“')&&name.endsWith('”')))name=name.slice(1,-1).trim();
  else break;
 }
 return name;
}
export function enhancerItemKey(raw){
 return unwrapEnhancerName(raw).replace(/[’‘]/g,"'").replace(/[‐‑‒–—−]/g,'-').replace(/\s+/g,' ').replace(/\s*([,&-])\s*/g,'$1').toLowerCase();
}
export function namedEnhancerBreak(msg){
 const named=/^Your enhancer (.{1,140}?) on your (.{1,180}?) broke\b/i.exec(msg);
 if(!named)return null;
 const descriptor=unwrapEnhancerName(named[1]).replace(/\s+/g,' ');
 // Current game chat: T2 Weapon Damage Enhancer. Earlier recorded formats use Weapon Damage Enhancer II.
 const prefix=/^T(10|[1-9]) (Weapon|Armor) (Damage|Accuracy|Economy|Range|Skill Modification|Defense|Defence|Durability) Enhancer$/i.exec(descriptor);
 const trailing=/^(Weapon|Armor) (Damage|Accuracy|Economy|Range|Skill Modification|Defense|Defence|Durability) Enhancer (10|[1-9]|VIII|VII|VI|IV|IX|III|II|I|V|X)$/i.exec(descriptor);
 const item=unwrapEnhancerName(named[2]);
 if((!prefix&&!trailing)||!item)return null;
 const [family,type,tier]=prefix?[prefix[2],prefix[3],prefix[1]]:trailing.slice(1);
 return {family:/^weapon$/i.test(family)?'Weapon':'Armor',kind:type.toLowerCase().replace('defence','defense').replace(/\b\w/g,c=>c.toUpperCase()),tier:Number(tier)||' I II III IV V VI VII VIII IX X'.split(' ').indexOf(tier.toUpperCase()),item};
}
