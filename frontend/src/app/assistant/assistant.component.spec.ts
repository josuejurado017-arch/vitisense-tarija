import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { AssistantComponent, answer, QUESTIONS } from './assistant.component';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { VitiStore } from '../core/store';
import { PrediccionParcelaIa } from '../core/models';

describe('Asistente IA', () => {
  const parcela = signal<{ id: number; nombre: string } | null>({ id: 1, nombre: 'Parcela A' });
  const allowed = signal(true);
  const finca = signal(5);
  const prediction = { parcelaId: 1, nodosAnalizados: 2, humedadActualPct: 0, temperaturaSueloC: 18,
    lluviaMm: undefined, humedadProyectada24hPct: 30, nivelRiesgo: 'Alto', calidadSensor: 'Válida',
    dosisRecomendadaM3: 12, horasRiegoRecomendadas: 2, explicacionFactores: 'Déficit hídrico observado',
    estadoAprobacion: 'Pendiente' } as PrediccionParcelaIa;
  const api = { analisisIa: vi.fn() };
  const response = (p = prediction) => ({ timestampUtc: '2026-11-28T12:00:00Z', predicciones: [p] });
  beforeEach(() => {
    parcela.set({ id: 1, nombre: 'Parcela A' }); allowed.set(true); finca.set(5);
    api.analisisIa.mockReset().mockResolvedValue(response());
    TestBed.configureTestingModule({ imports: [AssistantComponent], providers: [
      { provide: ApiService, useValue: api }, { provide: AuthService, useValue: { canApproveIa: allowed } },
      { provide: VitiStore, useValue: { parcelaSeleccionada: parcela, fincaActivaId: finca,
        parcelas: signal([{ id: 1, nombre: 'Parcela A' }, { id: 2, nombre: 'Parcela B' }]),
        nodoSeleccionado: signal(null), seleccionarParcela: (id: number) => parcela.set({ id, nombre: `Parcela ${id}` }) } },
    ] });
  });
  async function setup() {
    const fixture = TestBed.createComponent(AssistantComponent);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('.assistant-launch') as HTMLButtonElement).click();
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    return fixture;
  }
  it('abre y cierra; responde las cuatro preguntas sin solicitudes adicionales', async () => {
    const f = await setup();
    expect(f.nativeElement.querySelector('#assistant-panel')).toBeTruthy();
    for (const button of f.nativeElement.querySelectorAll('.questions button')) { button.click(); f.detectChanges(); }
    expect(f.componentInstance.messages().filter(m => m.role === 'Tú').map(m => m.text)).toEqual([...QUESTIONS]);
    expect(api.analisisIa).toHaveBeenCalledExactlyOnceWith('es', 5);
    f.componentInstance.ask(3); expect(f.componentInstance.messages()).toHaveLength(8);
    f.nativeElement.querySelector('[aria-label="Cerrar asistente"]').click(); f.detectChanges();
    expect(f.nativeElement.querySelector('#assistant-panel')).toBeNull();
  });
  it('no sustituye datos ausentes ni confunde cero con ausencia', () => {
    expect(answer(0, prediction)).toContain('0 %');
    expect(answer(3, prediction)).toContain('falta lluvia');
    for (let i = 0; i < 4; i++) expect(answer(i, null)).toBe('No hay datos suficientes');
    expect(answer(2, { ...prediction, explicacionFactores: '' })).toBe('No hay datos suficientes');
  });
  it('selecciona la parcela correcta y limpia la conversación al cambiar', async () => {
    const f = await setup(); f.componentInstance.ask(0);
    api.analisisIa.mockResolvedValue(response({ ...prediction, parcelaId: 2, humedadActualPct: 60 }));
    const select = f.nativeElement.querySelector('select') as HTMLSelectElement;
    select.value = '2'; select.dispatchEvent(new Event('change'));
    f.detectChanges(); await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.parcel()?.id).toBe(2);
    expect(f.componentInstance.prediction()?.humedadActualPct).toBe(60);
    expect(f.componentInstance.messages()).toEqual([]);
  });
  it('muestra error y permite reintentar sin duplicar solicitudes', async () => {
    api.analisisIa.mockRejectedValueOnce({ status: 500 });
    const f = await setup(); expect(f.nativeElement.querySelector('[role="alert"]')).toBeTruthy();
    f.componentInstance.retry(); f.componentInstance.retry();
    await f.whenStable(); f.detectChanges();
    expect(api.analisisIa).toHaveBeenCalledTimes(2); expect(f.componentInstance.error()).toBe('');
  });
  it('informa datos ausentes y respeta permisos sin consultar la API', async () => {
    api.analisisIa.mockResolvedValue({ timestampUtc: '', predicciones: [] });
    const f = await setup(); expect(f.nativeElement.textContent).toContain('No hay datos suficientes');
    allowed.set(false); f.detectChanges(); await f.whenStable(); f.detectChanges();
    expect(f.nativeElement.textContent).toContain('no tiene permiso');
    f.componentInstance.retry(); f.componentInstance.ask(0);
    expect(api.analisisIa).toHaveBeenCalledTimes(1);
  });
  it('ignora respuestas tardías de otra parcela y bloquea preguntas durante la carga', async () => {
    let resolve!: (value: ReturnType<typeof response>) => void;
    api.analisisIa.mockReturnValueOnce(new Promise(r => { resolve = r; }));
    const f = TestBed.createComponent(AssistantComponent);
    f.componentInstance.open.set(true); f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Consultando análisis');
    f.componentInstance.ask(0); expect(f.componentInstance.messages()).toEqual([]);
    parcela.set({ id: 2, nombre: 'Parcela B' });
    api.analisisIa.mockResolvedValue(response({ ...prediction, parcelaId: 2 }));
    f.detectChanges(); await Promise.resolve(); f.detectChanges();
    resolve(response()); await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.prediction()?.parcelaId).toBe(2);
  });
});
