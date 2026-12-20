import fs from 'node:fs';
import assert from 'node:assert/strict';
import { chromium, webkit } from '../src/SoundMap.Web/node_modules/playwright/index.mjs';
// Execute the same checked-in flows used by Playwright CLI, in disposable contexts.
const results=[];
for(const [name,type] of Object.entries({chromium,webkit})){
 const browser=await type.launch({headless:true});
 try{
  for(const flow of ['regression','audio-speed','explorers','storage-audio','mobile']){
   if(flow==='mobile'&&name!=='webkit')continue;
   const context=await browser.newContext({viewport:flow==='mobile'?{width:390,height:844}:{width:1280,height:900},...(flow==='mobile'?{isMobile:true,hasTouch:true}: {})});
   try{
    const page=await context.newPage();const run=(0,eval)('('+fs.readFileSync(`tests/adversarial-${flow}.js`,'utf8')+')');
    let evidence;
    try { evidence=await run(page); } catch(error) {
      await page.screenshot({path:`tests/evidence/adversarial/failure-${name}-${flow}.png`,fullPage:true});
      fs.writeFileSync(`tests/evidence/adversarial/failure-${name}-${flow}.json`,JSON.stringify({error:String(error),html:await page.locator('body').innerText(),textareas:await page.locator('textarea').evaluateAll(elements=>elements.map(e=>e.value))},null,2));
      throw error;
    }
    if(evidence.errors)assert.deepEqual(evidence.errors,[]);
    if(flow==='mobile'){assert.equal(evidence.arabic.scroll,390);assert.equal(evidence.long.scroll,390);assert.ok(evidence.arabic.buttons.every(b=>b.height>44));}
    results.push({browser:name,flow,status:'pass',evidence});console.log(`PASS adversarial ${name} ${flow}`);
   }finally{await context.close();}
  }
 }finally{await browser.close();}
}
fs.writeFileSync('tests/evidence/adversarial/regression-suite.json',JSON.stringify(results,null,2));
