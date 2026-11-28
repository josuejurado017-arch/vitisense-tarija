// Requiere playwright-core y Edge local. No usa Telegram ni servicios externos.
const { chromium } = require(process.env.VITISENSE_PLAYWRIGHT || 'playwright-core');
const assert = require('node:assert/strict');
const base = process.env.VITISENSE_UI_URL || 'http://127.0.0.1:5001';
(async () => {
  const browser = await chromium.launch({channel:'msedge',headless:true});
  let checks=0;
  try {
    for (const viewport of [{width:390,height:844},{width:1440,height:900}]) {
      for (const email of ['bodega@vitisense.bo','soporte@vitisense.bo','campo@vitisense.bo']) {
        const ctx=await browser.newContext({viewport});
        // Impedir conexiones externas incluso si algun componente regresara a cargarlas.
        await ctx.route('**/*', route=>new URL(route.request().url()).origin===base?route.continue():route.abort());
        const page=await ctx.newPage(); const errors=[];
        page.on('pageerror',e=>errors.push(e.message));
        let loginEmail=email;
        if(email.startsWith('campo')) {
          const admin=await (await page.request.post(base+'/api/auth/login',{data:{email:'bodega@vitisense.bo',password:process.env.VITISENSE_DEMO_PASSWORD || 'Tarija2026!'}})).json();
          const headers={Authorization:'Bearer '+admin.token};
          const fincas=await (await page.request.get(base+'/api/fincas',{headers})).json();
          const finca=fincas.find(f=>f.codigo==='FIN-STA-ANA');
          const parcelas=await (await page.request.get(base+`/api/parcelas?fincaId=${finca.id}`,{headers})).json();
          loginEmail='ui-campo@example.test';
          const created=await page.request.post(base+'/api/operarios',{headers,data:{nombre:'Operario UI ficticio',ci:'UI-VALIDACION',cargo:'Regador',fincaId:finca.id,parcelaId:parcelas[0].id,crearCuenta:true,email:loginEmail,password:'Tarija2026!'}});
          assert.ok([201,409].includes(created.status()));
          checks++;
        }
        const login=await page.request.post(base+'/api/auth/login',{data:{email:loginEmail,password:process.env.VITISENSE_DEMO_PASSWORD || 'Tarija2026!'}});
        assert.equal(login.status(),200);checks++;
        const session=await login.json();
        await ctx.addInitScript(s=>{localStorage.setItem('vitisense_jwt_token',s.token);localStorage.setItem('vitisense_user_data',JSON.stringify(s.usuario));},session);
        await page.goto(base);
        await page.locator('app-scene').waitFor();checks++;
        await page.locator('app-hud').waitFor();checks++;
        await page.getByRole('button',{name:'Volver a Santa Ana (vista sencilla)',exact:true}).click();
        await page.getByRole('heading',{name:'Santa Ana · Campo'}).waitFor();checks++;
        await page.getByRole('button',{name:'Ver mi parcela',exact:true}).click();
        try {await page.getByRole('button',{name:'Consultar agua y drenaje'}).first().click();}
        catch(e) {console.error(await page.locator('body').innerText(),errors);throw e;}
        await page.getByRole('heading',{name:'Agua y drenaje',exact:true}).waitFor();checks++;
        assert.equal(await page.locator('[role=alert]').count(),0);checks++;
        assert.equal(await page.evaluate(()=>document.querySelector('app-santa-ana').scrollWidth<=innerWidth),true);checks++;
        assert.equal(await page.locator('app-scene').count(),0);checks++;
        await page.getByRole('button',{name:'Ver mi parcela',exact:true}).click();
        await page.getByRole('button',{name:'Consultar calidad de la uva'}).first().click();
        await page.getByRole('heading',{name:'Calidad de la uva',exact:true}).waitFor();checks++;
        assert.equal(await page.getByRole('button',{name:'Equipo y cargos',exact:true}).count(),email.startsWith('campo')?0:1);checks++;
        if (!email.startsWith('campo')) {
          await page.getByRole('button',{name:'Equipo y cargos',exact:true}).click();
          await page.getByLabel('Celular internacional').waitFor();
          assert.equal(await page.getByLabel('Celular internacional').count(),1);checks++;
          await page.getByText('Agregar cargo',{exact:true}).first().click();
          const cargo=`Inspector UI ${viewport.width} ${Date.now()}`;
          await page.getByLabel('Nombre',{exact:true}).last().fill(cargo);
          const saved=page.waitForResponse(r=>r.url().endsWith('/santa-ana/cargos') && r.request().method()==='POST');
          await page.getByRole('button',{name:'Agregar cargo',exact:true}).click();
          assert.equal((await saved).status(),200);checks++;
          await page.getByLabel('Cargo de trabajo').getByRole('option',{name:cargo,exact:true}).waitFor({state:'attached'});checks++;
        }
        assert.deepEqual(errors,[]);checks++;
        console.log(`UI OK ${viewport.width}x${viewport.height} ${session.usuario.rol}`);
        await ctx.close();
      }
    }
    console.log(`${checks} comprobaciones UI correctas; 6 recorridos, 3 roles, 2 tamanos.`);
  } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
