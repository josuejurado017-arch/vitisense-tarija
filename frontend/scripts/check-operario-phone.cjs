// Navegador con API simulada: no modifica datos reales ni envía mensajes.
const { chromium } = require(process.env.VITISENSE_PLAYWRIGHT || 'playwright-core');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = process.env.VITISENSE_PHONE_BUILD;
if (!root) throw new Error('Indica VITISENSE_PHONE_BUILD (carpeta browser compilada)');
const server = http.createServer((req, res) => {
  const file = path.join(root, req.url === '/' ? 'index.html' : req.url.split('?')[0]);
  if (!file.startsWith(path.resolve(root)) || !fs.existsSync(file)) return res.writeHead(404).end();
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
      const page = await ctx.newPage(); const errors = []; let saved = null;
      page.on('pageerror', e => errors.push(e.message));
      const user = { id: 1, nombreCompleto: 'Administrador prueba', rol: 'AdminEnologoBodega' };
      await ctx.addInitScript(user => {
        localStorage.setItem('vitisense_jwt_token', `test.${btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }))}.test`);
        localStorage.setItem('vitisense_user_data', JSON.stringify(user));
      }, user);
      await ctx.route('**/*', async route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (!url.pathname.startsWith('/api/')) return route.continue();
        let body = [];
        if (url.pathname.endsWith('/auth/perfil')) body = user;
        if (url.pathname.endsWith('/fincas')) body = [{ id: 5, nombre: 'Finca prueba', superficieHa: 2, perfilTopografico: 'ValleEnL' }];
        if (url.pathname.endsWith('/parcelas')) body = [{ id: 2, fincaId: 5, nombre: 'Parcela prueba', hectareas: 2, umbralHumedadMinPct: 40 }];
        if (url.pathname.endsWith('/kpis') || url.pathname.endsWith('/benchmark')) body = null;
        if (url.pathname.endsWith('/ia/analisis-actual')) body = { predicciones: [], historialHumanInTheLoop: [] };
        if (url.pathname.endsWith('/operarios')) {
          if (route.request().method() === 'POST') {
            saved = { ...route.request().postDataJSON(), id: 99, tieneCuenta: true };
            assert.equal(saved.telefono, '+59171234567');
            assert.equal(saved.nombre, 'Operario formulario'); assert.equal(saved.ci, 'CEL-TEST');
            assert.equal(saved.cargo, 'Regador'); assert.equal(saved.fincaId, 5); assert.equal(saved.parcelaId, 2);
            assert.equal(saved.email, 'form@example.test'); assert.equal(saved.crearCuenta, true);
            body = saved;
          } else body = saved ? [saved] : [];
        }
        return route.fulfill({ json: body });
      });
      await page.goto(base);
      await page.getByRole('button', { name: 'LABORES', exact: true }).click();
      await page.getByRole('button', { name: '+ NUEVO OPERARIO', exact: true }).click();
      const dialog = page.getByRole('dialog');
      await dialog.locator('[name="opNombre"]').fill('Operario formulario');
      const phone = dialog.getByLabel('Número de celular (Telegram)', { exact: true });
      assert.equal(await phone.getAttribute('type'), 'tel');
      await phone.fill('123'); await dialog.locator('[name="opCi"]').fill('CEL-TEST');
      await dialog.getByRole('alert').waitFor();
      assert.ok(await dialog.getByRole('button', { name: 'GUARDAR CAMBIOS' }).isDisabled());
      await phone.fill('+591 7123-4567');
      await dialog.locator('[name="opParcela"]').selectOption({ label: 'Parcela prueba' });
      await dialog.locator('[name="opEmail"]').fill('form@example.test');
      await dialog.locator('[name="opPassword"]').fill('Tarija2026!');
      const box = await phone.boundingBox(); const nameBox = await dialog.locator('[name="opNombre"]').boundingBox();
      assert.ok(box.y > nameBox.y && Math.abs(box.width - nameBox.width) < 2);
      assert.ok(box.x >= 0 && box.x + box.width <= viewport.width);
      await dialog.getByRole('button', { name: 'GUARDAR CAMBIOS' }).click();
      await dialog.waitFor({ state: 'hidden' }); assert.ok(saved);
      await page.reload();
      await page.getByRole('button', { name: 'LABORES', exact: true }).click();
      await page.getByRole('button', { name: 'EDITAR / ASIGNAR', exact: true }).click();
      assert.equal(await dialog.getByLabel('Número de celular (Telegram)', { exact: true }).inputValue(), '+59171234567');
      assert.deepEqual(errors, []);
      console.log(`Formulario celular OK ${viewport.width}x${viewport.height}: validacion, ancho completo, peticion y recuperacion tras recargar`);
      await ctx.close();
    }
  } finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
