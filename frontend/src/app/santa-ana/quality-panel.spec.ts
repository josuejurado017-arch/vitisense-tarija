import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { beforeEach, afterEach, describe, expect, it } from 'vitest';
import { SantaAnaComponent } from './santa-ana.component';
import { AuthService } from '../core/auth.service';
import { API_BASE } from '../core/api-base';

describe('Calidad integrada en el sistema completo', () => {
  let role = 'AdminEnologoBodega';
  let http: HttpTestingController;
  const quality = { destinos: [], perfiles: [], evaluaciones: [], aviso: 'Control interno; no certificación oficial.' };
  beforeEach(() => {
    role = 'AdminEnologoBodega';
    TestBed.configureTestingModule({ imports: [SantaAnaComponent], providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { canManageInsumos: () => role !== 'OperarioCampo', currentUser: () => ({ rol: role }) } },
    ] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function open(data = quality) {
    const f = TestBed.createComponent(SantaAnaComponent);
    f.componentRef.setInput('soloCalidad', true);
    f.detectChanges();
    http.expectOne(`${API_BASE}/santa-ana/contexto`).flush({ finca: { id: 1, nombre: 'Santa Ana', codigo: 'FIN-STA-ANA' }, parcelas: [], lotes: [], lluvia: '' });
    await Promise.resolve();
    http.expectOne(`${API_BASE}/santa-ana/calidad`).flush(data);
    await f.whenStable(); f.detectChanges();
    return f;
  }

  it('carga solo calidad y contexto, sin reintroducir la navegación sencilla', async () => {
    const f = await open();
    expect(f.componentInstance.tab).toBe('calidad');
    expect(f.nativeElement.querySelector('nav')).toBeNull();
    expect(f.nativeElement.textContent).toContain('Calidad de la uva');
    expect(f.nativeElement.textContent).toContain('Sin sublotes destinados y evaluados');
    expect(f.nativeElement.textContent).toContain('Producción real y sublotes');
  });
  it('conserva consulta de campo sin formularios administrativos', async () => {
    role = 'OperarioCampo';
    const f = await open();
    expect(f.nativeElement.textContent).not.toContain('Producción real y sublotes');
    expect(f.nativeElement.textContent).not.toContain('Definir nueva versión de perfil');
    expect(f.nativeElement.textContent).toContain('Control interno');
  });
  it('muestra un error del servidor sin informar conformidad', async () => {
    const f = TestBed.createComponent(SantaAnaComponent);
    f.componentRef.setInput('soloCalidad', true); f.detectChanges();
    http.expectOne(`${API_BASE}/santa-ana/contexto`).flush({}, { status: 403, statusText: 'Forbidden' });
    await f.whenStable(); f.detectChanges();
    expect(f.nativeElement.querySelector('[role="alert"]')).toBeTruthy();
    expect(f.nativeElement.textContent).toContain('No se pudo completar');
  });
  it('mantiene la carga exclusiva de agua en la pestaña anterior', async () => {
    const f = TestBed.createComponent(SantaAnaComponent);
    f.componentRef.setInput('soloAgua', true); f.detectChanges();
    http.expectOne(`${API_BASE}/santa-ana/contexto`).flush({ parcelas: [], lotes: [] });
    await Promise.resolve();
    http.expectOne(`${API_BASE}/santa-ana/agua?dias=7`).flush([]);
    await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.tab).toBe('agua');
    expect(f.nativeElement.textContent).toContain('Agua y drenaje');
  });
});
