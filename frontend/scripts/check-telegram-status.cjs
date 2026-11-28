const { chromium } = require(process.env.VITISENSE_PLAYWRIGHT || 'playwright-core');
const assert = require('node:assert/strict');
const base = process.env.VITISENSE_UI_URL || 'http://localhost:5000';
(async()=>{
  const browser=await chromium.launch({channel:'msedge',headless:true});let count=0;
  try {
    for(const viewport of [{width:390,height:844},{width:1440,height:900}]) {
      const context=await browser.newContext({viewport});
      await context.route('**/*',r=>new URL(r.request().url()).origin===base?r.continue():r.abort());
      const page=await context.newPage();
      const login=await page.request.post(base+'/api/auth/login',{data:{email:process.env.VITISENSE_UI_EMAIL || 'bodega@vitisense.bo',password:process.env.VITISENSE_DEMO_PASSWORD || 'Tarija2026!'}});
      assert.equal(login.status(),200);count++;
      const session=await login.json();
      const response=await page.request.get(base+'/api/campo/admin/estado',{headers:{Authorization:'Bearer '+session.token}});
      assert.equal(response.status(),200);count++;
      const actual=await response.json();
      await context.addInitScript(s=>{localStorage.setItem('vitisense_jwt_token',s.token);localStorage.setItem('vitisense_user_data',JSON.stringify(s.usuario));},session);
      await page.goto(base);
      await page.locator('button.nav-btn').filter({hasText:/campo|telegram/i}).first().click();
      const banner=page.locator('.campo-status-banner');
      await banner.getByText('Telegram: '+actual.estado,{exact:true}).waitFor();count++;
      assert.equal(await banner.locator('p').innerText(),actual.diagnostico);count++;
      assert.equal(await banner.evaluate(e=>e.classList.contains('campo-status-on')),actual.telegramActivo);count++;
      console.log(`Telegram UI OK ${viewport.width}x${viewport.height}: ${actual.estado}; receptor=${actual.receptorActivo}`);
      await context.close();
    }
    console.log(`${count} comprobaciones de diagnostico Telegram correctas.`);
  } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
