import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { I18nService } from './i18n.service';
import { claveParcelaDeNodo, layoutDeParcela } from './layout';
import {
  Alerta, AnalisisIaResponse, BenchmarkIaResponse, CapaCalor, GatewayDispositivo,
  Insumo, Kpis, Labor, LaborCreate, Lote, LoteUpsert, Nodo, NodoUpsert,
  Operario, OperarioCreate, OrdenTrabajo, PaqueteLog, Parcela, TicketSoporteHardware, Toast, Vista,
} from './models';

export interface HumedadParcela {
  parcela: Parcela;
  humedadPct: number | null;
  nodos: string[];
  deficitPct: number;
  enRiesgo: boolean;
  volumenM3: number;
  horasGoteo: number;
}

export const SLOT_MS = 1150;
export const SLOT_GAP_MS = 250;

@Injectable({ providedIn: 'root' })
export class VitiStore {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly i18n = inject(I18nService);

  // --- Estado de datos ------------------------------------------------------
  readonly nodos = signal<Nodo[]>([]);
  readonly gateways = signal<GatewayDispositivo[]>([]);
  readonly ticketsSoporte = signal<TicketSoporteHardware[]>([]);
  readonly kpis = signal<Kpis | null>(null);
  readonly parcelas = signal<Parcela[]>([]);
  readonly operarios = signal<Operario[]>([]);
  readonly insumos = signal<Insumo[]>([]);
  readonly labores = signal<Labor[]>([]);
  readonly lotes = signal<Lote[]>([]);
  readonly ordenes = signal<OrdenTrabajo[]>([]);
  readonly logPaquetes = signal<PaqueteLog[]>([]);
  readonly alertas = signal<Alerta[]>([]);
  readonly analisisIa = signal<AnalisisIaResponse | null>(null);
  readonly benchmarkIa = signal<BenchmarkIaResponse | null>(null);
  readonly cargado = signal(false);
  readonly errorConexion = signal<string | null>(null);

  // --- Estado de UI / escena ------------------------------------------------
  readonly vista = signal<Vista | null>('ordenes');
  readonly capa = signal<CapaCalor>('humedad');
  readonly nodoSeleccionadoId = signal<number | null>(null);
  readonly parcelaSeleccionadaId = signal<number | null>(null);
  readonly simulando = signal(false);
  readonly slotActivo = signal<number | null>(null);
  readonly toasts = signal<Toast[]>([]);

  readonly cascadaTick = signal(0);
  readonly incendioTick = signal<{ codigo: string; n: number } | null>(null);
  readonly resetCamaraTick = signal(0);

  // --- Derivados ------------------------------------------------------------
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
  readonly ordenesPendientes = computed(() => this.ordenes().filter(o => o.estado !== 'Completada'));
  readonly ordenesCompletadas = computed(() => this.ordenes().filter(o => o.estado === 'Completada'));
  readonly ticketsAbiertos = computed(() => this.ticketsSoporte().filter(t => t.estado === 'Abierto'));

