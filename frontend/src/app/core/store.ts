import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { claveParcelaDeNodo, layoutDeParcela } from './layout';
import {
  Alerta, CapaCalor, Insumo, Kpis, Labor, LaborCreate, Lote, Nodo,
  Operario, PaqueteLog, Parcela, Toast, Vista,
} from './models';

export interface HumedadParcela {
  parcela: Parcela;
  humedadPct: number | null;
  nodos: string[];
  deficitPct: number;
  enRiesgo: boolean;
  /** Recomendación de riego por goteo (8 m³/h·ha: 4 000 goteros × 2 L/h). */
  volumenM3: number;
  horasGoteo: number;
}

/** Duración visual de un slot TDMA de la ventana de sincronización (ms). */
export const SLOT_MS = 1150;
export const SLOT_GAP_MS = 250;

/**
 * Store reactivo único (signals). Angular 22 es zoneless: cualquier set() aquí
 * —incluso desde el loop de Three.js— agenda la detección de cambios del HUD.
 */
@Injectable({ providedIn: 'root' })
export class VitiStore {
  private readonly api = inject(ApiService);

  // --- Estado de datos ------------------------------------------------------
  readonly nodos = signal<Nodo[]>([]);
  readonly kpis = signal<Kpis | null>(null);
  readonly parcelas = signal<Parcela[]>([]);
  readonly operarios = signal<Operario[]>([]);
  readonly insumos = signal<Insumo[]>([]);
  readonly labores = signal<Labor[]>([]);
  readonly lotes = signal<Lote[]>([]);
  readonly logPaquetes = signal<PaqueteLog[]>([]);
  readonly alertas = signal<Alerta[]>([]);
  readonly cargado = signal(false);
  readonly errorConexion = signal<string | null>(null);

  // --- Estado de UI / escena ---------------------------------------------------
  readonly vista = signal<Vista | null>('red');
  readonly capa = signal<CapaCalor>('humedad');
  readonly nodoSeleccionadoId = signal<number | null>(null);
  readonly parcelaSeleccionadaId = signal<number | null>(null);
  readonly simulando = signal(false);
  /** Nivel de cascada transmitiendo (4..1), 0 = Gateway ingestando, null = reposo. */
  readonly slotActivo = signal<number | null>(null);
  readonly toasts = signal<Toast[]>([]);

  // Disparadores de animación consumidos por la escena 3D (contador monotónico).
  readonly cascadaTick = signal(0);
  readonly incendioTick = signal<{ codigo: string; n: number } | null>(null);
  readonly resetCamaraTick = signal(0);

  // --- Derivados -------------------------------------------------------------
  readonly nodoSeleccionado = computed(() => this.nodos().find(n => n.id === this.nodoSeleccionadoId()) ?? null);
  readonly parcelaSeleccionada = computed(() => this.parcelas().find(p => p.id === this.parcelaSeleccionadaId()) ?? null);
  readonly nodosCampo = computed(() => this.nodos().filter(n => n.nivelCascada > 0));
  readonly nodosMq2 = computed(() => this.nodos().filter(n => n.tieneSensorHumoMq2));
  readonly nodosEnIncendio = computed(() => this.nodos().filter(n => n.estado === 'AlertaIncendio'));
  readonly niveles = computed(() => [0, 1, 2, 3, 4].map(nivel => ({
    nivel,
    nodos: this.nodos().filter(n => n.nivelCascada === nivel),
  })));
  readonly valorInventarioBob = computed(() =>
    this.insumos().reduce((acc, i) => acc + i.stockActual * i.costoUnitarioBob, 0));
  readonly insumosCriticos = computed(() => this.insumos().filter(i => i.stockActual <= i.stockMinimo));

