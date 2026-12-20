import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import {spawn} from 'node:child_process';
import {chromium,webkit} from '../src/SoundMap.Web/node_modules/playwright/index.mjs';
const origin='http://127.0.0.1:5280',root=process.cwd(),temp=fs.mkdtempSync(path.join(os.tmpdir(),'soundmap-feedback-')),key=crypto.randomBytes(32).toString('hex'),checks=[];let child;
const call=(route,method='GET',body,authorized=false,extra={})=>fetch(origin+route,{method,headers:{Origin:origin,...(body?{'Content-Type':'application/json'}:{}),...(authorized?{Authorization:'Bearer '+key}:{}),...extra},body:body?JSON.stringify(body):undefined});
async function start(){child=spawn(path.join(root,'.tools/dotnet/dotnet'),[path.join(root,'src/SoundMap.App/bin/Debug/net11.0/SoundMap.App.dll')],{cwd:path.join(root,'src/SoundMap.App'),env:{...process.env,SOUNDMAP_HOSTED:'1',PORT:'5280',SOUNDMAP_PUBLIC_ORIGIN:origin,SOUNDMAP_FEEDBACK_PATH:temp,SOUNDMAP_FEEDBACK_KEY:key},stdio:'ignore'});for(let i=0;i<100;i++){try{if((await fetch(origin+'/health')).ok)return;}catch{}if(child.exitCode!==null)throw Error('Feedback test server exited');await new Promise(r=>setTimeout(r,100));}throw Error('Feedback test readiness timeout');}
async function stop(){if(child&&child.exitCode===null){child.kill();await new Promise(r=>child.once('exit',r));}child=null;}
try{
 await start();
 assert.equal((await call('/api/feedback/inbox')).status,401);
 assert.equal((await call('/api/feedback/inbox','GET',undefined,false,{Authorization:'Bearer incorrect'})).status,401);
 assert.equal((await call('/api/feedback','POST',{category:'other',message:'too short'})).status,400);
 assert.equal((await call('/api/feedback','POST',{category:'other',message:'x'.repeat(2001)})).status,400);
 assert.equal((await call('/api/feedback','POST',{category:'invalid',message:'A valid-length message'})).status,400);
 assert.equal((await call('/api/feedback','POST',{category:'other',message:'A valid-length message'},false,{Origin:'https://foreign.example'})).status,403);
 checks.push('Private inbox authorization, input limits and foreign-origin rejection');
 const first=await call('/api/feedback','POST',{category:'other',message:'Keep this new feedback after clearing reviewed messages.'});assert.equal(first.status,201);const firstEntry=await first.json();
 await stop();await start();
 let inbox=await call('/api/feedback/inbox','GET',undefined,true);assert.equal(inbox.headers.get('cache-control'),'no-store');assert.ok((await inbox.json()).items.some(x=>x.id===firstEntry.id));
 checks.push('Actual process restart preserves feedback and private responses are not cached');
 for(const [name,type] of Object.entries({chromium,webkit})){
  const b=await type.launch();try{const c=await b.newContext({viewport:{width:name==='webkit'?390:1280,height:900}});const p=await c.newPage();const errors=[];p.on('pageerror',e=>errors.push(e.message));await p.goto(origin);
  await p.getByLabel('Word or short text').fill('Schmetterling');await p.getByRole('button',{name:'Share feedback',exact:true}).click();assert.equal(await p.getByRole('checkbox').isChecked(),false);
  await p.getByLabel('Your feedback').fill('Review this pronunciation. <script>window.feedbackInjected=true</script>');
  if(name==='webkit')await p.getByRole('checkbox').check();
  const posted=p.waitForResponse(r=>r.url()===origin+'/api/feedback'&&r.request().method()==='POST');await p.getByRole('button',{name:'Send feedback',exact:true}).click();const response=await posted;assert.equal(response.status(),201);const entry=await response.json();await p.getByRole('status').filter({hasText:'Thank you'}).waitFor();
  const row=(await(await call('/api/feedback/inbox','GET',undefined,true)).json()).items.find(x=>x.id===entry.id);assert.equal(row.context?.text??null,name==='webkit'?'Schmetterling':null);
  assert.equal(await p.getByText('Text → sounds → reading guide',{exact:true}).count(),0);assert.equal(await p.getByText('0.1 / r2',{exact:true}).count(),0);
  await p.screenshot({path:`tests/evidence/railway/${name}-feedback-form.png`,fullPage:true});
  await p.goto(origin+'/feedback');await p.getByLabel('Private inbox key').fill(key);await p.getByRole('button',{name:'Unlock inbox',exact:true}).click();await p.getByRole('button',{name:'Refresh',exact:true}).waitFor();
  const card=p.locator('.feedback-list article').filter({hasText:row.message});assert.equal(await card.count(),1);assert.equal(await p.evaluate(()=>window.feedbackInjected),undefined);
  const dl=p.waitForEvent('download');await p.getByRole('button',{name:'Export feedback',exact:true}).click();const download=await dl;assert.ok(JSON.parse(fs.readFileSync(await download.path(),'utf8')).items.some(x=>x.id===entry.id));
  await card.getByRole('button',{name:'Mark reviewed',exact:true}).click();await card.waitFor({state:'hidden'});await p.getByRole('button',{name:'Clear reviewed',exact:true}).click();await p.getByRole('button',{name:'Delete reviewed messages',exact:true}).click();await p.getByText('Delete 1 reviewed messages?',{exact:false}).waitFor({state:'hidden'});
  const remaining=(await(await call('/api/feedback/inbox','GET',undefined,true)).json()).items;assert.ok(remaining.some(x=>x.id===firstEntry.id));assert.ok(!remaining.some(x=>x.id===entry.id));
  await p.screenshot({path:`tests/evidence/railway/${name}-feedback-inbox.png`,fullPage:true});assert.ok(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));await p.getByRole('button',{name:'Lock inbox',exact:true}).click();assert.equal(await p.getByLabel('Private inbox key').inputValue(),'');assert.equal(await p.evaluate(()=>localStorage.length+sessionStorage.length),0);assert.deepEqual(errors,[]);checks.push(`${name}: real form, opt-in context, plain-text rendering, inbox login, export, review, clear, lock, responsive layout`);await c.close();}finally{await b.close();}
 }
 const oldId=crypto.randomUUID().replaceAll('-','');fs.writeFileSync(path.join(temp,oldId+'.json'),JSON.stringify({id:oldId,createdAt:new Date(Date.now()-31*86400000).toISOString(),category:'other',message:'Expired fixture',context:null,reviewed:false}));
 const afterExpiry=(await(await call('/api/feedback/inbox','GET',undefined,true)).json()).items;assert.ok(!afterExpiry.some(x=>x.id===oldId));assert.ok(!fs.existsSync(path.join(temp,oldId+'.json')));checks.push('Expired messages removed after 30 days');
 const responses=await Promise.all(Array.from({length:22},(_,i)=>call('/api/feedback','POST',{category:'other',message:'Concurrent feedback test '+i})));assert.ok(responses.some(x=>x.status===429));assert.ok(responses.every(x=>[201,429].includes(x.status)));const stored=(await(await call('/api/feedback/inbox','GET',undefined,true)).json()).items;assert.equal(new Set(stored.map(x=>x.id)).size,stored.length);checks.push('Concurrent atomic writes and bounded submission rate');
 fs.writeFileSync('tests/evidence/feedback-tests.json',JSON.stringify({failed:0,checks,verifiedAt:new Date().toISOString()},null,2));console.log('PASS',checks);
}catch(e){fs.writeFileSync('tests/evidence/feedback-tests.json',JSON.stringify({failed:1,checks,error:e.stack},null,2));throw e;}finally{await stop();fs.rmSync(temp,{recursive:true,force:true});}
