// Prueba aislada: solo fixtures HTTP, sin tocar la API ni los datos locales.
// VITISENSE_ASSISTANT_BUILD: carpeta compilada; VITISENSE_PLAYWRIGHT: ruta a playwright-core.
const { chromium } = require(process.env.VITISENSE_PLAYWRIGHT || 'playwright-core');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = process.env.VITISENSE_ASSISTANT_BUILD;
if (!root) throw new Error('Indica VITISENSE_ASSISTANT_BUILD');
const server = http.createServer((req, res) => {
  const file = path.join(root, req.url === '/' ? 'index.html' : req.url.split('?')[0]);
  if (!file.startsWith(path.resolve(root)) || !fs.existsSync(file)) { res.writeHead(404).end(); return; }
  res.setHeader('Content-Type', file.endsWith('.js') ? 'application/javascript' : file.endsWith('.css') ? 'text/css' : 'text/html');
  fs.createReadStream(file).pipe(res);
});
(async () => {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    for (const viewport of [{ width: 390, height: 844 }, { width: 1440, height: 900 }]) {
      const ctx = await browser.newContext({ viewport });
      const page = await ctx.newPage(); const errors = []; let fail = false; let empty = false; let calls = 0;
      page.on('pageerror', e => errors.push(e.message));
      const user = { id: 1, nombreCompleto: 'Prueba aislada', rol: 'AdminEnologoBodega' };
      const parcels = [1, 2].map(id => ({ id, fincaId: 5, nombre: `Parcela ${id}`, hectareas: 1, variedadUva: 'Tannat', umbralHumedadMinPct: 40 }));
      await ctx.addInitScript(user => {
        const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }));
        localStorage.setItem('vitisense_jwt_token', `test.${payload}.test`);
        localStorage.setItem('vitisense_user_data', JSON.stringify(user));
      }, user);
      await ctx.route('**/*', async route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (!url.pathname.startsWith('/api/')) return route.continue();
        assert.equal(route.request().method(), 'GET', 'El asistente no debe escribir');
        let body = [];
        if (url.pathname.endsWith('/auth/perfil')) body = user;
        if (url.pathname.endsWith('/fincas')) body = [{ id: 5, nombre: 'Finca prueba', superficieHa: 2, perfilTopografico: 'ValleEnL' }];
        if (url.pathname.endsWith('/parcelas')) body = parcels;
        if (url.pathname.endsWith('/kpis') || url.pathname.endsWith('/benchmark')) body = null;
        if (url.pathname.endsWith('/ia/analisis-actual')) {
          calls++;
          assert.equal(url.searchParams.get('fincaId'), '5');
          if (fail) return route.fulfill({ status: 500, json: { mensaje: 'Error de prueba' } });
          body = { timestampUtc: '2026-11-28T12:00:00Z', modelo: 'Fixture de prueba', historialHumanInTheLoop: [], predicciones: empty ? [] : parcels.map(p => ({
            parcelaId: p.id, parcelaNombre: p.nombre, nodosAnalizados: 1, humedadActualPct: p.id * 20,
            temperaturaSueloC: 18, nivelRiesgo: 'Moderado', calidadSensor: 'Fixture',
            dosisRecomendadaM3: p.id * 10, horasRiegoRecomendadas: 2, estadoAprobacion: 'Pendiente',
            explicacionFactores: `Factores de parcela ${p.id}`,
          })) };
        }
        return route.fulfill({ json: body });
      });
      await page.goto(base);
      await page.getByRole('button', { name: 'Asistente IA', exact: true }).click();
      const panel = page.locator('#assistant-panel');
      await panel.getByText('Selecciona una parcela. No hay datos suficientes.').waitFor();
      await panel.locator('select').selectOption('1');
      await panel.getByText(/Propuesta de riego del análisis: 10 m³/).waitFor();
      const before = calls;
      for (const question of ['¿Cómo está mi parcela?', '¿Qué recomienda la IA?', '¿Por qué lo recomienda?', '¿Qué datos faltan?']) {
        await panel.getByRole('button', { name: question, exact: true }).click();
      }
      assert.equal(await panel.locator('.conversation p').count(), 8);
      assert.equal(calls, before);
      await panel.locator('select').selectOption('2');
      await panel.getByText(/Propuesta de riego del análisis: 20 m³/).waitFor();
      assert.equal(await panel.locator('.conversation p').count(), 0);
      const box = await panel.boundingBox();
      assert.ok(box.x >= 0 && box.x + box.width <= viewport.width && box.y >= 0 && box.y + box.height <= viewport.height);
      fail = true;
      await panel.locator('select').selectOption('1');
      await panel.getByRole('alert').waitFor();
      fail = false; empty = true;
      await panel.getByRole('button', { name: 'Reintentar' }).click();
      await panel.getByText('No hay datos suficientes', { exact: true }).waitFor();
      await panel.getByRole('button', { name: 'Cerrar asistente' }).click();
      await panel.waitFor({ state: 'detached' });
      assert.equal(await panel.count(), 0);
      assert.deepEqual(errors, []);
      console.log(`Asistente OK ${viewport.width}x${viewport.height}: preguntas, parcela, error, reintento, ausencia y cierre`);
      await ctx.close();
    }
  } finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