  readonly humedadParcelas = computed<HumedadParcela[]>(() => {
    const nodos = this.nodosCampo();
    return this.parcelas().map(parcela => {
      const clave = layoutDeParcela(parcela.nombre)?.clave;
      const propios = nodos.filter(n => n.ultimaLectura && claveParcelaDeNodo(n) === clave);
      const humedadPct = propios.length
        ? propios.reduce((a, n) => a + n.ultimaLectura!.humedadSueloPct, 0) / propios.length
        : null;
      const deficitPct = humedadPct === null ? 0 : Math.max(0, parcela.umbralHumedadMinPct - humedadPct);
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

  // --- Carga ----------------------------------------------------------------
  async cargarTodo(): Promise<void> {
    try {
      const lang = this.i18n.lang();
      const [
        nodos, gateways, kpis, parcelas, operarios, insumos,
        labores, lotes, ordenes, log, alertas, ia, bench, tickets
      ] = await Promise.all([
        this.api.nodos(), this.api.gateways(), this.api.kpis(), this.api.parcelas(),
        this.api.operarios(), this.api.insumos(), this.api.labores(), this.api.lotes(),
        this.api.ordenes(), this.api.logPaquetes(), this.api.alertas(),
        this.api.analisisIa(lang), this.api.benchmarkIa(lang),
        this.auth.canReportSupport() ? this.api.ticketsSoporte() : Promise.resolve([])
      ]);
      this.nodos.set(nodos); this.gateways.set(gateways); this.kpis.set(kpis);
      this.parcelas.set(parcelas); this.operarios.set(operarios); this.insumos.set(insumos);
      this.labores.set(labores); this.lotes.set(lotes); this.ordenes.set(ordenes);
      this.logPaquetes.set(log); this.alertas.set(alertas);
      this.analisisIa.set(ia); this.benchmarkIa.set(bench);
      this.ticketsSoporte.set(tickets);

      // Vista inicial comercial segun rol B2B
      if (this.auth.isOperario()) {
        this.vista.set('ordenes');
      } else if (this.auth.isBodega()) {
        this.vista.set('ia');
      } else {
        this.vista.set('infra');
      }

      this.errorConexion.set(null);
      this.cargado.set(true);
    } catch (e) {
      this.errorConexion.set(this.mensajeError(e));
    }
  }

  async refrescarTelemetria(): Promise<void> {
    try {
      const [nodos, gateways, kpis, log, alertas, ordenes, tickets] = await Promise.all([
        this.api.nodos(), this.api.gateways(), this.api.kpis(),
        this.api.logPaquetes(), this.api.alertas(), this.api.ordenes(),
        this.auth.canReportSupport() ? this.api.ticketsSoporte() : Promise.resolve([])
      ]);
      this.nodos.set(nodos); this.gateways.set(gateways); this.kpis.set(kpis);
      this.logPaquetes.set(log); this.alertas.set(alertas); this.ordenes.set(ordenes);
      this.ticketsSoporte.set(tickets);
      this.errorConexion.set(null);
    } catch (e) {
      this.errorConexion.set(this.mensajeError(e));
    }
  }

  async refrescarIa(): Promise<void> {
    try {
      const lang = this.i18n.lang();
      const [ia, bench] = await Promise.all([this.api.analisisIa(lang), this.api.benchmarkIa(lang)]);
      this.analisisIa.set(ia);
      this.benchmarkIa.set(bench);
    } catch (e) {
      this.toast('error', 'Error IA', this.mensajeError(e));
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

  // --- Soporte Hardware (Cliente -> Proveedor VitiSense) --------------------
  async reportarFallaHardware(codigoDispositivo: string, tipoFalla: string, descripcion: string): Promise<boolean> {
    try {
      const r = await this.api.crearTicketSoporte({ codigoDispositivo, tipoFalla, descripcion });
      this.ticketsSoporte.set(await this.api.ticketsSoporte());
      this.toast('ok', r.ticket.codigoTicket, r.mensaje);
      return true;
    } catch (e) {
      this.toast('error', 'Error ticket soporte', this.mensajeError(e));
      return false;
    }
  }

  async resolverTicketSoporte(ticket: TicketSoporteHardware, notas?: string): Promise<boolean> {
    try {
      const r = await this.api.resolverTicketSoporte(ticket.id, notas);
      await this.refrescarTelemetria();
      this.toast('ok', `${ticket.codigoTicket} · Resuelto`, r.mensaje);
      return true;
    } catch (e) {
      this.toast('error', 'Error resolviendo ticket', this.mensajeError(e));
      return false;
    }
  }

  // --- Acciones de red ESP-NOW (Solo Soporte IoT VitiSense) -----------------
  async simularCiclo(): Promise<void> {
    if (this.simulando()) return;
    this.simulando.set(true);
    this.cascadaTick.update(v => v + 1);
    const nivelesActivos = new Set(this.nodosCampo().map(n => n.nivelCascada)).size;
    const duracionAnim = nivelesActivos * (SLOT_MS + SLOT_GAP_MS) + 900;
    try {
      await Promise.all([this.api.ejecutarCiclo(), this.esperar(duracionAnim)]);
      await this.refrescarTelemetria();
      void this.refrescarIa();
      this.toast('ok', 'Ciclo cascada completado', `GW-01 recibio ${this.nodosCampo().length} tramas agregadas (12 B c/u).`);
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
      this.toast('error', `ALERTA MQ-2 · ${codigo}`, 'Flooding fuera de ciclo recibido por GW-01. Onda perimetral activa.');
    } catch (e) {
      this.toast('error', 'No se pudo disparar la alerta', this.mensajeError(e));
    }
  }

  async atenderAlerta(a: Alerta): Promise<void> {
    try {
      await this.api.atenderAlerta(a.id);
      await this.refrescarTelemetria();
      this.toast('ok', `Alerta #${a.id} resuelta`, `Nodo ${a.nodoCodigo} normalizado.`);
    } catch (e) {
      this.toast('error', 'No se pudo atender la alerta', this.mensajeError(e));
    }
  }

  // --- Gateways & Nodos Plug & Play (Solo Soporte IoT VitiSense) ------------
  async guardarGateway(g: Partial<GatewayDispositivo> & { id?: number }): Promise<boolean> {
    try {
      if (g.id) await this.api.actualizarGateway(g.id, g);
      else await this.api.crearGateway(g);
      this.gateways.set(await this.api.gateways());
      this.toast('ok', g.id ? 'Gateway actualizado' : 'Gateway registrado', `${g.codigoGateway} (${g.direccionIpLocal})`);
      return true;
    } catch (e) {
      this.toast('error', 'Error guardando gateway', this.mensajeError(e));
      return false;
    }
  }

  async rotarApiKey(gw: GatewayDispositivo): Promise<void> {
    try {
      const r = await this.api.rotarApiKeyGateway(gw.id);
      this.gateways.set(await this.api.gateways());
      this.toast('warn', `API Key rotada · ${gw.codigoGateway}`, r.mensaje);
    } catch (e) {
      this.toast('error', 'No se pudo rotar API Key', this.mensajeError(e));
    }
  }

  async sincronizarBufferOfflineDemo(gw: GatewayDispositivo): Promise<void> {
    try {
      const now = Date.now();
      const payload = {
        gatewayId: gw.codigoGateway,
        origenMemoria: 'SD_CARD_16GB_OFFLINE_BUFFER',
        paquetes: [3, 2, 1].map(idx => ({
          gatewayId: gw.codigoGateway,
          slotId: idx,
          timestampUtc: new Date(now - idx * 25 * 60 * 1000).toISOString(),
          tramas: this.nodosCampo().slice(0, 4).map(n => ({
            codigoNodo: n.codigoNodo,
            temperaturaSueloC: Number((20.2 + idx * 0.4).toFixed(1)),
            humedadSueloPct: Number((37.5 - idx * 0.8).toFixed(1)),
            temperaturaAmbienteC: 24.1,
            humedadAmbientePct: 41.0,
            gasHumoPpm: n.tieneSensorHumoMq2 ? 15.0 : 0,
            voltajeBateria: 3.92,
            porcentajeBateria: n.porcentajeBateria,
            rssiDbm: n.rssiDbm,
            flagsEstado: 4
          }))
        }))
      };
      const r = await this.api.ingestaLoteOffline(payload);
      await this.refrescarTelemetria();
      void this.refrescarIa();
      this.toast('ok', 'Buffer Edge SD sincronizado', `${r.lecturasIngestadas} lecturas historicas ordenadas (${r.duplicadasOmitidas} duplicadas omitidas).`);
    } catch (e) {
      this.toast('error', 'Fallo sincronizacion offline', this.mensajeError(e));
    }
  }

  async guardarNodo(n: NodoUpsert): Promise<boolean> {
    try {
      if (n.id) await this.api.actualizarNodo(n.id, n);
      else await this.api.crearNodo(n);
      await this.refrescarTelemetria();
      this.toast('ok', n.id ? 'Nodo actualizado' : 'Nodo registrado', `${n.codigoNodo} · Nivel ${n.nivelCascada}`);
      return true;
    } catch (e) {
      this.toast('error', 'Error guardando nodo', this.mensajeError(e));
      return false;
    }
  }

  async eliminarNodo(n: Nodo): Promise<void> {
    try {
      await this.api.eliminarNodo(n.id);
      await this.refrescarTelemetria();
      this.toast('warn', 'Nodo eliminado', n.codigoNodo);
    } catch (e) {
      this.toast('error', 'No se pudo eliminar nodo', this.mensajeError(e));
    }
  }

  // --- IA Human-in-the-Loop & Ordenes de Trabajo ----------------------------
  async decidirIa(recId: number, aprobar: boolean, comentario?: string): Promise<void> {
    try {
      const matricula = this.auth.currentUser()?.matriculaProfesional;
      const r = await this.api.decidirRecomendacionIa(recId, { aprobar, matriculaFirma: matricula, comentario });
      await Promise.all([this.refrescarIa(), this.refrescarTelemetria()]);
      this.toast('ok', aprobar ? 'Recomendacion IA aprobada' : 'Recomendacion IA rechazada', r.mensaje);
    } catch (e) {
      this.toast('error', 'Error procesando decision IA', this.mensajeError(e));
    }
  }

  async completarOrden(orden: OrdenTrabajo, horasReales?: number, cantidadUsada?: number, notas?: string): Promise<boolean> {
    try {
      const r = await this.api.completarOrden(orden.id, { horasReales, cantidadUsada, notasOperario: notas });
      const [ordenes, labores, insumos] = await Promise.all([
        this.api.ordenes(), this.api.labores(), this.api.insumos()
      ]);
      this.ordenes.set(ordenes); this.labores.set(labores); this.insumos.set(insumos);
      await this.refrescarTelemetria();
      void this.refrescarIa();
      const detalle = this.auth.canViewCosts()
        ? `Stock actualizado · Costo: Bs. ${r.costoTotalBob.toFixed(2)}`
        : 'Stock descontado y bitacora auditada.';
      this.toast('ok', `Orden ${orden.codigoOrden} completada`, detalle);
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo completar orden', this.mensajeError(e));
      return false;
    }
  }

  // --- Control interno ------------------------------------------------------
  async registrarLabor(l: LaborCreate): Promise<boolean> {
    try {
      const r = await this.api.crearLabor(l);
      const [insumos, labores, kpis] = await Promise.all([this.api.insumos(), this.api.labores(), this.api.kpis()]);
      this.insumos.set(insumos); this.labores.set(labores); this.kpis.set(kpis);
      await this.refrescarTelemetria();
      void this.refrescarIa();
      const stock = r.stockRestante !== undefined ? ` · Stock restante: ${r.stockRestante}` : '';
      const costoStr = this.auth.canViewCosts() ? ` · Bs. ${r.costoTotalBob.toFixed(2)}` : '';
      this.toast('ok', 'Labor registrada', `${r.insumoUtilizado}${stock}${costoStr}`);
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

  async guardarLote(l: LoteUpsert): Promise<boolean> {
    try {
      if (l.id) await this.api.actualizarLote(l.id, l);
      else await this.api.crearLote(l);
      const [lotes, kpis] = await Promise.all([this.api.lotes(), this.api.kpis()]);
      this.lotes.set(lotes);
      this.kpis.set(kpis);
      void this.refrescarIa();
      this.toast('ok', l.id ? 'Lote actualizado' : 'Lote registrado', `${l.codigoLote} · ${l.gradosBrixActuales.toFixed(1)} Brix`);
      return true;
    } catch (e) {
      this.toast('error', 'Error guardando lote', this.mensajeError(e));
      return false;
    }
  }

  async eliminarLote(l: Lote): Promise<void> {
    try {
      await this.api.eliminarLote(l.id);
      const [lotes, kpis] = await Promise.all([this.api.lotes(), this.api.kpis()]);
      this.lotes.set(lotes);
      this.kpis.set(kpis);
      void this.refrescarIa();
      this.toast('warn', 'Lote eliminado', l.codigoLote);
    } catch (e) {
      this.toast('error', 'No se pudo eliminar el lote', this.mensajeError(e));
    }
  }

  async crearOperario(o: OperarioCreate): Promise<boolean> {
    try {
      const creado = await this.api.crearOperario(o);
      this.operarios.set(await this.api.operarios());
      this.toast('ok', 'Operario registrado', `${creado.nombre} (${creado.cargo})`);
      return true;
    } catch (e) {
      this.toast('error', 'Error registrando operario', this.mensajeError(e));
      return false;
    }
  }

  async actualizarUmbralParcela(parcela: Parcela, umbralHumedadMinPct: number): Promise<boolean> {
    try {
      const r = await this.api.actualizarUmbralParcela(parcela.id, umbralHumedadMinPct);
      const [parcelas, kpis] = await Promise.all([this.api.parcelas(), this.api.kpis()]);
      this.parcelas.set(parcelas);
      this.kpis.set(kpis);
      void this.refrescarIa();
      this.toast('ok', 'Umbral actualizado', r.mensaje);
      return true;
    } catch (e) {
      this.toast('error', 'Error actualizando umbral', this.mensajeError(e));
      return false;
    }
  }

  // --- Seleccion / camara ---------------------------------------------------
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

  // --- Utilidades -----------------------------------------------------------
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
      if (e.status === 0) return 'Sin conexion con la API VitiSense.';
      return (e.error && typeof e.error === 'object' && 'mensaje' in e.error)
        ? String(e.error.mensaje)
        : `HTTP ${e.status} ${e.statusText}`;
    }
    return e instanceof Error ? e.message : String(e);
  }
}
