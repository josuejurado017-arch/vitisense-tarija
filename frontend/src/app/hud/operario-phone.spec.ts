import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { HudComponent } from './hud.component';
import { VitiStore } from '../core/store';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { I18nService } from '../core/i18n.service';

describe('Celular en Registrar Operario de Campo', () => {
  const allowed = signal(true);
  const save = vi.fn();
  beforeEach(() => {
    allowed.set(true); save.mockReset().mockResolvedValue(true);
    TestBed.configureTestingModule({ imports: [HudComponent], providers: [
      { provide: AuthService, useValue: { canManageInsumos: allowed } },
      { provide: ApiService, useValue: { parcelas: vi.fn().mockResolvedValue([]) } },
      { provide: I18nService, useValue: {} },
      { provide: VitiStore, useValue: { parcelas: signal([]), operarios: signal([]), fincaActivaId: signal(1), crearOperario: save, toast: vi.fn() } },
    ] }).overrideComponent(HudComponent, { set: { template: '' } });
  });
  function create() {
    const c = TestBed.createComponent(HudComponent).componentInstance;
    c.nuevoOperarioNombre = 'María'; c.nuevoOperarioCi = 'CI-123'; c.nuevoOperarioCargo = 'Regador';
    c.nuevoOperarioFincaId = 1; c.nuevoOperarioParcelaId = 2; c.nuevoOperarioCrearCuenta = true;
    c.nuevoOperarioEmail = 'maria@example.test'; c.nuevoOperarioPassword = 'Tarija2026!';
    return c;
  }
  it('normaliza espacios y guiones y conserva los demás campos al guardar', async () => {
    const c = create(); c.nuevoOperarioTelefono = ' +591 7123-4567 ';
    await c.guardarNuevoOperario();
    expect(save.mock.calls[0][0]).toEqual({ nombre: 'María', ci: 'CI-123', cargo: 'Regador', fincaId: 1, parcelaId: 2,
      crearCuenta: true, email: 'maria@example.test', password: 'Tarija2026!', telefono: '+59171234567' });
  });
  it('rechaza números incorrectos y permite dejar el campo vacío', async () => {
    const c = create();
    for (const invalid of ['123', '+59112345678', '+591712345678', '+012345678', '+591texto']) {
      c.nuevoOperarioTelefono = invalid; await c.guardarNuevoOperario();
      expect(c.errorTelefonoOperario).toContain('celular internacional');
    }
    expect(save).not.toHaveBeenCalled();
    c.nuevoOperarioTelefono = ''; await c.guardarNuevoOperario(); expect(save).toHaveBeenCalledTimes(1);
  });
  it('recupera el celular al editar y muestra los errores del servidor junto al campo', async () => {
    const c = create();
    c.abrirModalOperario({ id: 9, nombre: 'María', ci: 'CI-123', cargo: 'Regador', telefono: '+59171234567' });
    await Promise.resolve(); expect(c.nuevoOperarioTelefono).toBe('+59171234567');
    save.mockImplementation(async (_body, _id, onPhoneError) => { onPhoneError('Ese celular ya pertenece a otro operario.'); return false; });
    await c.guardarNuevoOperario(); expect(c.errorTelefonoOperario).toContain('otro operario');
    expect(c.mostrarModalOperario()).toBe(true);
  });
  it('impide guardar sin permiso y evita dobles envíos', async () => {
    const c = create(); allowed.set(false); await c.guardarNuevoOperario(); expect(save).not.toHaveBeenCalled();
    allowed.set(true); save.mockReturnValue(new Promise(() => {}));
    void c.guardarNuevoOperario(); void c.guardarNuevoOperario(); expect(save).toHaveBeenCalledTimes(1);
  });
});