  /** Humedad real por parcela a partir de los nodos que caen dentro de su polígono. */
  readonly humedadParcelas = computed<HumedadParcela[]>(() => {
    const nodos = this.nodosCampo();
    return this.parcelas().map(parcela => {
      const clave = layoutDeParcela(parcela.nombre)?.clave;
      const propios = nodos.filter(n => n.ultimaLectura && claveParcelaDeNodo(n) === clave);
      const humedadPct = propios.length
        ? propios.reduce((a, n) => a + n.ultimaLectura!.humedadSueloPct, 0) / propios.length
        : null;
      const deficitPct = humedadPct === null ? 0 : Math.max(0, parcela.umbralHumedadMinPct - humedadPct);
      // Reposición de la zona radicular (0.4 m) hasta el umbral + 3 % de margen.
      const objetivo = deficitPct > 0 ? deficitPct + 3 : 0;
      const volumenM3 = parcela.hectareas * 10_000 * 0.4 * (objetivo / 100);
      const horasGoteo = volumenM3 / (parcela.hectareas * 8);
      return {
        parcela, humedadPct, nodos: propios.map(n => n.codigoNodo), deficitPct,
        enRiesgo: deficitPct > 0, volumenM3, horasGoteo,
      };
    });
  });

  private toastSeq = 0;
  private pollHandle: ReturnType<typeof setInterval> | null = null;

  // --- Carga ------------------------------------------------------------------
  async cargarTodo(): Promise<void> {
    try {
      const [nodos, kpis, parcelas, operarios, insumos, labores, lotes, log, alertas] = await Promise.all([
        this.api.nodos(), this.api.kpis(), this.api.parcelas(), this.api.operarios(),
        this.api.insumos(), this.api.labores(), this.api.lotes(), this.api.logPaquetes(), this.api.alertas(),
      ]);
      this.nodos.set(nodos); this.kpis.set(kpis); this.parcelas.set(parcelas);
      this.operarios.set(operarios); this.insumos.set(insumos); this.labores.set(labores);
      this.lotes.set(lotes); this.logPaquetes.set(log); this.alertas.set(alertas);
      this.errorConexion.set(null);
      this.cargado.set(true);
    } catch (e) {
      this.errorConexion.set(this.mensajeError(e));
    }
  }

  /** Refresco de telemetría viva (red + KPIs + log + alertas). */
  async refrescarTelemetria(): Promise<void> {
    try {
      const [nodos, kpis, log, alertas] = await Promise.all([
        this.api.nodos(), this.api.kpis(), this.api.logPaquetes(), this.api.alertas(),
      ]);
      this.nodos.set(nodos); this.kpis.set(kpis); this.logPaquetes.set(log); this.alertas.set(alertas);
      this.errorConexion.set(null);
    } catch (e) {
      this.errorConexion.set(this.mensajeError(e));
    }
  }

  iniciarPolling(ms = 20_000): void {
    this.detenerPolling();
    this.pollHandle = setInterval(() => { if (!this.simulando()) void this.refrescarTelemetria(); }, ms);
  }

  detenerPolling(): void {
    if (this.pollHandle) clearInterval(this.pollHandle);
    this.pollHandle = null;
  }

  // --- Acciones de red ESP-NOW ------------------------------------------------
  /** Ventana de sincronización: anima los slots en 3D mientras la API persiste el ciclo. */
  async simularCiclo(): Promise<void> {
    if (this.simulando()) return;
    this.simulando.set(true);
    this.cascadaTick.update(v => v + 1);
    const nivelesActivos = new Set(this.nodosCampo().map(n => n.nivelCascada)).size;
    const duracionAnim = nivelesActivos * (SLOT_MS + SLOT_GAP_MS) + 900;
    try {
      await Promise.all([this.api.ejecutarCiclo(), this.esperar(duracionAnim)]);
      await this.refrescarTelemetria();
      this.toast('ok', 'Ciclo cascada completado', `GW-01 recibió ${this.nodosCampo().length} tramas agregadas (12 B c/u).`);
    } catch (e) {
      this.toast('error', 'Fallo en ciclo cascada', this.mensajeError(e));
    } finally {
      this.simulando.set(false);
      this.slotActivo.set(null);
    }
  }

