import { CommonModule } from '@angular/common';
import { AfterViewInit, Component, ElementRef, OnDestroy, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { I18nService } from '../core/i18n.service';
import { LEYENDAS, riesgoBotrytisPct, riesgoMildiuPct, riesgoOidioPct } from '../core/layout';
import {
  CampoEstado, CampoEnlaces, CampoMapa, CampoOperario, CampoResumen, CapaCalor, EstadoNodo, GatewayDiagnostico,
  GatewayDispositivo, Insumo, InvitacionTelegram, LaborCreate, Lote, Nodo, NodoUpsert, Operario, OrdenTrabajo,
  Parcela, PerfilTopografico, TicketSoporteHardware, Vista, nodoOperativo
} from '../core/models';
import { VitiStore } from '../core/store';
import { SantaAnaComponent } from '../santa-ana/santa-ana.component';
import { codificarTrama } from '../core/trama';

@Component({
  selector: 'app-hud',
  standalone: true,
  imports: [CommonModule, FormsModule, SantaAnaComponent],
  templateUrl: './hud.component.html',
  styleUrls: ['./hud.component.css']
})
export class HudComponent implements AfterViewInit, OnDestroy {
  private readonly host: ElementRef<HTMLElement> = inject(ElementRef);
  private topbarObserver?: ResizeObserver;
  readonly store = inject(VitiStore);
  readonly auth = inject(AuthService);
  readonly i18n = inject(I18nService);
  private readonly api = inject(ApiService);
  readonly Math = Math;

  // Sub-navegacion de modulos complejos
  readonly subtabIa = signal<'prediccion' | 'benchmark' | 'etica'>('prediccion');
  readonly subtabInfra = signal<'gateways' | 'nodos' | 'tickets'>('gateways');

  // --- Monitor en vivo del hardware real (mismos campos que la API del nodo) ----------------
  /** Reloj de 1 s para "ultima lectura hace X s". */
  readonly ahoraMs = signal(Date.now());
  private relojHandle = setInterval(() => this.ahoraMs.set(Date.now()), 1000);
  private vivoHandle: ReturnType<typeof setInterval> | null = null;
  private historialHandle: ReturnType<typeof setInterval> | null = null;

  /** Nodos operativos de la finca activa con su ultima lectura. */
  readonly nodosVivo = computed(() =>
    this.store.nodosCampo()
      .filter(n => nodoOperativo(n))
      .sort((a, b) => a.codigoNodo.localeCompare(b.codigoNodo, undefined, { numeric: true }))
  );

  /** Ultimas lecturas recibidas por el enlace en vivo (las que traen el dato crudo del sensor). */
  readonly lecturasVivo = computed(() =>
    this.store.logPaquetes().filter(l => l.humedadSueloCrudaPct != null).slice(0, 20)
  );

  /** Nodo con datos reales del hardware: su ultima lectura llego por el enlace en vivo. */
  esNodoReal(n: Nodo | null | undefined): boolean {
    return n?.ultimaLectura?.humedadSueloCrudaPct != null;
  }

  /**
   * Capas del filtro del Gemelo 3D: solo las que algun nodo operativo de la finca mide de verdad.
   * Temperatura de suelo y MQ-2 desaparecen si ningun nodo envia esos datos.
   */
  readonly capasDisponibles = computed<CapaCalor[]>(() => {
    const lecturas = this.nodosVivo().map(n => n.ultimaLectura).filter(l => !!l);
    const capas: CapaCalor[] = ['humedad', 'drenaje', 'humAire', 'tempAire', 'mildiu', 'oidio', 'botrytis', 'helada'];
    if (lecturas.some(l => l!.temperaturaSueloC != null)) capas.push('temperatura');
    if (lecturas.some(l => l!.gasHumoPpm != null)) capas.push('riesgo');
    return capas;
  });

  /** Hay al menos un nodo operativo cuya bateria no es real (nodo de demo con sensor de bateria). */
  readonly hayDatosBateria = computed(() => this.nodosVivo().some(n => !this.esNodoReal(n)));

  /** Valor real del nodo para la capa activa, con su unidad (panel en vivo del 3D). */
  valorCapa(n: Nodo, capa: CapaCalor): string {
    const l = n.ultimaLectura;
    if (!l) return '--';
    switch (capa) {
      case 'humedad':
      case 'drenaje': return `${l.humedadSueloPct.toFixed(1)} %`;
      case 'humAire': return `${l.humedadAmbientePct.toFixed(0)} %`;
      case 'tempAire': return `${l.temperaturaAmbienteC.toFixed(1)} °C`;
      case 'temperatura': return l.temperaturaSueloC == null ? '--' : `${l.temperaturaSueloC.toFixed(1)} °C`;
      case 'mildiu': return `${riesgoMildiuPct(l).toFixed(0)} %`;
      case 'oidio': return `${riesgoOidioPct(l).toFixed(0)} %`;
      case 'botrytis': return `${riesgoBotrytisPct(l).toFixed(0)} %`;
      case 'helada': return `${l.temperaturaAmbienteC.toFixed(1)} °C`;
      case 'riesgo': return l.gasHumoPpm == null ? '--' : `${l.gasHumoPpm.toFixed(0)} ppm`;
    }
  }

  /** Nivel de alerta del valor para colorear el panel: 'ok' | 'warn' | 'alto'. */
  nivelCapa(n: Nodo, capa: CapaCalor): 'ok' | 'warn' | 'alto' {
    const l = n.ultimaLectura;
    if (!l) return 'ok';
    switch (capa) {
      case 'humedad': return l.humedadSueloPct < 30 ? 'alto' : l.humedadSueloPct < 36 ? 'warn' : 'ok';
      case 'drenaje': return l.humedadSueloPct >= 85 ? 'alto' : l.humedadSueloPct >= 75 ? 'warn' : 'ok';
      case 'mildiu': { const r = riesgoMildiuPct(l); return r >= 75 ? 'alto' : r >= 55 ? 'warn' : 'ok'; }
      case 'oidio': { const r = riesgoOidioPct(l); return r >= 75 ? 'alto' : r >= 55 ? 'warn' : 'ok'; }
      case 'botrytis': { const r = riesgoBotrytisPct(l); return r >= 75 ? 'alto' : r >= 55 ? 'warn' : 'ok'; }
      case 'helada': return l.temperaturaAmbienteC <= 2 ? 'alto' : l.temperaturaAmbienteC <= 5 ? 'warn' : 'ok';
      case 'tempAire': return l.temperaturaAmbienteC >= 32 ? 'alto' : l.temperaturaAmbienteC >= 28 ? 'warn' : 'ok';
      case 'humAire': return l.humedadAmbientePct >= 85 ? 'alto' : l.humedadAmbientePct >= 70 ? 'warn' : 'ok';
      case 'riesgo': { const g = l.gasHumoPpm ?? 0; return g >= 120 ? 'alto' : g >= 60 ? 'warn' : 'ok'; }
      default: return 'ok';
    }
  }

  onCambiarCapa(event: Event): void {
    this.cambiarCapa((event.target as HTMLSelectElement).value as CapaCalor);
  }

  /**
   * Diagnostico de calidad del dato real (ayuda a calibrar en campo): saturacion del sensor de suelo,
   * valor crudo congelado y diferencia de temperatura del aire con los demas nodos.
   */
  avisosCalidad(n: Nodo): string[] {
    const l = n.ultimaLectura;
    if (!l || l.humedadSueloCrudaPct == null) return [];
    const avisos: string[] = [];
    if (l.humedadSueloCrudaPct >= 95) avisos.push(this.i18n.t('calidad.saturado'));
    const crudos = this.store.logPaquetes()
      .filter(p => p.codigoNodo === n.codigoNodo && p.sueloRawAdc != null)
      .slice(0, 8)
      .map(p => p.sueloRawAdc);
    if (crudos.length >= 8 && crudos.every(v => v === crudos[0])) avisos.push(this.i18n.t('calidad.congelado'));
    const otros = this.nodosVivo().filter(o => o.id !== n.id && this.esNodoReal(o) && o.ultimaLectura);
    if (otros.length > 0) {
      const prom = otros.reduce((a, o) => a + o.ultimaLectura!.temperaturaAmbienteC, 0) / otros.length;
      if (Math.abs(l.temperaturaAmbienteC - prom) > 5) avisos.push(this.i18n.t('calidad.tempDiferente'));
    }
    return avisos;
  }

  segundosDesde(utc?: string): number | null {
    if (!utc) return null;
    return Math.max(0, Math.round((this.ahoraMs() - new Date(utc).getTime()) / 1000));
  }

  /** Hora local en formato AAAA-MM-DD HH:MM:SS, igual que el monitor del hardware. */
  horaLocal(utc?: string): string {
    if (!utc) return '--';
    const d = new Date(utc);
    const p = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
  }

  // Modo de interfaz: Dashboard Operativo (por defecto) o Gemelo Digital 3D a pantalla completa
  readonly vistaActual = signal<'dashboard' | '3d'>('dashboard');

  verGemelo3d(): void {
    this.vistaActual.set('3d');
    this.store.vistaGeneral();
  }

  volverDashboard(): void {
    this.store.cerrarSeleccion();
    this.vistaActual.set('dashboard');
  }

  /** Abre el Resumen / Trazabilidad de Lotes (modulo por defecto del dashboard). */
  verResumen(): void {
    this.store.vista.set(null);
    this.vistaActual.set('dashboard');
  }

  // KPI: riesgo fungico maximo (Mildiu prioritario) de la ultima corrida del motor IA local
  readonly riesgoMildiu = computed<{ pct: number; parcela: string; plaga: string } | null>(() => {
    const preds = this.store.analisisIa()?.predicciones ?? [];
    if (preds.length === 0) return null;
    const mildiu = preds.filter(p => p.plagaObjetivo.toLowerCase().includes('mildiu'));
    const base = mildiu.length > 0 ? mildiu : preds;
    const max = base.reduce((a, b) => (b.indiceRiesgoFungicoPct > a.indiceRiesgoFungicoPct ? b : a));
    return { pct: Math.round(max.indiceRiesgoFungicoPct), parcela: max.parcelaNombre, plaga: max.plagaObjetivo };
  });

  /** Nodo Gateway (nivel 0) de la finca activa: estado visible para todos los roles, sin IPs ni claves. */
  readonly nodoGateway = computed<Nodo | null>(() => this.store.nodos().find(n => n.nivelCascada === 0) ?? null);

  etiquetaAlerta(tipo: string): string {
    const clave = 'alertType.' + tipo;
    const texto = this.i18n.t(clave);
    return texto === clave ? this.i18n.tv(tipo) : texto;
  }

  readonly alertasRecientes = computed(() =>
    [...this.store.alertas()]
      .sort((a, b) => b.fechaHoraUtc.localeCompare(a.fechaHoraUtc))
      .slice(0, 6)
  );

  /**
   * Trazabilidad P2: cada lote de vendimia enlazado con su cuartel, humedad actual medida por los
   * nodos, riesgo fungico IA y la ultima labor registrada en ese cuartel (sin costos en Bs.).
   */
  readonly trazabilidadLotes = computed(() => {
    const humedades = this.store.humedadParcelas();
    const preds = this.store.analisisIa()?.predicciones ?? [];
    const labores = this.store.labores();
    return this.store.lotes().map(l => {
      const laboresCuartel = labores
        .filter(lb => lb.parcelaId === l.parcelaId)
        .sort((a, b) => b.fechaUtc.localeCompare(a.fechaUtc));
      const pred = preds.find(p => p.parcelaId === l.parcelaId);
      const hum = humedades.find(h => h.parcela.id === l.parcelaId);
      return {
        lote: l,
        humedadPct: hum ? hum.humedadPct : null,
        riesgoPct: pred ? Math.round(pred.indiceRiesgoFungicoPct) : null,
        totalLabores: laboresCuartel.length,
        ultimaLabor: laboresCuartel[0] ?? null
      };
    });
  });

  // Gestion Multi-Finca (Selector + Modal Nueva Finca)
  readonly mostrarModalFinca = signal(false);
  readonly guardandoFinca = signal(false);
  fincaNombre = '';
  fincaUbicacion = 'Calamuchita, Tarija';
  fincaSuperficie = 9.5;
  fincaVariedad = 'Malbec';
  fincaPerfil: PerfilTopografico = 'ValleEnL';

  constructor() {
    // Historial productivo por cuartel (P2) mientras el Resumen esta abierto
    effect(() => {
      const abierto = this.store.vista() === null && this.vistaActual() === 'dashboard';
      this.store.fincaActivaId();
      if (abierto && !this.historialHandle) {
        void this.store.refrescarHistorial();
        this.historialHandle = setInterval(() => void this.store.refrescarHistorial(), 30000);
      } else if (!abierto && this.historialHandle) {
        clearInterval(this.historialHandle);
        this.historialHandle = null;
      } else if (abierto) {
        void this.store.refrescarHistorial();
      }
    });
    // Si la capa elegida ya no tiene datos reales en la finca activa, volver a humedad de suelo
    effect(() => {
      const disponibles = this.capasDisponibles();
      if (this.store.nodos().length > 0 && !disponibles.includes(untracked(this.store.capa))) {
        this.store.capa.set('humedad');
      }
    });
    // Monitor en vivo o Gemelo 3D abiertos: nodos y lecturas cada 2 s (ademas del polling general)
    effect(() => {
      const abierto = (this.store.vista() === 'vivo' && this.vistaActual() === 'dashboard') || this.vistaActual() === '3d';
      if (abierto && !this.vivoHandle) {
        void this.store.refrescarVivo();
        this.vivoHandle = setInterval(() => void this.store.refrescarVivo(), 2000);
      } else if (!abierto && this.vivoHandle) {
        clearInterval(this.vivoHandle);
        this.vivoHandle = null;
      }
    });
    // Al seleccionar un nodo o cuartel (desde un modulo o el arbol ESP-NOW) se abre el Gemelo 3D
    effect(() => {
      const nodo = this.store.nodoSeleccionadoId();
      const parcela = this.store.parcelaSeleccionadaId();
      if ((nodo !== null || parcela !== null) && untracked(this.vistaActual) === 'dashboard') {
        this.vistaActual.set('3d');
      }
    });
    // Sincronizar selects de parcela cuando cambia la finca activa
    effect(() => {
      const parcelas = this.store.parcelas();
      if (parcelas.length > 0) {
        if (!parcelas.some(p => p.id === Number(this.nuevaLaborParcelaId))) {
          this.nuevaLaborParcelaId = parcelas[0].id;
        }
        if (!parcelas.some(p => p.id === Number(this.nuevaOrdenParcelaId))) {
          this.nuevaOrdenParcelaId = parcelas[0].id;
        }
        if (!parcelas.some(p => p.id === Number(this.loteParcelaId))) {
          this.loteParcelaId = parcelas[0].id;
        }
      }
    });
    effect(() => {
      const operarios = this.store.operarios();
      if (!operarios.some(o => o.id === Number(this.nuevaLaborOperarioId))) this.nuevaLaborOperarioId = operarios[0]?.id ?? 0;
      if (!operarios.some(o => o.id === Number(this.nuevaOrdenOperarioId))) this.nuevaOrdenOperarioId = null;
    });
  }

  ngAfterViewInit(): void {
    const topbar = this.host.nativeElement.querySelector<HTMLElement>('.tactical-topbar');
    if (!topbar) return;
    this.topbarObserver = new ResizeObserver(() => {
      this.host.nativeElement.style.setProperty('--hud-panel-top', `${Math.ceil(topbar.getBoundingClientRect().bottom + 12)}px`);
    });
    this.topbarObserver.observe(topbar);
  }

  ngOnDestroy(): void {
    this.topbarObserver?.disconnect();
    clearInterval(this.relojHandle);
    if (this.vivoHandle) clearInterval(this.vivoHandle);
  }

  onCambiarFinca(event: Event): void {
    const val = Number((event.target as HTMLSelectElement).value);
    if (val > 0) {
      void this.store.seleccionarFinca(val);
    }
  }

  abrirModalFinca(): void {
    this.fincaNombre = '';
    this.fincaUbicacion = 'Calamuchita, Tarija';
    this.fincaSuperficie = 9.5;
    this.fincaVariedad = 'Malbec';
    this.fincaPerfil = 'ValleEnL';
    this.mostrarModalFinca.set(true);
  }

  async guardarNuevaFinca(): Promise<void> {
    if (this.guardandoFinca()) return;
    if (!this.fincaNombre.trim() || !this.fincaUbicacion.trim()) {
      this.store.toast('warn', 'Datos requeridos', 'Ingresa nombre de la finca y ubicacion en Tarija.');
      return;
    }
    this.guardandoFinca.set(true);
    try {
      const ok = await this.store.crearFinca({
        nombre: this.fincaNombre.trim(),
        ubicacionTarija: this.fincaUbicacion.trim(),
        superficieHa: Number(this.fincaSuperficie),
        perfilTopografico: this.fincaPerfil,
        variedadPrincipal: this.fincaVariedad.trim() || 'Syrah'
      });
      if (ok) {
        this.mostrarModalFinca.set(false);
      }
    } finally {
      this.guardandoFinca.set(false);
    }
  }

  // Soporte Tecnico Hardware (Cliente -> Proveedor)
  readonly mostrarModalSoporte = signal(false);
  soporteDispositivo = 'V-07';
  soporteTipoFalla = 'BateriaDegradada';
  soporteDescripcion = '';
  notasResolucionTicket: Record<number, string> = {};

  abrirModalSoporte(codigoDispositivo = 'V-07'): void {
    this.soporteDispositivo = codigoDispositivo;
    this.soporteTipoFalla = 'BateriaDegradada';
    this.soporteDescripcion = '';
    this.mostrarModalSoporte.set(true);
  }

  async enviarTicketSoporte(): Promise<void> {
    if (!this.soporteDescripcion.trim()) {
      this.store.toast('warn', 'Descripcion requerida', 'Describe brevemente la falla observada en el dispositivo.');
      return;
    }
    const ok = await this.store.reportarFallaHardware(
      this.soporteDispositivo,
      this.soporteTipoFalla,
      this.soporteDescripcion.trim()
    );
    if (ok) {
      this.mostrarModalSoporte.set(false);
      this.soporteDescripcion = '';
    }
  }

  async resolverTicket(t: TicketSoporteHardware): Promise<void> {
    const nota = this.notasResolucionTicket[t.id] ?? '';
    const ok = await this.store.resolverTicketSoporte(t, nota);
    if (ok) {
      this.notasResolucionTicket[t.id] = '';
    }
  }

  // Flujo 2-toques para Operario de Campo (Ordenes de Trabajo)
  readonly ordenConfirmandoId = signal<number | null>(null);
  ordenHorasReales = 3.5;
  ordenCantidadUsada = 15;
  ordenNotasOperario = '';
  readonly mostrarFormNuevaOrden = signal(false);
  nuevaOrdenParcelaId = 3;
  nuevaOrdenOperarioId: number | null = 2;
  nuevaOrdenTipo = 'Riego por Goteo';
  nuevaOrdenDesc = '';
  nuevaOrdenHoras = 4.0;
  nuevaOrdenAguaM3 = 160;
  nuevaOrdenInsumoId: number | null = 1;
  nuevaOrdenCantidad = 15;
  nuevaOrdenPrioridad: 'Normal' | 'Alta' | 'Urgente' = 'Alta';

  // Infraestructura: Gateways Plug & Play
  readonly mostrarFormGateway = signal(false);
  editGatewayId: number | null = null;
  gwCodigo = 'GW-03';
  gwUbicacion = 'Torre Repetidora Perimetral Quebrada';
  gwIp = '192.168.1.52';
  gwPuerto = 80;
  gwModo: 'PushDesdeGateway' | 'PollingHaciaIp' = 'PushDesdeGateway';
  gwIntervalo = 20;
  gwEstado: 'EnLinea' | 'OfflineBuffer' | 'Desconectado' = 'EnLinea';
  gwNotas = '';
  readonly diagnosticoGw = signal<GatewayDiagnostico | null>(null);

  // Infraestructura: CRUD Nodos ESP32
  readonly mostrarFormNodo = signal(false);
  editNodoId: number | null = null;
  nodoCodigo = 'V-13';
  nodoX = 18;
  nodoZ = 10;
  nodoNivel = 2;
  nodoPadreId: number | null = 1;
  nodoMq2 = false;
  nodoSleep = 20;
  nodoEstado: EstadoNodo = 'Activo';

  // IA Human-in-the-Loop
  comentariosIa: Record<number, string> = {};

  cambiarIdioma(lang: 'es' | 'en'): void {
    this.i18n.setLang(lang);
    void this.store.refrescarIa();
  }

  decidirIaConComentario(recId: number, aprobar: boolean): void {
    const nota = this.comentariosIa[recId] ?? '';
    void this.store.decidirIa(recId, aprobar, nota);
    this.comentariosIa[recId] = '';
  }

  // Impacto & ROI (supuestos interactivos — Finca Santa Ana: 16.0 ha)
  readonly hectareasSimuladas = signal(16.0);
  readonly costoPorNodoUsd = 26;
  readonly costoGatewayUsd = 38;
  readonly tipoCambioBob = 6.96;

  readonly roiCalculado = computed(() => {
    const ha = this.hectareasSimuladas();
    const nodosEstimados = Math.max(4, Math.round(ha * 0.85));
    const inversionHardwareUsd = (nodosEstimados * this.costoPorNodoUsd) + this.costoGatewayUsd;
    const inversionHardwareBob = Math.round(inversionHardwareUsd * this.tipoCambioBob);
    const aguaAhorradaAnualM3 = Math.round(ha * 640); // ~24% ahorro sobre 2650 m3/ha·año en Tarija
    const ahorroAguaBombeoBob = Math.round(aguaAhorradaAnualM3 * 2.85);
    const ahorroFitosanitarioBob = Math.round(ha * 420); // reduccion aplicaciones preventivas innecesarias
    const ahorroAnualTotalBob = ahorroAguaBombeoBob + ahorroFitosanitarioBob;
    const retornoMeses = ahorroAnualTotalBob > 0 ? Number(((inversionHardwareBob / ahorroAnualTotalBob) * 12).toFixed(1)) : 0;
    const valorCultivoProtegidoUsd = Math.round(ha * 14500);
    return {
      nodosEstimados,
      inversionHardwareUsd,
      inversionHardwareBob,
      aguaAhorradaAnualM3,
      ahorroAguaBombeoBob,
      ahorroFitosanitarioBob,
      ahorroAnualTotalBob,
      retornoMeses,
      valorCultivoProtegidoUsd
    };
  });

  // Formulario de nueva labor
  nuevaLaborParcelaId = 1;
  nuevaLaborOperarioId = 1;
  nuevaLaborTipo = 'Fertirriego';
  nuevaLaborHoras = 3.5;
  nuevaLaborInsumoId: number | null = 1;
  nuevaLaborCantidad = 15.0;
  nuevaLaborNotas = '';

  // Formulario de nuevo insumo y reposicion rapida de stock
  mostrarModalInsumo = signal(false);
  readonly guardandoInsumo = signal(false);
  readonly reponiendoInsumoId = signal<number | null>(null);
  readonly guardandoReposicion = signal(false);
  reposicionCantidad = 25;
  reposicionCostoBs: number | null = null;
  nuevoInsumoNombre = '';
  nuevoInsumoCategoria = 'Fertilizante';
  nuevoInsumoStock = 100.0;
  nuevoInsumoUnidad = 'Kg';
  nuevoInsumoMinimo = 40.0;
  nuevoInsumoCosto = 25.0;

  // CRUD Lotes de Vendimia (Grados Brix & Fenologia)
  readonly mostrarModalLote = signal(false);
  editLoteId: number | null = null;
  loteCodigo = '';
  loteParcelaId = 1;
  loteBrix = 21.5;
  loteRendimiento = 18000;
  loteFenologia = 'Maduración';

  // CRUD Operarios de Campo
  readonly mostrarModalOperario = signal(false);
  nuevoOperarioNombre = '';
  nuevoOperarioTelefono = '';
  errorTelefonoOperario = '';
  get telefonoOperarioNormalizado(): string { return this.nuevoOperarioTelefono.replace(/[\s-]/g, ''); }
  get telefonoOperarioInvalido(): boolean {
    const phone = this.telefonoOperarioNormalizado;
    return !!phone && (!/^\+[1-9]\d{7,14}$/.test(phone) || (phone.startsWith('+591') && !/^\+591[67]\d{7}$/.test(phone)));
  }
  nuevoOperarioCi = '';
  nuevoOperarioCargo = 'Regador';
  operarioEditandoId?: number;
  nuevoOperarioFincaId: number | null = null;
  nuevoOperarioParcelaId: number | null = null;
  nuevoOperarioCrearCuenta = true;
  operarioTieneCuenta = false;
  nuevoOperarioEmail = '';
  nuevoOperarioPassword = '';
  readonly operarioParcelas = signal<Parcela[]>([]);
  readonly cargandoParcelasOperario = signal(false);
  readonly guardandoOperario = signal(false);

  readonly mostrarModalParcela = signal(false);
  readonly guardandoParcela = signal(false);
  parcelaEditandoId?: number;
  parcelaNombre = '';
  parcelaVariedad = 'Syrah';
  parcelaHectareas = 0.5;
  parcelaUmbral = 35;
  readonly superficieDisponible = computed(() => Math.max(0,
    (this.store.fincaActiva()?.superficieHa ?? 0) - this.store.parcelas().reduce((sum, p) => sum + p.hectareas, 0)));

  // Gestion de campo y trazabilidad (admin/soporte) + vista movil del operario
  readonly subtabCampo = signal<'equipo' | 'bitacora' | 'mapa'>('equipo');
  readonly campoEstado = signal<CampoEstado | null>(null);
  readonly campoOperarios = signal<CampoOperario[]>([]);
  readonly campoResumen = signal<CampoResumen | null>(null);
  readonly campoMapa = signal<CampoMapa | null>(null);
  readonly campoEnlaces = signal<CampoEnlaces | null>(null);
  readonly campoAuditoria = signal<{ accion: string; detalle: string; fechaUtc: string }[]>([]);
  readonly campoNotificaciones = signal<{ estado: string; intentos?: number; creadaUtc?: string; enviadaUtc?: string; recibidaUtc?: string }[]>([]);
  readonly campoInvitacion = signal<InvitacionTelegram | null>(null);
  invitacionPara = '';
  readonly cargandoCampo = signal(false);
  telefonoOperario: Record<number, string> = {};
  asignaciones: Record<number, number[]> = {};
  archivoEvidencia: File | null = null;
  evidenciaDestino: { incidenciaId?: number; trabajoId?: number; muestraId?: number } = {};
  geoParcelaId: number | null = null;
  geoJsonText = '';
  geoFuente = '';

  operariosParaParcela(parcelaId: number): Operario[] {
    return this.store.operarios().filter(o => !o.parcelaId || o.parcelaId === Number(parcelaId));
  }

  sincronizarOperariosDeParcela(): void {
    const labores = this.operariosParaParcela(this.nuevaLaborParcelaId);
    if (!labores.some(o => o.id === Number(this.nuevaLaborOperarioId))) this.nuevaLaborOperarioId = labores[0]?.id ?? 0;
    const ordenes = this.operariosParaParcela(this.nuevaOrdenParcelaId);
    if (!ordenes.some(o => o.id === Number(this.nuevaOrdenOperarioId))) this.nuevaOrdenOperarioId = null;
  }

  // Edicion en vivo de Umbral de Humedad de Cuarteles
  readonly editUmbralParcelaId = signal<number | null>(null);
  umbralEditValor = 38.0;

  readonly tramaNodoSeleccionado = computed(() => {
    const n = this.store.nodoSeleccionado();
    if (!n || !n.ultimaLectura) return null;
    return codificarTrama(n, n.ultimaLectura);
  });

  readonly leyendaActual = computed(() => {
    const c = this.store.capa();
    return {
      titulo: this.i18n.t(`legend.${c}.title`),
      min: this.i18n.t(`legend.${c}.min`),
      max: this.i18n.t(`legend.${c}.max`),
      gradiente: LEYENDAS[c].gradiente
    };
  });

  readonly costoLaborEstimadoBob = computed(() => {
    const id = this.nuevaLaborInsumoId;
    const cant = this.nuevaLaborCantidad || 0;
    if (!id) return 0;
    const insumo = this.store.insumos().find(i => i.id === Number(id));
    return insumo ? cant * insumo.costoUnitarioBob : 0;
  });

  readonly insumoSeleccionadoStock = computed(() => {
    const id = this.nuevaLaborInsumoId;
    if (!id) return null;
    return this.store.insumos().find(i => i.id === Number(id)) ?? null;
  });

  cambiarCapa(capa: CapaCalor): void {
    this.store.capa.set(capa);
  }

  alternarVista(vista: Vista): void {
    if (this.vistaActual() === '3d') {
      // Desde el Gemelo 3D, la navegacion siempre abre el modulo en el dashboard
      this.store.cerrarSeleccion();
      this.store.vista.set(vista);
      this.vistaActual.set('dashboard');
    } else {
      this.store.alternarVista(vista);
    }
    if (this.store.vista() === 'ia' && !this.store.analisisIa()) {
      void this.store.refrescarIa();
    }
    if (this.store.vista() === 'campo') void this.cargarCampo();
  }

  async cargarCampo(mantenerInvitacion = false): Promise<void> {
    if (!mantenerInvitacion) { this.campoInvitacion.set(null); this.invitacionPara = ''; }
    this.cargandoCampo.set(true);
    try {
      const [estado, enlaces, resumen, mapa] = await Promise.all([
        this.api.campoEstado().catch(() => null),
        this.api.campoEnlaces().catch(() => null),
        this.api.campoResumen().catch(() => null),
        this.api.campoMapa().catch(() => null)
      ]);
      this.campoEstado.set(estado); this.campoEnlaces.set(enlaces);
      this.campoResumen.set(resumen); this.campoMapa.set(mapa);
      if (this.auth.canManageInsumos()) {
        const [operarios, auditoria, notificaciones] = await Promise.all([
          this.api.campoOperarios(),
          this.api.campoAuditoria().catch(() => []),
          this.api.campoNotificaciones().catch(() => [])
        ]);
        this.campoOperarios.set(operarios);
        this.campoAuditoria.set(auditoria);
        this.campoNotificaciones.set(notificaciones);
        for (const o of operarios) {
          this.telefonoOperario[o.id] = o.telefono ?? '';
          this.asignaciones[o.id] = o.parcelaIds;
        }
      }
    } catch {
      this.store.toast('error', 'Campo', 'No se pudo cargar la informacion de campo. Reintenta.');
    } finally { this.cargandoCampo.set(false); }
  }

  async verCampo(subtab: 'equipo' | 'bitacora' | 'mapa'): Promise<void> {
    this.subtabCampo.set(subtab);
    if (this.store.vista() !== 'campo') this.alternarVista('campo');
    else await this.cargarCampo();
  }

  nombreParcela(id?: number | null): string {
    return this.store.parcelas().find(p => p.id === Number(id))?.nombre ?? this.campoResumen()?.parcelas.find(p => p.id === Number(id))?.nombre ?? 'Sin parcela';
  }

  nombrePersona(id?: number | null): string {
    return this.campoResumen()?.autores.find(a => a.id === Number(id))?.nombreCompleto ?? (id ? `ID ${id}` : 'Sin dato');
  }

  nombreInsumo(id?: number | null): string {
    return this.campoResumen()?.insumos.find(i => i.id === Number(id))?.nombre ?? (id ? `Insumo ${id}` : 'Sin insumo');
  }

  campoAutorizaciones(): { accion: string; detalle: string; fechaUtc: string }[] {
    return this.campoAuditoria().filter(a => a.accion === 'SolucionAutorizada');
  }

  async descargarAdjunto(id: string, nombre: string): Promise<void> {
    try {
      const blob = await this.api.campoDescargarAdjunto(id);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = nombre; a.click();
      URL.revokeObjectURL(url);
    } catch (e) { this.store.toast('error', 'Adjunto', this.errorMsg(e)); }
  }

  async guardarGeografia(): Promise<void> {
    if (!this.geoParcelaId || !this.geoJsonText.trim() || !this.geoFuente.trim()) {
      this.store.toast('warn', 'Limites', 'Indica parcela, pega el GeoJSON real y escribe la fuente verificada.');
      return;
    }
    try {
      await this.api.campoGeografia(this.geoParcelaId, this.geoJsonText, this.geoFuente);
      this.geoJsonText = ''; this.geoFuente = '';
      this.store.toast('ok', 'Limites guardados', 'Solo se muestran coordenadas verificadas.');
      await this.cargarCampo();
    } catch (e) { this.store.toast('error', 'Limites', this.errorMsg(e)); }
  }

  editarOperarioCampo(o: CampoOperario): void {
    this.abrirModalOperario({
      id: o.id, nombre: o.nombre, ci: o.ci, cargo: o.cargo,
      fincaId: o.fincaId ?? undefined, parcelaId: o.parcelaId ?? undefined,
      usuarioId: o.usuarioId, email: o.cuenta ?? undefined, tieneCuenta: !!o.cuenta
    });
  }

  async guardarTelefono(o: CampoOperario): Promise<void> {
    const value = this.telefonoOperario[o.id] ?? '';
    try {
      await this.api.campoTelefono(o.id, value);
      this.store.toast('ok', 'Celular guardado', 'Si el numero cambio, genera una nueva invitacion.');
      await this.cargarCampo();
    } catch (e) { this.store.toast('error', 'Celular', this.errorMsg(e)); }
  }

  async invitarTelegram(o: CampoOperario): Promise<void> {
    try {
      const result = await this.api.campoInvitacion(o.id);
      this.campoInvitacion.set(result);
      this.invitacionPara = o.nombre;
      this.store.toast('ok', 'Invitacion lista', 'Entrega el enlace al operario. Caduca y solo sirve una vez.');
      await this.cargarCampo(true);
    } catch (e) { this.store.toast('error', 'Invitacion', this.errorMsg(e)); }
  }

  async revocarTelegram(o: CampoOperario): Promise<void> {
    try { await this.api.campoRevocar(o.id); this.store.toast('ok', 'Vinculacion revocada', 'Se invalidaron invitaciones y avisos pendientes.'); await this.cargarCampo(); }
    catch (e) { this.store.toast('error', 'Revocacion', this.errorMsg(e)); }
  }

  async activarOperario(o: CampoOperario, activo: boolean): Promise<void> {
    try { await this.api.campoActivo(o.id, activo); this.store.toast('ok', 'Estado actualizado', activo ? 'Operario activo.' : 'Operario desactivado; Telegram tambien bloqueado.'); await this.cargarCampo(); }
    catch (e) { this.store.toast('error', 'Estado', this.errorMsg(e)); }
  }

  async guardarAsignacion(o: CampoOperario): Promise<void> {
    try {
      await this.api.campoAsignacion(o.id, o.fincaId ?? this.store.fincaActivaId() ?? 0, this.asignaciones[o.id] ?? []);
      this.store.toast('ok', 'Asignacion guardada', 'El cambio quedo registrado en la bitacora.');
      await this.cargarCampo();
    } catch (e) { this.store.toast('error', 'Asignacion', this.errorMsg(e)); }
  }

  alternarAsignacion(operarioId: number, parcelaId: number): void {
    const selected = new Set(this.asignaciones[operarioId] ?? []);
    if (selected.has(parcelaId)) selected.delete(parcelaId); else selected.add(parcelaId);
    this.asignaciones[operarioId] = [...selected];
    // Actualizacion local solo para el selector; el servidor es la fuente de verdad.
    this.campoOperarios.update(list => list.map(o => o.id === operarioId ? { ...o, parcelaIds: [...selected] } : o));
  }

  async enviarPrueba(o: CampoOperario): Promise<void> {
    try {
      const r = await this.api.campoPrueba(o.id);
      this.store.toast('ok', 'Prueba en cola', r.telegramActivo ? 'El receptor esta conectado; espera la confirmacion del operario.' : 'Receptor no confirmado. El aviso permanece pendiente; revisa el diagnostico.');
      await this.cargarCampo();
    } catch (e) { this.store.toast('error', 'Prueba', this.errorMsg(e)); }
  }

  onEvidencia(event: Event): void { this.archivoEvidencia = (event.target as HTMLInputElement).files?.[0] ?? null; }

  async subirEvidencia(): Promise<void> {
    if (!this.archivoEvidencia) { this.store.toast('warn', 'Archivo', 'Selecciona una foto o informe.'); return; }
    try {
      await this.api.campoSubirAdjunto(this.archivoEvidencia, this.evidenciaDestino);
      this.archivoEvidencia = null;
      this.store.toast('ok', 'Adjunto guardado', 'Quedo asociado al registro correcto.');
      await this.cargarCampo();
    } catch (e) { this.store.toast('error', 'Adjunto', this.errorMsg(e)); }
  }

  windowOpen(url: string): void {
    if (/^https:\/\//i.test(url)) window.open(url, '_blank', 'noopener,noreferrer');
  }

  private errorMsg(e: unknown): string {
    const body = (e as { error?: { mensaje?: string } })?.error;
    return body?.mensaje ?? 'No se pudo completar. Revisa los datos o consulta al encargado.';
  }

  /** Anillos GeoJSON reales (longitud, latitud); nunca se usan X/Z del 3D. */
  private geoRings(geoJson?: string | null): number[][][] {
    if (!geoJson) return [];
    try {
      const parsed = JSON.parse(geoJson);
      const geometry = parsed?.type === 'Feature' ? parsed.geometry : parsed;
      if (!geometry?.coordinates) return [];
      return geometry.type === 'Polygon' ? geometry.coordinates : geometry.coordinates.flat();
    } catch { return []; }
  }

  campoGeoBounds(): { minLon: number; maxLon: number; minLat: number; maxLat: number } | null {
    const map = this.campoMapa();
    if (!map) return null;
    const points: number[][] = [];
    for (const parcel of map.parcelas) {
      for (const ring of this.geoRings(parcel.geoJson)) {
        for (const p of ring) if (p.length >= 2 && Number.isFinite(p[0]) && Number.isFinite(p[1])) points.push(p);
      }
    }
    for (const item of [...map.sensores, ...map.problemas, ...map.muestras]) {
      if (Number.isFinite(item.longitud) && Number.isFinite(item.latitud)) points.push([item.longitud, item.latitud]);
    }
    if (!points.length) return null;
    const lons = points.map(p => Number(p[0])); const lats = points.map(p => Number(p[1]));
    return { minLon: Math.min(...lons), maxLon: Math.max(...lons), minLat: Math.min(...lats), maxLat: Math.max(...lats) };
  }

  mapPoint(lat?: number | null, lon?: number | null): { x: number; y: number } {
    const b = this.campoGeoBounds();
    if (!b || !Number.isFinite(lat) || !Number.isFinite(lon)) return { x: -20, y: -20 };
    const span = Math.max(b.maxLon - b.minLon, b.maxLat - b.minLat, 0.0001);
    const scale = 280 / span;
    return { x: 20 + (Number(lon) - b.minLon) * scale, y: 20 + (b.maxLat - Number(lat)) * scale };
  }

  /** Convierte GeoJSON real (longitud, latitud) a trazos SVG con escala compartida. */
  geoPath(geoJson?: string | null): string {
    const bounds = this.campoGeoBounds();
    const rings = this.geoRings(geoJson);
    if (!bounds || !rings.length) return '';
    const span = Math.max(bounds.maxLon - bounds.minLon, bounds.maxLat - bounds.minLat, 0.0001);
    const scale = 280 / span;
    return rings.map(ring => ring.map((p, i) => {
      const x = 20 + (Number(p[0]) - bounds.minLon) * scale;
      const y = 20 + (bounds.maxLat - Number(p[1])) * scale;
      return `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`;
    }).join(' ') + ' Z').join(' ');
  }

  trackById<T extends { id: number | string }>(_i: number, item: T): number | string { return item.id; }

  centrarVistaGeneral(): void {
    this.store.vista.set(null);
    this.store.vistaGeneral();
  }

  cerrarModalNodo(): void {
    this.store.cerrarSeleccion();
  }

  async simularCiclo(): Promise<void> {
    await this.store.simularCiclo();
  }

  async dispararIncendio(codigo: string): Promise<void> {
    await this.store.probarAlertaPerimetral(codigo);
  }

  /**
   * Primer nodo perimetral con sensor MQ-2 de la finca activa (orden natural por codigo:
   * V-10 en Santa Ana, CAB-06 en La Cabana, MNT-05 en El Monte). store.nodosCampo() ya
   * viene filtrado por fincaId, por lo que se recalcula solo al cambiar de finca.
   */
  readonly nodoPruebaIncendio = computed<Nodo | null>(() =>
    this.store.nodosCampo()
      .filter(n => n.tieneSensorHumoMq2 && nodoOperativo(n))
      .sort((a, b) => a.codigoNodo.localeCompare(b.codigoNodo, undefined, { numeric: true }))[0] ?? null
  );

  readonly etiquetaPruebaIncendio = computed(() => {
    const n = this.nodoPruebaIncendio();
    return n
      ? this.i18n.t('red.simFire').replace('{nodo}', n.codigoNodo)
      : this.i18n.t('red.simFireNone');
  });

  async dispararIncendioPrueba(): Promise<void> {
    const n = this.nodoPruebaIncendio();
    if (!n) return;
    await this.store.probarAlertaPerimetral(n.codigoNodo);
  }

  // --- Ordenes de Trabajo (2-toques Operario) -------------------------------
  iniciarConfirmacionOrden(o: OrdenTrabajo): void {
    this.ordenConfirmandoId.set(o.id);
    this.ordenHorasReales = o.horasEstimadas;
    this.ordenCantidadUsada = o.cantidadSugerida;
    this.ordenNotasOperario = '';
  }

  cancelarConfirmacionOrden(): void {
    this.ordenConfirmandoId.set(null);
  }

  async confirmarOrdenDosToques(o: OrdenTrabajo): Promise<void> {
    const ok = await this.store.completarOrden(
      o,
      Number(this.ordenHorasReales),
      Number(this.ordenCantidadUsada),
      this.ordenNotasOperario
    );
    if (ok) {
      this.ordenConfirmandoId.set(null);
    }
  }

  async guardarNuevaOrden(): Promise<void> {
    if (!this.nuevaOrdenDesc.trim()) {
      this.store.toast('warn', 'Descripcion requerida', 'Indique las instrucciones para el operario.');
      return;
    }
    try {
      await this.api.crearOrden({
        parcelaId: Number(this.nuevaOrdenParcelaId),
        operarioAsignadoId: this.nuevaOrdenOperarioId ? Number(this.nuevaOrdenOperarioId) : null,
        tipoLabor: this.nuevaOrdenTipo,
        descripcionTarea: this.nuevaOrdenDesc.trim(),
        horasEstimadas: Number(this.nuevaOrdenHoras),
        volumenAguaM3: this.nuevaOrdenTipo.includes('Riego') || this.nuevaOrdenTipo.includes('Fertirriego') ? Number(this.nuevaOrdenAguaM3) : null,
        insumoSugeridoId: this.nuevaOrdenInsumoId ? Number(this.nuevaOrdenInsumoId) : null,
        cantidadSugerida: Number(this.nuevaOrdenCantidad),
        prioridad: this.nuevaOrdenPrioridad
      });
      await this.store.refrescarTelemetria();
      this.mostrarFormNuevaOrden.set(false);
      this.nuevaOrdenDesc = '';
      this.store.toast('ok', 'Orden de trabajo emitida', 'Visible de inmediato en el celular del operario.');
    } catch {
      this.store.toast('error', 'No se pudo emitir la orden');
    }
  }

  // --- Infraestructura: Gateways & Nodos CRUD -------------------------------
  abrirNuevoGateway(): void {
    this.editGatewayId = null;
    this.gwCodigo = `GW-0${this.store.gateways().length + 1}`;
    this.gwUbicacion = 'Torre Repetidora Perimetral Quebrada';
    this.gwIp = `192.168.1.${50 + this.store.gateways().length}`;
    this.gwPuerto = 80;
    this.gwModo = 'PushDesdeGateway';
    this.gwIntervalo = 20;
    this.gwEstado = 'EnLinea';
    this.gwNotas = '';
    this.mostrarFormGateway.set(true);
  }

  editarGateway(gw: GatewayDispositivo): void {
    this.editGatewayId = gw.id;
    this.gwCodigo = gw.codigoGateway;
    this.gwUbicacion = gw.nombreUbicacion;
    this.gwIp = gw.direccionIpLocal;
    this.gwPuerto = gw.puertoHttp;
    this.gwModo = gw.modoComunicacion;
    this.gwIntervalo = gw.intervaloSincronizacionMin;
    this.gwEstado = gw.estado;
    this.gwNotas = gw.notasTecnicas ?? '';
    this.mostrarFormGateway.set(true);
  }

  async guardarGateway(): Promise<void> {
    const ok = await this.store.guardarGateway({
      id: this.editGatewayId ?? undefined,
      codigoGateway: this.gwCodigo.trim(),
      nombreUbicacion: this.gwUbicacion.trim(),
      direccionIpLocal: this.gwIp.trim(),
      puertoHttp: Number(this.gwPuerto),
      modoComunicacion: this.gwModo,
      intervaloSincronizacionMin: Number(this.gwIntervalo),
      estado: this.gwEstado,
      notasTecnicas: this.gwNotas.trim()
    });
    if (ok) this.mostrarFormGateway.set(false);
  }

  async probarGateway(gw: GatewayDispositivo): Promise<void> {
    try {
      const diag = await this.api.probarConexionGateway(gw.id);
      this.diagnosticoGw.set(diag);
    } catch {
      this.store.toast('error', 'Error ejecutando diagnostico de gateway');
    }
  }

  abrirNuevoNodo(): void {
    this.editNodoId = null;
    const nextNum = this.store.nodosCampo().length + 1;
    this.nodoCodigo = `V-${nextNum < 10 ? '0' : ''}${nextNum}`;
    this.nodoX = 20;
    this.nodoZ = 15;
    this.nodoNivel = 2;
    this.nodoPadreId = this.store.nodos().find(n => n.nivelCascada === 1)?.id ?? null;
    this.nodoMq2 = false;
    this.nodoSleep = 20;
    this.nodoEstado = 'Activo';
    this.mostrarFormNodo.set(true);
  }

  editarNodo(n: Nodo): void {
    this.editNodoId = n.id;
    this.nodoCodigo = n.codigoNodo;
    this.nodoX = n.posicionX3D;
    this.nodoZ = n.posicionZ3D;
    this.nodoNivel = n.nivelCascada;
    this.nodoPadreId = n.nodoPadreId ?? null;
    this.nodoMq2 = n.tieneSensorHumoMq2;
    this.nodoSleep = n.cicloDeepSleepMin;
    this.nodoEstado = n.estado;
    this.mostrarFormNodo.set(true);
  }

  async guardarNodo(): Promise<void> {
    const payload: NodoUpsert = {
      id: this.editNodoId ?? undefined,
      codigoNodo: this.nodoCodigo.trim(),
      latitud: 0,
      longitud: 0,
      posicionX3D: Number(this.nodoX),
      posicionZ3D: Number(this.nodoZ),
      nivelCascada: Number(this.nodoNivel),
      nodoPadreId: this.nodoPadreId ? Number(this.nodoPadreId) : null,
      tieneSensorHumoMq2: this.nodoMq2,
      cicloDeepSleepMin: Number(this.nodoSleep),
      estado: this.nodoEstado
    };
    const ok = await this.store.guardarNodo(payload);
    if (ok) this.mostrarFormNodo.set(false);
  }

  // --- Labores & Insumos ----------------------------------------------------
  async registrarLabor(): Promise<void> {
    const dto: LaborCreate = {
      parcelaId: Number(this.nuevaLaborParcelaId),
      operarioId: Number(this.nuevaLaborOperarioId),
      tipoLabor: this.nuevaLaborTipo,
      horas: Number(this.nuevaLaborHoras),
      insumoId: this.nuevaLaborInsumoId ? Number(this.nuevaLaborInsumoId) : null,
      cantidadUsada: Number(this.nuevaLaborCantidad),
      notas: this.nuevaLaborNotas
    };
    const ok = await this.store.registrarLabor(dto);
    if (ok) {
      this.nuevaLaborNotas = '';
      this.nuevaLaborCantidad = 10;
    }
  }

  abrirModalInsumo(): void {
    this.nuevoInsumoNombre = '';
    this.nuevoInsumoCategoria = 'Fertilizante';
    this.nuevoInsumoUnidad = 'Kg';
    this.nuevoInsumoStock = 100;
    this.nuevoInsumoMinimo = 30;
    this.nuevoInsumoCosto = 20;
    this.mostrarModalInsumo.set(true);
  }

  async guardarNuevoInsumo(): Promise<void> {
    if (this.guardandoInsumo()) return;
    if (!this.nuevoInsumoNombre.trim()) {
      this.store.toast('warn', 'Nombre requerido', 'Ingresa el nombre del insumo agricola.');
      return;
    }
    if (!this.nuevoInsumoUnidad.trim()) {
      this.store.toast('warn', 'Unidad requerida', 'Ingresa la unidad de medida (ej. Kg, L, u).');
      return;
    }
    this.guardandoInsumo.set(true);
    try {
      const ok = await this.store.guardarInsumo({
        nombre: this.nuevoInsumoNombre.trim(),
        categoria: this.nuevoInsumoCategoria,
        stockActual: Number(this.nuevoInsumoStock),
        unidad: this.nuevoInsumoUnidad.trim(),
        stockMinimo: Number(this.nuevoInsumoMinimo),
        costoUnitarioBob: Number(this.nuevoInsumoCosto)
      });
      if (ok) {
        this.mostrarModalInsumo.set(false);
      }
    } finally {
      this.guardandoInsumo.set(false);
    }
  }

  abrirReponerInsumo(i: Insumo): void {
    if (this.reponiendoInsumoId() === i.id) {
      this.reponiendoInsumoId.set(null);
      return;
    }
    const sugerido = i.stockActual <= i.stockMinimo
      ? Math.max(10, Math.ceil((i.stockMinimo * 2) - i.stockActual))
      : Math.max(10, Math.ceil(i.stockMinimo));
    this.reposicionCantidad = sugerido;
    this.reposicionCostoBs = i.costoUnitarioBob;
    this.reponiendoInsumoId.set(i.id);
  }

  cancelarReponerInsumo(): void {
    this.reponiendoInsumoId.set(null);
  }

  async confirmarReponerInsumo(i: Insumo): Promise<void> {
    if (this.guardandoReposicion()) return;
    const cant = Number(this.reposicionCantidad);
    if (!Number.isFinite(cant) || cant <= 0) {
      this.store.toast('warn', 'Cantidad invalida', 'Ingresa una cantidad comprada mayor a cero.');
      return;
    }
    const costo = this.reposicionCostoBs === null || this.reposicionCostoBs === undefined || String(this.reposicionCostoBs).trim() === ''
      ? null
      : Number(this.reposicionCostoBs);
    if (costo !== null && (!Number.isFinite(costo) || costo < 0)) {
      this.store.toast('warn', 'Costo invalido', 'El costo unitario en Bs. debe ser mayor o igual a cero.');
      return;
    }
    this.guardandoReposicion.set(true);
    try {
      const ok = await this.store.reponerInsumo(i, cant, costo);
      if (ok) {
        this.reponiendoInsumoId.set(null);
      }
    } finally {
      this.guardandoReposicion.set(false);
    }
  }

  // --- Lotes Brix CRUD ------------------------------------------------------
  abrirNuevoLote(): void {
    this.editLoteId = null;
    const seq = this.store.lotes().length + 1;
    this.loteCodigo = `KHL-2026-LOT0${seq}`;
    this.loteParcelaId = this.store.parcelas()[0]?.id ?? 1;
    this.loteBrix = 21.0;
    this.loteRendimiento = 18000;
    this.loteFenologia = 'Envero';
    this.mostrarModalLote.set(true);
  }

  editarLote(l: Lote): void {
    this.editLoteId = l.id;
    this.loteCodigo = l.codigoLote;
    this.loteParcelaId = l.parcelaId;
    this.loteBrix = l.gradosBrixActuales;
    this.loteRendimiento = l.rendimientoEstimadoKg;
    this.loteFenologia = l.estadoFenologico;
    this.mostrarModalLote.set(true);
  }

  async guardarLote(): Promise<void> {
    if (!this.loteCodigo.trim()) {
      this.store.toast('warn', 'Codigo requerido', 'Ingresa el codigo del lote de vendimia.');
      return;
    }
    const ok = await this.store.guardarLote({
      id: this.editLoteId ?? undefined,
      parcelaId: Number(this.loteParcelaId),
      codigoLote: this.loteCodigo.trim().toUpperCase(),
      gradosBrixActuales: Number(this.loteBrix),
      rendimientoEstimadoKg: Number(this.loteRendimiento),
      estadoFenologico: this.loteFenologia
    });
    if (ok) {
      this.mostrarModalLote.set(false);
    }
  }

  async eliminarLote(l: Lote): Promise<void> {
    await this.store.eliminarLote(l);
  }

  // --- Operarios de Campo & Umbral de Cuarteles -----------------------------
  abrirModalOperario(operario?: Operario): void {
    this.operarioEditandoId = operario?.id;
    this.nuevoOperarioNombre = operario?.nombre ?? '';
    this.nuevoOperarioTelefono = operario?.telefono ?? '';
    this.errorTelefonoOperario = '';
    this.nuevoOperarioCi = operario?.ci ?? '';
    this.nuevoOperarioCargo = operario?.cargo ?? 'Regador';
    this.nuevoOperarioFincaId = operario?.fincaId ?? this.store.fincaActivaId();
    this.nuevoOperarioParcelaId = operario?.parcelaId ?? null;
    this.operarioTieneCuenta = !!operario?.tieneCuenta;
    this.nuevoOperarioCrearCuenta = !operario || this.operarioTieneCuenta;
    this.nuevoOperarioEmail = operario?.email ?? '';
    this.nuevoOperarioPassword = '';
    void this.cargarParcelasOperario(false);
    this.mostrarModalOperario.set(true);
  }

  cerrarModalOperario(): void {
    this.nuevoOperarioPassword = '';
    this.mostrarModalOperario.set(false);
  }

  async cargarParcelasOperario(reset = true): Promise<void> {
    if (reset) this.nuevoOperarioParcelaId = null;
    const fincaId = this.nuevoOperarioFincaId;
    this.operarioParcelas.set([]);
    if (!fincaId) { this.cargandoParcelasOperario.set(false); return; }
    this.cargandoParcelasOperario.set(true);
    try {
      const parcelas = await this.api.parcelas(Number(fincaId));
      if (fincaId === this.nuevoOperarioFincaId) this.operarioParcelas.set(parcelas);
    } catch {
      this.store.toast('error', 'Parcelas', 'No se pudieron cargar las parcelas de la finca.');
    } finally {
      if (fincaId === this.nuevoOperarioFincaId) this.cargandoParcelasOperario.set(false);
    }
  }

  async guardarNuevoOperario(): Promise<void> {
    if (this.guardandoOperario() || this.cargandoParcelasOperario()) return;
    if (!this.auth.canManageInsumos()) return;
    if (this.telefonoOperarioInvalido) {
      this.errorTelefonoOperario = 'Ingresa un celular internacional válido; en Bolivia, +591 y ocho dígitos que comiencen en 6 o 7.';
      return;
    }
    this.errorTelefonoOperario = '';
    if (!this.nuevoOperarioNombre.trim() || !this.nuevoOperarioCi.trim()) {
      this.store.toast('warn', 'Datos incompletos', 'Ingresa nombre completo y CI del operario.');
      return;
    }
    this.guardandoOperario.set(true);
    try {
      const conCuenta = this.nuevoOperarioCrearCuenta || this.operarioTieneCuenta;
      const ok = await this.store.crearOperario({
        nombre: this.nuevoOperarioNombre.trim(),
        telefono: this.telefonoOperarioNormalizado,
        ci: this.nuevoOperarioCi.trim().toUpperCase(),
        cargo: this.nuevoOperarioCargo.trim(),
        fincaId: this.nuevoOperarioFincaId ? Number(this.nuevoOperarioFincaId) : null,
        parcelaId: this.nuevoOperarioParcelaId ? Number(this.nuevoOperarioParcelaId) : null,
        crearCuenta: conCuenta,
        email: conCuenta ? this.nuevoOperarioEmail.trim() : undefined,
        password: conCuenta && this.nuevoOperarioPassword ? this.nuevoOperarioPassword : undefined
      }, this.operarioEditandoId, mensaje => { this.errorTelefonoOperario = mensaje; });
      if (ok) this.cerrarModalOperario();
    } finally {
      this.guardandoOperario.set(false);
    }
  }

  abrirModalParcela(parcela?: Parcela): void {
    this.parcelaEditandoId = parcela?.id;
    this.parcelaNombre = parcela?.nombre ?? '';
    this.parcelaVariedad = parcela?.variedadUva ?? 'Syrah';
    this.parcelaHectareas = parcela?.hectareas ?? Math.min(0.5, this.superficieDisponible());
    this.parcelaUmbral = parcela?.umbralHumedadMinPct ?? 35;
    this.mostrarModalParcela.set(true);
  }

  async guardarParcela(): Promise<void> {
    const fincaId = this.store.fincaActivaId();
    if (!fincaId || this.guardandoParcela()) return;
    this.guardandoParcela.set(true);
    try {
      const ok = await this.store.guardarParcela({
        fincaId, nombre: this.parcelaNombre.trim(), variedadUva: this.parcelaVariedad.trim(),
        hectareas: Number(this.parcelaHectareas), umbralHumedadMinPct: Number(this.parcelaUmbral)
      }, this.parcelaEditandoId);
      if (ok) this.mostrarModalParcela.set(false);
    } finally { this.guardandoParcela.set(false); }
  }

  iniciarEdicionUmbral(p: Parcela): void {
    this.editUmbralParcelaId.set(p.id);
    this.umbralEditValor = p.umbralHumedadMinPct;
  }

  cancelarEdicionUmbral(): void {
    this.editUmbralParcelaId.set(null);
  }

  async guardarUmbralParcela(p: Parcela): Promise<void> {
    const ok = await this.store.actualizarUmbralParcela(p, Number(this.umbralEditValor));
    if (ok) {
      this.editUmbralParcelaId.set(null);
    }
  }

  trackByHumedadParcela(_index: number, hp: { parcela: Parcela }): number {
    return hp.parcela.id;
  }

  getRolBadge(rol: string): string {
    return this.i18n.t(`role.${rol}`);
  }

  logout(): void {
    this.auth.logout();
  }

  formatearFecha(utc?: string): string {
    if (!utc) return '--';
    try {
      const d = new Date(utc);
      return d.toLocaleTimeString(this.i18n.lang() === 'en' ? 'en-US' : 'es-BO', {
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit'
      });
    } catch {
      return utc;
    }
  }
}
