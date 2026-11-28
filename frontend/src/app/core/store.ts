import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { I18nService } from './i18n.service';
import { parcelaIdDeNodo, parsePoligono } from './layout';
import {
  Alerta, AnalisisIaResponse, BenchmarkIaResponse, CapaCalor, CrearFincaDto, FincaVinedo, GatewayDispositivo,
  Insumo, Kpis, Labor, LaborCreate, Lote, LoteUpsert, Nodo, NodoUpsert,
  Operario, OperarioCreate, OrdenTrabajo, PaqueteLog, Parcela, ParcelaUpsert, TicketSoporteHardware, Toast, Vista, nodoOperativo,
  HistorialCuartel,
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

  // --- Estado Multi-Finca ---------------------------------------------------
  readonly fincas = signal<FincaVinedo[]>([]);
  readonly fincaActivaId = signal<number | null>(null);
  readonly fincaActiva = computed(() => {
    const list = this.fincas();
    const id = this.fincaActivaId();
    return list.find(f => f.id === id) ?? list[0] ?? null;
  });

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
  readonly historialCuarteles = signal<HistorialCuartel[]>([]);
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
  readonly cambiarFincaTick = signal(0);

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
  readonly gastoLaboresBob = computed(() =>
    this.labores().reduce((acc, l) => acc + (l.costoTotalBob || 0), 0));
  readonly insumosCriticos = computed(() => this.insumos().filter(i => i.stockActual <= i.stockMinimo));
  readonly ordenesPendientes = computed(() => this.ordenes().filter(o => o.estado !== 'Completada'));
  readonly ordenesCompletadas = computed(() => this.ordenes().filter(o => o.estado === 'Completada'));
  readonly ticketsAbiertos = computed(() => this.ticketsSoporte().filter(t => t.estado === 'Abierto'));

  readonly humedadParcelas = computed<HumedadParcela[]>(() => {
    const nodos = this.nodosCampo();
    const finca = this.fincaActiva();
    const parcelas = this.parcelas();
    const perfil = finca?.perfilTopografico ?? 'PoligonoQuebrada';
    const poly = parsePoligono(finca?.verticesPoligonoJson, perfil);

    return parcelas.map(parcela => {
      const propios = nodos.filter(
        n => n.ultimaLectura && nodoOperativo(n) && parcelaIdDeNodo(n, parcelas, poly, perfil) === parcela.id
      );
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

  // --- Carga y Cambio Multi-Finca -------------------------------------------
  async cargarTodo(): Promise<void> {
    if (!this.auth.isAuthenticated()) return;
    try {
      const fincas = await this.api.fincas();
      if (!this.auth.isAuthenticated()) return;
      this.fincas.set(fincas);

      let fId = this.fincaActivaId();
      if (!fId || !fincas.some(f => f.id === fId)) {
        fId = fincas[0]?.id ?? null;
        this.fincaActivaId.set(fId);
      }

      await this.cargarDatosDeFinca(fId);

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

  async seleccionarFinca(fincaId: number): Promise<void> {
    if (this.fincaActivaId() === fincaId) return;
    this.cerrarSeleccion();
    this.fincaActivaId.set(fincaId);
    try {
      await this.cargarDatosDeFinca(fincaId);
      this.cambiarFincaTick.update(v => v + 1);
      const finca = this.fincaActiva();
      if (finca) {
        this.toast('ok', finca.nombre, `${finca.ubicacionTarija} · ${finca.superficieHa} ha · ${finca.gatewayAsignado}`);
      }
    } catch (e) {
      this.toast('error', 'Error cambiando de finca', this.mensajeError(e));
    }
  }

  async crearFinca(dto: CrearFincaDto): Promise<boolean> {
    try {
      const r = await this.api.crearFinca(dto);
      const fincas = await this.api.fincas();
      this.fincas.set(fincas);
      this.cerrarSeleccion();
      this.fincaActivaId.set(r.finca.id);
      await this.cargarDatosDeFinca(r.finca.id);
      this.cambiarFincaTick.update(v => v + 1);
      this.toast('ok', r.finca.nombre, r.mensaje);
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo registrar la finca', this.mensajeError(e));
      return false;
    }
  }

  private async cargarDatosDeFinca(fincaId: number | null): Promise<void> {
    const lang = this.i18n.lang();
    const [
      nodos, gateways, kpis, parcelas, operarios, insumos,
      labores, lotes, ordenes, log, alertas, ia, bench, tickets
    ] = await Promise.all([
      this.api.nodos(fincaId), this.api.gateways(), this.api.kpis(fincaId), this.api.parcelas(fincaId),
      this.api.operarios(fincaId), this.api.insumos(), this.api.labores(fincaId), this.api.lotes(fincaId),
      this.api.ordenes(fincaId), this.api.logPaquetes(40, fincaId), this.api.alertas(fincaId),
      this.auth.canApproveIa() ? this.api.analisisIa(lang, fincaId) : Promise.resolve(null),
      this.auth.canApproveIa() ? this.api.benchmarkIa(lang, fincaId) : Promise.resolve(null),
      this.auth.canReportSupport() ? this.api.ticketsSoporte() : Promise.resolve([])
    ]);
    this.nodos.set(nodos); this.gateways.set(gateways); this.kpis.set(kpis);
    this.parcelas.set(parcelas); this.operarios.set(operarios); this.insumos.set(insumos);
    this.labores.set(labores); this.lotes.set(lotes); this.ordenes.set(ordenes);
    this.logPaquetes.set(log); this.alertas.set(alertas);
    this.analisisIa.set(ia); this.benchmarkIa.set(bench);
    this.ticketsSoporte.set(tickets);
  }

  /** Historial productivo por cuartel (ultimos 7 dias de datos medidos). */
  async refrescarHistorial(): Promise<void> {
    try {
      const fId = this.fincaActivaId();
      const r = await this.api.historialCuarteles(fId, 7);
      if (this.fincaActivaId() === fId) this.historialCuarteles.set(r.cuarteles);
    } catch {
      // Se reintenta en el siguiente ciclo
    }
  }

  /** Refresco liviano del Monitor en vivo: solo nodos y ultimas lecturas de la finca activa. */
  async refrescarVivo(): Promise<void> {
    try {
      const fId = this.fincaActivaId();
      const [nodos, log] = await Promise.all([this.api.nodos(fId), this.api.logPaquetes(60, fId)]);
      if (this.fincaActivaId() !== fId) return;
      this.nodos.set(nodos);
      this.logPaquetes.set(log);
    } catch {
      // Se reintenta en el siguiente ciclo
    }
  }

  async refrescarTelemetria(): Promise<void> {
    try {
      const fId = this.fincaActivaId();
      const [nodos, gateways, kpis, log, alertas, ordenes, tickets, labores] = await Promise.all([
        this.api.nodos(fId), this.api.gateways(), this.api.kpis(fId),
        this.api.logPaquetes(40, fId), this.api.alertas(fId), this.api.ordenes(fId),
        this.auth.canReportSupport() ? this.api.ticketsSoporte() : Promise.resolve([]),
        this.api.labores(fId)
      ]);
      this.nodos.set(nodos); this.gateways.set(gateways); this.kpis.set(kpis);
      this.logPaquetes.set(log); this.alertas.set(alertas); this.ordenes.set(ordenes);
      this.ticketsSoporte.set(tickets);
      // Incluye el estado de verificacion de riegos con sensor real (control interno en vivo)
      this.labores.set(labores);
      this.errorConexion.set(null);
    } catch (e) {
      this.errorConexion.set(this.mensajeError(e));
    }
  }

  async refrescarIa(): Promise<void> {
    if (this.auth.isOperario()) return;
    try {
      const lang = this.i18n.lang();
      const fId = this.fincaActivaId();
      const [ia, bench] = await Promise.all([this.api.analisisIa(lang, fId), this.api.benchmarkIa(lang, fId)]);
      this.analisisIa.set(ia);
      this.benchmarkIa.set(bench);
    } catch (e) {
      this.toast('error', 'Error IA', this.mensajeError(e));
    }
  }

  /**
   * Recalculo silencioso del Copiloto local (riesgo de Mildiu, proyecciones) para el polling.
   * Solo roles con acceso a IA; sin benchmark ni toasts para no saturar la UI ni el pool de conexiones.
   */
  async refrescarAnalisisIaSilencioso(): Promise<void> {
    if (!this.auth.canApproveIa() || this.iaEnCurso) return;
    this.iaEnCurso = true;
    try {
      const fId = this.fincaActivaId();
      const ia = await this.api.analisisIa(this.i18n.lang(), fId);
      if (this.fincaActivaId() === fId) this.analisisIa.set(ia);
    } catch {
      // Se reintenta en el siguiente ciclo
    } finally {
      this.iaEnCurso = false;
    }
  }
  private iaEnCurso = false;

  /**
   * Telemetria casi en tiempo real (cada `ms`) y recalculo del Copiloto local como maximo cada 15 s,
   * para no saturar el pool de conexiones del Session pooler.
   */
  iniciarPolling(ms = 5_000): void {
    this.detenerPolling();
    const ciclosIa = Math.max(1, Math.round(15_000 / ms));
    let tick = 0;
    this.pollHandle = setInterval(() => {
      if (this.simulando()) return;
      void this.refrescarTelemetria();
      if (tick++ % ciclosIa === 0) void this.refrescarAnalisisIaSilencioso();
    }, ms);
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
    const gwCode = this.fincaActiva()?.gatewayAsignado ?? 'GW-01';
    try {
      await Promise.all([this.api.ejecutarCiclo(this.fincaActivaId()), this.esperar(duracionAnim)]);
      await this.refrescarTelemetria();
      void this.refrescarIa();
      this.toast('ok', 'Ciclo cascada completado', `${gwCode} recibio ${this.nodosCampo().length} tramas agregadas (12 B c/u).`);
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
      const gwCode = this.fincaActiva()?.gatewayAsignado ?? 'GW-01';
      this.toast('error', `ALERTA MQ-2 · ${codigo}`, `Flooding fuera de ciclo recibido por ${gwCode}. Onda perimetral activa.`);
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
            lluviaMm: 0.0,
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
      const payload: NodoUpsert = { ...n, fincaId: n.fincaId ?? this.fincaActivaId() ?? 1 };
      if (payload.id) await this.api.actualizarNodo(payload.id, payload);
      else await this.api.crearNodo(payload);
      await this.refrescarTelemetria();
      this.toast('ok', payload.id ? 'Nodo actualizado' : 'Nodo registrado', `${payload.codigoNodo} · Nivel ${payload.nivelCascada}`);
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
      const fId = this.fincaActivaId();
      const r = await this.api.completarOrden(orden.id, { horasReales, cantidadUsada, notasOperario: notas });
      const [ordenes, labores, insumos] = await Promise.all([
        this.api.ordenes(fId), this.api.labores(fId), this.api.insumos()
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
      const fId = this.fincaActivaId();
      const r = await this.api.crearLabor(l);
      const [insumos, labores, kpis] = await Promise.all([
        this.api.insumos(), this.api.labores(fId), this.api.kpis(fId)
      ]);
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
      const fId = this.fincaActivaId();
      const guardado = i.id
        ? await this.api.actualizarInsumo(i as Insumo)
        : await this.api.crearInsumo(i);
      const [insumos, kpis] = await Promise.all([this.api.insumos(), this.api.kpis(fId)]);
      this.insumos.set(insumos);
      this.kpis.set(kpis);
      this.toast(
        'ok',
        i.id ? 'Insumo actualizado' : 'Insumo registrado',
        `${guardado.nombre} (${guardado.stockActual} ${guardado.unidad})`
      );
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo guardar el insumo', this.mensajeError(e));
      return false;
    }
  }

  async reponerInsumo(
    insumo: Insumo,
    cantidadAgregada: number,
    nuevoCostoUnitarioBs?: number | null
  ): Promise<boolean> {
    try {
      const fId = this.fincaActivaId();
      const payload: { cantidadAgregada: number; nuevoCostoUnitarioBs?: number } = {
        cantidadAgregada
      };
      if (nuevoCostoUnitarioBs !== null && nuevoCostoUnitarioBs !== undefined && !Number.isNaN(nuevoCostoUnitarioBs)) {
        payload.nuevoCostoUnitarioBs = nuevoCostoUnitarioBs;
      }
      const res = await this.api.reponerInsumo(insumo.id, payload);
      const [insumos, kpis] = await Promise.all([this.api.insumos(), this.api.kpis(fId)]);
      this.insumos.set(insumos);
      this.kpis.set(kpis);
      this.toast('ok', 'Stock repuesto', res.mensaje);
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo reponer el stock', this.mensajeError(e));
      return false;
    }
  }

  async eliminarInsumo(i: Insumo): Promise<void> {
    try {
      const fId = this.fincaActivaId();
      await this.api.eliminarInsumo(i.id);
      const [insumos, kpis] = await Promise.all([this.api.insumos(), this.api.kpis(fId)]);
      this.insumos.set(insumos);
      this.kpis.set(kpis);
      this.toast('warn', 'Insumo eliminado', i.nombre);
    } catch (e) {
      this.toast('error', 'No se pudo eliminar', this.mensajeError(e));
    }
  }

  async guardarLote(l: LoteUpsert): Promise<boolean> {
    try {
      const fId = this.fincaActivaId();
      if (l.id) await this.api.actualizarLote(l.id, l);
      else await this.api.crearLote(l);
      const [lotes, kpis] = await Promise.all([this.api.lotes(fId), this.api.kpis(fId)]);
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
      const fId = this.fincaActivaId();
      await this.api.eliminarLote(l.id);
      const [lotes, kpis] = await Promise.all([this.api.lotes(fId), this.api.kpis(fId)]);
      this.lotes.set(lotes);
      this.kpis.set(kpis);
      void this.refrescarIa();
      this.toast('warn', 'Lote eliminado', l.codigoLote);
    } catch (e) {
      this.toast('error', 'No se pudo eliminar el lote', this.mensajeError(e));
    }
  }

  async crearOperario(o: OperarioCreate, id?: number, onPhoneError?: (mensaje: string) => void): Promise<boolean> {
    try {
      const creado = id ? await this.api.actualizarOperario(id, o) : await this.api.crearOperario(o);
      this.operarios.set(await this.api.operarios(this.fincaActivaId()));
      this.toast('ok', id ? 'Operario actualizado' : 'Operario registrado', `${creado.nombre} (${creado.cargo})`);
      return true;
    } catch (e) {
      if ((e as { error?: { campo?: string } }).error?.campo === 'telefono') onPhoneError?.(this.mensajeError(e));
      this.toast('error', 'Error registrando operario', this.mensajeError(e));
      return false;
    }
  }

  async guardarParcela(p: ParcelaUpsert, id?: number): Promise<boolean> {
    try {
      if (id) await this.api.actualizarParcela(id, p);
      else await this.api.crearParcela(p);
      const fId = this.fincaActivaId();
      this.fincas.set(await this.api.fincas());
      await this.cargarDatosDeFinca(fId);
      this.cerrarSeleccion();
      this.cambiarFincaTick.update(v => v + 1);
      this.toast('ok', id ? 'Parcela actualizada' : 'Parcela registrada', p.nombre);
      return true;
    } catch (e) {
      this.toast('error', 'No se pudo guardar la parcela', this.mensajeError(e));
      return false;
    }
  }

  async actualizarUmbralParcela(parcela: Parcela, umbralHumedadMinPct: number): Promise<boolean> {
    try {
      const fId = this.fincaActivaId();
      const r = await this.api.actualizarUmbralParcela(parcela.id, umbralHumedadMinPct);
      const [parcelas, kpis] = await Promise.all([this.api.parcelas(fId), this.api.kpis(fId)]);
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
      const body = e.error;
      if (body && typeof body === 'object') {
        const obj = body as Record<string, unknown>;
        if (typeof obj['mensaje'] === 'string' && obj['mensaje'].trim()) {
          return obj['mensaje'].trim();
        }
        if (typeof obj['message'] === 'string' && obj['message'].trim()) {
          return obj['message'].trim();
        }
        if (obj['errors'] && typeof obj['errors'] === 'object') {
          const detalles = Object.entries(obj['errors'] as Record<string, unknown>)
            .flatMap(([campo, vals]) => Array.isArray(vals) ? vals.map(v => `${campo}: ${v}`) : [`${campo}: ${vals}`]);
          if (detalles.length > 0) return detalles.join(' | ');
        }
        if (typeof obj['detail'] === 'string' && obj['detail'].trim()) {
          return obj['detail'].trim();
        }
        if (typeof obj['title'] === 'string' && obj['title'].trim()) {
          return `${obj['title'].trim()} (HTTP ${e.status})`;
        }
      }
      if (typeof body === 'string' && body.trim()) {
        const clean = body.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
        if (clean) return clean.slice(0, 220);
      }
      if (e.status === 403) {
        return 'Acceso denegado (HTTP 403): su rol no tiene permiso para esta operacion.';
      }
      if (e.status === 401) {
        return 'Sesion expirada o no autorizada (HTTP 401). Vuelva a iniciar sesion.';
      }
      if (e.status === 0) {
        return `No se pudo conectar con la API VitiSense (${e.statusText || 'HTTP 0'}). Verifique que el servidor backend este activo.`;
      }
      return `HTTP ${e.status} ${e.statusText || 'Error del servidor'}`.trim();
    }
    return e instanceof Error ? e.message : String(e);
  }
}