  async probarAlertaPerimetral(codigo: string): Promise<void> {
    try {
      await this.api.dispararIncendio(codigo);
      this.incendioTick.update(v => ({ codigo, n: (v?.n ?? 0) + 1 }));
      await this.refrescarTelemetria();
      this.toast('error', `ALERTA MQ-2 · ${codigo}`, 'Flooding fuera de ciclo recibido por GW-01. Onda de alerta perimetral activa.');
    } catch (e) {
      this.toast('error', 'No se pudo disparar la alerta', this.mensajeError(e));
    }
  }

  async atenderAlerta(a: Alerta): Promise<void> {
    try {
      await this.api.atenderAlerta(a.id);
      await this.refrescarTelemetria();
      this.toast('ok', `Alerta #${a.id} atendida`, `Nodo ${a.nodoCodigo} normalizado.`);
    } catch (e) {
      this.toast('error', 'No se pudo atender la alerta', this.mensajeError(e));
    }
  }

  // --- Control interno --------------------------------------------------------
  async registrarLabor(l: LaborCreate): Promise<boolean> {
    try {
      const r = await this.api.crearLabor(l);
      const [insumos, labores, kpis] = await Promise.all([this.api.insumos(), this.api.labores(), this.api.kpis()]);
      this.insumos.set(insumos); this.labores.set(labores); this.kpis.set(kpis);
      const stock = r.stockRestante !== undefined ? ` · Stock restante: ${r.stockRestante}` : '';
      this.toast('ok', 'Labor registrada', `${r.insumoUtilizado}${stock} · Bs. ${r.costoTotalBob.toFixed(2)}`);
      return true;
    } catch (e) {
      this.toast('error', 'Labor rechazada', this.mensajeError(e));
      return false;
    }
  }

  async guardarInsumo(i: Omit<Insumo, 'id'> & { id?: number }): Promise<boolean> {
    try {
      if (i.id) await this.api.actualizarInsumo(i as Insumo);
      else await this.api.crearInsumo(i);
      this.insumos.set(await this.api.insumos());
      this.toast('ok', i.id ? 'Insumo actualizado' : 'Insumo registrado', i.nombre);
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo guardar el insumo', this.mensajeError(e));
      return false;
    }
  }

  async eliminarInsumo(i: Insumo): Promise<void> {
    try {
      await this.api.eliminarInsumo(i.id);
      this.insumos.set(await this.api.insumos());
      this.toast('warn', 'Insumo eliminado', i.nombre);
    } catch (e) {
      this.toast('error', 'No se pudo eliminar', this.mensajeError(e));
    }
  }

  // --- Selección / cámara -----------------------------------------------------
  seleccionarNodo(id: number | null): void {
    this.parcelaSeleccionadaId.set(null);
    this.nodoSeleccionadoId.set(id);
  }

  seleccionarParcela(id: number | null): void {
    this.nodoSeleccionadoId.set(null);
    this.parcelaSeleccionadaId.set(id);
  }

  cerrarSeleccion(): void {
    this.nodoSeleccionadoId.set(null);
    this.parcelaSeleccionadaId.set(null);
  }

  vistaGeneral(): void {
    this.cerrarSeleccion();
    this.resetCamaraTick.update(v => v + 1);
  }

  alternarVista(v: Vista): void {
    this.vista.update(actual => (actual === v ? null : v));
  }

  // --- Utilidades ----------------------------------------------------------------
  toast(tipo: Toast['tipo'], titulo: string, detalle?: string): void {
    const id = ++this.toastSeq;
    this.toasts.update(t => [...t.slice(-3), { id, tipo, titulo, detalle }]);
    setTimeout(() => this.toasts.update(t => t.filter(x => x.id !== id)), tipo === 'error' ? 7000 : 4500);
  }

  private esperar(ms: number): Promise<void> {
    return new Promise(r => setTimeout(r, ms));
  }

  private mensajeError(e: unknown): string {
    if (e instanceof HttpErrorResponse) {
      if (e.status === 0) return 'Sin conexión con la API VitiSense.';
      return (e.error && typeof e.error === 'object' && 'mensaje' in e.error)
        ? String(e.error.mensaje)
        : `HTTP ${e.status} ${e.statusText}`;
    }
    return e instanceof Error ? e.message : String(e);
  }
}
