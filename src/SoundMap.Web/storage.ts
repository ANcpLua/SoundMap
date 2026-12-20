export type Snapshot={id:string;savedAt:string;result:Record<string,any>};
let memory:Snapshot[]=[];
let memoryOnly=false;
export let storageWarning='';
const MAX=100;
function validateItem(item:any):asserts item is Snapshot {
 if(!item || typeof item.id!=='string'||!item.id||item.id.length>100||typeof item.savedAt!=='string'||!Number.isFinite(Date.parse(item.savedAt)))throw Error('[invalid-snapshot] Invalid snapshot identity or date. Nothing was changed.');
 const r=item.result;
 if(!r||r.schemaVersion!==1||r.status!=='ready'||typeof r.originalText!=='string'||typeof r.engineIpa!=='string'||typeof r.cue!=='string'||!Array.isArray(r.units)||!Array.isArray(r.cueSegments)||!Array.isArray(r.warnings)||!Array.isArray(r.explanations)||typeof r.packVersions!=='object'||!r.packVersions||typeof r.engineVersion!=='string'||!['en','de'].includes(r.readerLanguage))throw Error('[invalid-snapshot] Invalid or future snapshot schema.');
 if([...r.originalText].length>200||[...r.engineIpa].length>20000||!['ru','en-US','de-DE','ar','zh-CN','ipa'].includes(r.sourceLanguage))throw Error('[invalid-snapshot] Invalid snapshot content.');
 for(const x of r.cueSegments)if(!x||typeof x.ipa!=='string'||typeof x.text!=='string'||!Array.isArray(x.instructions)||x.instructions.some((a:any)=>typeof a!=='string')||!Array.isArray(x.lossNotes)||x.lossNotes.some((a:any)=>typeof a!=='string'))throw Error('[invalid-snapshot] Invalid cue segment.');
 for(const x of r.explanations)if(!x||typeof x.text!=='string'||typeof x.ipa!=='string'||typeof x.evidenceType!=='string')throw Error('[invalid-snapshot] Invalid explanation.');
 if(typeof r.audioAvailable!=='boolean'||typeof r.groupingNote!=='string'||!Array.isArray(r.sourceReferences)||r.sourceReferences.some((s:any)=>typeof s!=='string'||!/^https?:\/\//.test(s))||Object.values(r.packVersions).some(v=>typeof v!=='string'))throw Error('[invalid-snapshot] Invalid provenance or capability fields.');
 if(r.warnings.some((x:any)=>typeof x!=='string')||typeof r.interpretedText!=='string')throw Error('[invalid-snapshot] Invalid snapshot text.');
}
async function database():Promise<IDBDatabase>{return new Promise((resolve,reject)=>{const request=indexedDB.open('soundmap-v1',1);request.onupgradeneeded=()=>request.result.createObjectStore('snapshots',{keyPath:'id'});request.onsuccess=()=>resolve(request.result);request.onerror=()=>reject(request.error);request.onblocked=()=>reject(Error('Database is blocked.'));});}
function fallback(){memoryOnly=true;storageWarning='Local storage is unavailable. Results remain in memory; export them before closing this page.';}
export async function listSnapshots(){if(memoryOnly)return memory;try{const db=await database();const items=await new Promise<Snapshot[]>((resolve,reject)=>{const tx=db.transaction('snapshots');const r=tx.objectStore('snapshots').getAll();r.onsuccess=()=>resolve(r.result);r.onerror=()=>reject(r.error);});db.close();items.forEach(validateItem);memory=items;return items;}catch{fallback();return memory;}}
function merge(current:Snapshot[],incoming:Snapshot[]){
 const merged=new Map(current.map(i=>[i.id,i]));let duplicates=0;
 for(const item of incoming){if(merged.has(item.id))duplicates++;else merged.set(item.id,item);}
 if(merged.size>MAX){const e=Error('Saving or importing would exceed 100 saved snapshots. Nothing was changed.');e.name='MergeValidationError';throw e;}
 return {items:[...merged.values()],duplicates,added:merged.size-current.length};
}
export async function mergeSnapshots(incoming:Snapshot[]){
 incoming.forEach(validateItem);
 await listSnapshots();
 if(memoryOnly){const result=merge(memory,incoming);memory=result.items;return result;}
 try{
  const db=await database();
  try{
   const result=await new Promise<ReturnType<typeof merge>>((resolve,reject)=>{
    const tx=db.transaction('snapshots','readwrite'),store=tx.objectStore('snapshots'),read=store.getAll();let result:ReturnType<typeof merge>,validationError:unknown;
    read.onsuccess=()=>{try{read.result.forEach(validateItem);result=merge(read.result,incoming);const existing=new Set(read.result.map((i:Snapshot)=>i.id));for(const item of result.items)if(!existing.has(item.id))store.put(item);}catch(e){validationError=e;tx.abort();}};
    tx.oncomplete=()=>resolve(result);tx.onerror=()=>reject(validationError??tx.error);tx.onabort=()=>reject(validationError??tx.error);
   });memory=result.items;return result;
  }finally{db.close();}
 }catch(e){if(e instanceof Error&&e.name==='MergeValidationError')throw e;fallback();const result=merge(memory,incoming);memory=result.items;return result;}
}
export async function deleteSnapshot(id:string){const current=await listSnapshots();try{const db=await database();await new Promise<void>((resolve,reject)=>{const tx=db.transaction('snapshots','readwrite');tx.objectStore('snapshots').delete(id);tx.oncomplete=()=>resolve();tx.onerror=()=>reject(tx.error);});db.close();}catch{fallback();}memory=current.filter(i=>i.id!==id);return memory;}
export function parseImport(text:string){if(new TextEncoder().encode(text).length>2*1024*1024)throw Error('[import-too-large] Import exceeds 2 MiB. Nothing was changed.');let data;try{data=JSON.parse(text);}catch{throw Error('[invalid-json] Invalid JSON. Nothing was changed.');}if(data?.schemaVersion!==1||!Array.isArray(data.items))throw Error('[unsupported-schema] Unsupported import schema. Nothing was changed.');data.items.forEach(validateItem);return data.items as Snapshot[];}
export function exportJson(items:Snapshot[]){return JSON.stringify({schemaVersion:1,items},null,2);}
const esc=(s:unknown)=>String(s??'').replace(/[\\`*_{}\[\]<>#|]/g,'\\$&');
export function markdown(items:Snapshot[]){return items.map(({result:r,savedAt})=>`# ${esc(r.originalText)}\n\nSaved: ${savedAt}\n\nInterpreted: ${esc(r.interpretedText)}\n\nSource: ${esc(r.sourceLanguage)} · reader: ${esc(r.readerLanguage)}\n\nIPA: ${esc(r.engineIpa)}\n\nApproximate reading guide: ${esc(r.cue)}\n\n${r.warnings.map((w:string)=>'- '+esc(w)).join('\n')}\n\n## Provenance\n\n${esc(r.engineVersion)}\n\n${Object.entries(r.packVersions).map(([k,v])=>'- '+esc(k)+': '+esc(v)).join('\n')}\n\n${r.analysisPackVersions?'Original analysis packs: '+esc(JSON.stringify(r.analysisPackVersions)):''}\n\n${(r.sourceReferences??[]).map(esc).join('\n\n')}\n\n${esc(r.groupingNote)}\n`).join('\n---\n\n');}
