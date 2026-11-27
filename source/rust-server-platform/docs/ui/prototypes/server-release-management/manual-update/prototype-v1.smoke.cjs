// Run with Playwright and Chromium installed: node prototype-v1.smoke.cjs
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const path=require('node:path');
(async()=>{
  const browser=await chromium.launch({headless:true});
  try {
    const page=await browser.newPage();
    const errors=[];page.on('pageerror',e=>errors.push(e.message));
    await page.addInitScript(()=>{const original=window.setTimeout;window.setTimeout=(fn,ms,...args)=>original(fn,Math.min(ms,5),...args);});
    await page.goto(pathToFileURL(path.join(__dirname,'prototype-v1.html')).href);
    const content=page.locator('#manual-content');
    const action=name=>content.locator(`[data-action="${name}"]`);
    const stage=i=>page.locator(`[data-stage="${i}"]`).click();
    const run=async name=>{await action(name).click();await page.waitForFunction(()=>!document.querySelector('#manual-tab').disabled);};
    const done=async i=>(await page.locator(`[data-stage="${i}"]`).textContent()).includes('✅ Completed');
    async function applyPlaceholder() {
      await page.locator('#release-tab').click();
      await page.locator('#release-refresh').click();
      await page.locator('#release-rows input').nth(1).check();
      await page.locator('#release-apply').click();
      await page.waitForFunction(()=>document.querySelector('#release-status').textContent==='Completed');
      await page.locator('#manual-tab').click();
    }
    assert.equal(await page.locator('style,link[rel="stylesheet"],[style]').count(),0);
    assert.equal(await done(0),false);
    // Direct entry: no Release Apply prerequisite.
    await run('check');assert(await done(0));
    assert.equal(await page.locator('[aria-current="step"]').getAttribute('data-stage'),'0');
    await stage(1);await page.locator('#manual-fail').check();await run('update');
    assert(await done(0));assert.equal(await done(1),false);
    await content.getByRole('button',{name:'OK',exact:true}).click();await run('update');
    assert(await done(1));
    const source=await page.locator('#manual-installed-release').textContent();
    // Reproduce the reported placeholder Apply: it must not corrupt Manual source/progress.
    await applyPlaceholder();assert(await done(0));assert(await done(1));
    assert.equal(await page.locator('#manual-installed-release').textContent(),source);
    await stage(2);await run('apply');assert(await done(2));
    await stage(3);assert.equal(await content.locator('input[name="oxide-version"]').count(),0);
    await run('versions');await content.locator('input[name="oxide-version"]').last().check();await run('oxide');
    assert(await done(3));await page.locator('#test-start').click();
    await stage(4);await page.locator('#manual-fail').check();await run('publish');
    assert(await done(3));assert.equal(await done(4),false);
    await content.getByRole('button',{name:'OK',exact:true}).click();await run('publish');assert(await done(4));
    assert.match(await page.locator('#manual-installed-release').textContent(),/26150001/);
    await page.reload();
    // Applying a placeholder before Check State must also leave the ready Manual seed intact.
    await applyPlaceholder();await run('check');assert(await done(0));
    await stage(1);await run('reuse');assert(await done(1));assert(await done(2));
    await stage(3);await run('versions');await content.locator('input[name="oxide-version"]').first().check();await run('oxide');
    await stage(4);await run('publish');assert(await done(4));
    assert.equal(await page.locator('#manual-installed-rust').textContent(),'26139947');
    assert.deepEqual(errors,[]);
    console.log('PASS: standalone Manual entry, Release Apply isolation before/after Check State, full update, reuse, error recovery, explicit navigation/loading.');
  } finally { await browser.close(); }
})().catch(error=>{console.error(error);process.exitCode=1;});
