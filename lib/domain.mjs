export function units(value) {
  const text = String(value).trim();
  if (!/^\d{1,10}(?:\.\d{1,4})?$/.test(text)) throw new Error('Use a positive PED amount with up to four decimal places.');
  const [whole, fraction = ''] = text.split('.');
  return Number(whole) * 10000 + Number(fraction.padEnd(4, '0'));
}

export const ped = value => value / 10000;
export const slug = text => String(text).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');

// Channel matching is deliberate: free-form local/team/private text is not a trusted broadcast.
export function parseLogLine(line) {
  const header = /^(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2}:\d{2})(?:\.\d+)?\s+\[([^\]]+)\]\s*:?\s*(.+)$/.exec(line.trim());
  if (!header) return null;
  const [, date, clock, channel, raw] = header;
  if(raw.length>1024||/^\[(?!\])/.test(raw))return null;
  const message=raw.replace(/^\[\]\s*/,'').replaceAll('&apos;',"'").replaceAll('&quot;','"').replaceAll('&amp;','&');
  if (!['globals', 'global'].includes(channel.toLowerCase())) return null;
  const timestamp = `${date}T${clock}Z`;
  const instant = new Date(timestamp);
  if (!Number.isFinite(instant.getTime()) || instant.toISOString().slice(0, 19) !== timestamp.slice(0, 19)) return null;
  const first=/^(.+?) is the first colonist to (?:discover (.+?)|reach tier (\d+) for (.+?))(?:\. Item discovered in (.+?))?!((?: A record.*)?)$/i.exec(message);
  if(first){
    const [,actor,item,tier,gear,,suffix]=first;
    return {timestamp,activity:tier?'Tier '+tier:'Discovery',actor,target:item||gear,value:0,hof:/hall of fame/i.test(suffix),ath:/all.?time high/i.test(suffix),team:/^team\s/i.test(actor)};
  }
  const streak=/^(.+?) defeated (\d+) others (?:in a row before succumbing|as a ([^!]+))!(.*)$/.exec(message);
  if(streak)return {timestamp,activity:'PvP',actor:streak[1],target:streak[2]+' consecutive defeats'+(streak[3]?' as '+streak[3].trim():''),value:0,hof:/hall of fame/i.test(streak[4]),ath:/all.?time high/i.test(streak[4]),team:false};
  const patterns = [
    ['Rare', /^(.+?) has found a rare item \((.+)\) (?:with a value of|worth) ([\d ,.]+) PE[DC](.*)$/i],
    ['Fishing', /^(.+?) caught a fish \((.+)\) (?:with a value of|worth) ([\d ,.]+) PE[DC](.*)$/i],
    ['Exploration', /^(.+?) examined (.+?) and found something with a value of ([\d ,.]+) PE[DC](.*)$/i],
    ['Hunting', /^(.+?) killed a creature \((.*)\) (?:with a value of|and found loot with a value of|worth) ([\d ,.]+) PE[DC](.*)$/i],
    ['Mining', /^(.+?) found a deposit \((.+)\) (?:with a value of|worth) ([\d ,.]+) PE[DC](.*)$/i],
    ['Crafting', /^(.+?) (?:manufactured|constructed) an item \((.+)\) (?:with a value of|worth) ([\d ,.]+) PE[DC](.*)$/i],
  ];
  for (const [activity, pattern] of patterns) {
    const m = pattern.exec(message);
    if (!m) continue;
    const [, actor, target, amount, suffix = ''] = m;
    const value = units(amount.replace(/[ ,]/g, '')) / (/ PEC\b/i.test(message.slice(0,message.length-suffix.length))?100:1);
    if ((value <= 0 && activity!=='Rare') || actor.length > 200 || target.length > 240) return null;
    return { timestamp, activity, actor: actor.trim(), target: target.trim()||'Unnamed creature', value, hof: /hall of fame/i.test(suffix), ath: /all.?time high/i.test(suffix), team: /^team\s|^\(shared loot\)/i.test(actor) };
  }
  return null;
}

export function parseLog(text) {
  const lines = text.split(/\r?\n/);
  const events = [];
  let ignored = 0;
  for (const line of lines) {
    try { const event = parseLogLine(line); if (event) events.push(event); else if (line.trim()) ignored++; }
    catch { ignored++; }
  }
  return { events, ignored, lines: lines.filter(x => x.trim()).length };
}

export function validateEntity(input) {
  const categories = ['Creature', 'Item', 'Location', 'Mission', 'Blueprint', 'Equipment', 'Guide', 'Skill', 'Profession'];
  if (!input || typeof input !== 'object') throw new Error('An entry is required.');
  const name = String(input.name || '').trim();
  const planet = String(input.planet || '').trim();
  const category = String(input.category || '');
  const description = String(input.description || '').trim();
  if (!name || name.length > 160 || !planet || planet.length > 80 || !categories.includes(category) || description.length > 5000) throw new Error('Check name, planet, category and description.');
  let source = String(input.source || '').trim();
  if (source) { const url = new URL(source); if (!['http:', 'https:'].includes(url.protocol)) throw new Error('Source must be an HTTP or HTTPS link.'); source = url.href; }
  const result = { name, planet, category, description, source, sourceName: String(input.sourceName || 'Local contribution').slice(0, 160), status: 'Community entry', fields: {} };
  if (input.fields !== undefined && (!input.fields || typeof input.fields !== 'object' || Array.isArray(input.fields))) throw new Error('Entry fields must be an object.');
  for (const [key, value] of Object.entries(input.fields || {})) {
    if (!key.length || key.length > 128 || /[\u0000-\u001f\u007f]/.test(key) || !['string', 'number', 'boolean'].includes(typeof value) || String(value).length > 1000 || (typeof value === 'number' && !Number.isFinite(value))) throw new Error('Invalid entry field.');
    result.fields[key] = value;
  }
  if (input.coordinates) {
    const { x, y, z = 0 } = input.coordinates;
    if (![x, y, z].every(v => typeof v === 'number' && Number.isFinite(v) && Math.abs(v) <= 1e7)) throw new Error('Invalid waypoint coordinates.');
    result.coordinates = input.coordinates.z === undefined ? { x, y } : { x, y, z };
  }
  if (input.cooldownHours !== undefined) {
    const hours = Number(input.cooldownHours);
    if (!Number.isFinite(hours) || hours <= 0 || hours > 8760) throw new Error('Cooldown must be between 0 and 8,760 hours.');
    result.cooldownHours = hours;
  }
  return result;
}

export function calculate({ tt, markup, fee = '0', mode = 'percent' }) {
  const base = units(tt), fees = units(fee);
  const mu = units(markup);
  const price = mode === 'absolute' ? base + mu : Math.round(base * (mu / 1000000));
  if (!Number.isSafeInteger(price) || price > 1e14) throw new Error('Calculation exceeds the supported amount.');
  return { base, price, premium: price - base, fees, net: price - fees };
}
