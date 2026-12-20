import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {chromium,webkit} from '../src/SoundMap.Web/node_modules/playwright/index.mjs';
const origin=process.argv[2]??'https://soundmap-production-6ce5.up.railway.app';
const key=fs.readFileSync(path.join(os.homedir(),'.config/soundmap/feedback-admin-key'),'utf8').trim();
const inbox=async()=>{const r=await fetch(origin+'/api/feedback/inbox',{headers:{Authorization:'Bearer '+key}});assert.equal(r.status,200);return(await r.json()).items;};
const before=await inbox(),owned=[],browsers=[];
assert.equal((await fetch(origin+'/api/feedback/inbox')).status,401);
for(const[name,type]of Object.entries({chromium,webkit})){
 const b=await type.launch();try{const c=await b.newContext({viewport:{width:name==='webkit'?390:1280,height:900}}),p=await c.newPage();const errors=[];p.on('pageerror',e=>errors.push(e.message));await p.goto(origin);
 await p.getByLabel('Source language').selectOption('de-DE');await p.getByLabel('Word or short text').fill('Schmetterling');
 await p.getByRole('link',{name:'Share feedback',exact:true}).click();await p.getByRole('button',{name:'Send feedback',exact:true}).waitFor();assert.equal(await p.getByRole('checkbox').isChecked(),false);
 const marker=`SoundMap release check ${name} ${Date.now()}: verify user feedback.`;await p.getByLabel('Your feedback').fill(marker);if(name==='webkit')await p.getByRole('checkbox').check();
 await p.screenshot({path:`tests/evidence/railway/live-${name}-feedback-form.png`,fullPage:true});
 const sent=p.waitForResponse(r=>r.url()===origin+'/api/feedback'&&r.request().method()==='POST');await p.getByRole('button',{name:'Send feedback',exact:true}).click();const response=await sent;assert.equal(response.status(),201);owned.push((await response.json()).id);await p.getByRole('status').filter({hasText:'Thank you'}).waitFor();
 const stored=(await inbox()).find(x=>x.id===owned.at(-1));assert.equal(stored.message,marker);assert.equal(stored.context?.text??null,name==='webkit'?'Schmetterling':null);
 await p.goto(origin+'/feedback');await p.getByLabel('Private inbox key').fill(key);await p.getByRole('button',{name:'Unlock inbox',exact:true}).click();await p.locator('.feedback-list article').filter({hasText:marker}).waitFor();
 assert.equal(await p.evaluate(()=>localStorage.length+sessionStorage.length),0);await p.getByRole('button',{name:'Lock inbox',exact:true}).click();assert.equal(await p.getByLabel('Private inbox key').inputValue(),'');assert.deepEqual(errors,[]);browsers.push({name,realSubmission:true,contextOptIn:name==='webkit',privateInbox:true,keyNotPersisted:true,errors});await c.close();}finally{await b.close();}
}
fs.writeFileSync('tests/evidence/railway/live-feedback.json',JSON.stringify({verifiedAt:new Date().toISOString(),origin,beforeIds:before.map(x=>x.id),ownedIds:owned,browsers,restartVerified:false},null,2));
console.log('PASS live browser feedback and private inbox. Retaining owned test IDs for restart verification.');
