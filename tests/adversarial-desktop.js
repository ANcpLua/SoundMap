async page => {
 const out=[], errors=[], network=[];
 page.on('pageerror',e=>errors.push(e.message));
 page.on('request',r=>{if(r.url().includes('/api/'))network.push({url:r.url(),body:r.postData()});});
 const input=page.getByRole('textbox',{name:'Word or short text'}), reader=page.getByLabel('Reader language');
 const analyze=()=>page.getByRole('button',{name:'Analyze →',exact:true}).click();
 const ready=()=>page.locator('.result').waitFor();
 const state=()=>page.evaluate(()=>({cards:document.querySelectorAll('.result').length,button:document.querySelector('form button')?.textContent,reader:document.querySelector('[aria-label="Reader language"]')?.value,guide:document.querySelector('.guide .eyebrow')?.textContent,input:document.querySelector('textarea')?.value}));
 await page.goto('http://127.0.0.1:5274');
 await input.fill('достопримечательность');
 let release;const gate=new Promise(r=>release=r);
 await page.route('**/api/analyze',async route=>{await gate;await route.continue().catch(()=>{});});
 await analyze();await reader.selectOption('de');await reader.selectOption('en');await reader.selectOption('de');
 out.push({scenario:'pending-spam',state:await state(),disabled:await page.getByRole('button',{name:'Analyzing…'}).isDisabled()});
 release();await ready();out.push({scenario:'pending-reader-finish',state:await state()});await page.unroute('**/api/analyze');
 let release2;const gate2=new Promise(r=>release2=r);await page.route('**/api/analyze',async route=>{await gate2;await route.continue().catch(()=>{});});
 await analyze();await reader.selectOption('en');await page.waitForResponse('**/api/render-ipa').catch(()=>{});
 release2();await page.unroute('**/api/analyze');out.push({scenario:'reanalyze-reader-spinner',state:await state()});
 await page.goto('http://127.0.0.1:5274');
 await page.getByLabel('Input mode').selectOption('romanized');await input.fill('Samolet');
 const candidateResponse=page.waitForResponse('**/api/analyze');await analyze();const cr=await(await candidateResponse).json();await page.getByText('Choose a spelling',{exact:true}).waitFor();
 out.push({scenario:'Samolet-candidates',api:cr.candidates,visible:await page.locator('.work-layout > div .actions').first().innerText()});
 await page.getByRole('button',{name:'Самолёт',exact:true}).click();await ready();out.push({scenario:'candidate-selection',state:await state(),interpreted:await page.locator('.result').innerText()});
 await page.getByLabel('Input mode').selectOption('native');await input.fill((await input.inputValue())+' и дом');await reader.selectOption('de');await analyze();await ready();out.push({scenario:'candidate-manual-edit',state:await state(),result:await page.locator('.result h2').innerText()});
 await page.getByLabel('Input mode').selectOption('romanized');await input.fill('eeeeeeeeeeeeeeee');const tr=page.waitForResponse('**/api/analyze');await analyze();const tj=await(await tr).json();await page.getByText('Choose a spelling',{exact:true}).waitFor();await page.screenshot({path:'tests/evidence/adversarial/romanization-eight.png',fullPage:true});out.push({scenario:'eight-candidates',truncated:tj.truncated,candidates:tj.candidates,visible:await page.locator('.work-layout > div .actions').first().innerText(),status:await page.getByRole('status').allTextContents()});
 await page.getByRole('button',{name:'IPA explorer',exact:true}).click();
 for(const ipa of ['t͡ʃ','ˈn̩','☃']){
 await page.getByLabel('IPA composition').fill(ipa);await page.getByRole('button',{name:'Render IPA',exact:true}).click();await ready();await page.locator('.unit').first().click();const before=network.filter(n=>n.url.endsWith('/api/analyze')).length;
 await reader.selectOption('en');await page.waitForFunction(()=>document.querySelector('.guide .eyebrow')?.textContent.includes('English'));const en=await page.locator('.cue').innerText();
 await reader.selectOption('de');await page.waitForFunction(()=>document.querySelector('.guide .eyebrow')?.textContent.includes('German'));out.push({scenario:'IPA',input:ipa,units:await page.locator('.unit').allTextContents(),en,de:await page.locator('.cue').innerText(),status:await page.locator('.sound-detail .tag').innerText(),g2p:network.filter(n=>n.url.endsWith('/api/analyze')).length-before});}
 await page.getByRole('button',{name:'Pronunciation',exact:true}).click();await page.getByLabel('Input mode').selectOption('native');
 for(const value of ['abc\u202Edef','[[p]]','$(whoami)']){await input.fill(value);const n=network.length;const response=page.waitForResponse('**/api/analyze');await analyze();const r=await response;const body=await r.json();await page.getByRole('button',{name:'Analyze →',exact:true}).waitFor();out.push({scenario:'security',input:value,status:r.status(),body,retained:await input.inputValue(),alert:await page.getByRole('alert').allTextContents(),requests:network.slice(n)});if(value==='[[p]]')await page.screenshot({path:'tests/evidence/adversarial/reserved-syntax.png',fullPage:true});}
 await page.route('**/api/analyze',route=>route.fulfill({status:503,contentType:'application/problem+json',body:JSON.stringify({title:'engine-unavailable',detail:'The engine voice is unavailable. Try again after restoring eSpeak.'})}));await input.fill('непредсказуемость');await analyze();await page.getByRole('alert').waitFor();out.push({scenario:'engine-503',input:await input.inputValue(),alert:await page.getByRole('alert').innerText()});await page.getByRole('button',{name:'Alphabets',exact:true}).click();out.push({scenario:'offline-alphabet',buttons:await page.locator('.alphabet-grid button').count()});await page.getByRole('button',{name:'IPA explorer',exact:true}).click();await page.getByLabel('IPA composition').fill('ʃaː');await page.getByRole('button',{name:'Render IPA',exact:true}).click();await ready();out.push({scenario:'offline-IPA',cue:await page.locator('.cue').innerText()});await page.unroute('**/api/analyze');
 return {out,errors,network};
}
