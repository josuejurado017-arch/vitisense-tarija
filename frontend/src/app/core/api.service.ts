import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Alerta, AnalisisIaResponse, BenchmarkIaResponse, CrearFincaDto, FincaVinedo, GatewayDiagnostico, GatewayDispositivo,
  Insumo, Kpis, Labor, LaborCreada, LaborCreate, Lectura, Lote, LoteUpsert,
  Nodo, NodoDetalle, NodoUpsert, Operario, OperarioCreate, OrdenTrabajo, PaqueteLog, Parcela, ParcelaUpsert, TicketSoporteHardware,
  HistorialCuartel,
  CampoEstado, CampoEnlaces, CampoMapa, CampoOperario, CampoResumen, InvitacionTelegram,
} from './models';
import { API_BASE } from './api-base';

/** Cliente HTTP tipado de la API (rutas relativas en monolito, Render cuando el host es *.vercel.app). */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = API_BASE;

  private get<T>(url: string): Promise<T> {
    return firstValueFrom(this.http.get<T>(`${this.base}${url}`));
  }
  historialCuarteles(fincaId: number | null, dias = 7): Promise<{ dias: number; cuarteles: HistorialCuartel[] }> {
    const f = fincaId ? `&fincaId=${fincaId}` : '';
    return this.get(`/telemetria/historial-cuarteles?dias=${dias}${f}`);
  }


  private send<T>(method: 'POST' | 'PUT' | 'PATCH' | 'DELETE', url: string, body?: unknown): Promise<T> {
    return firstValueFrom(this.http.request<T>(method, `${this.base}${url}`, { body }));
  }

  private qFinca(fincaId?: number | null, prefix: '?' | '&' = '?'): string {
    return fincaId && fincaId > 0 ? `${prefix}fincaId=${fincaId}` : '';
  }

  // Multi-Finca / Vinedos
  fincas = () => this.get<FincaVinedo[]>('/fincas');
  crearFinca = (dto: CrearFincaDto) => this.send<{ mensaje: string; finca: FincaVinedo }>('POST', '/fincas', dto);

  // Red ESP-NOW & Nodos CRUD
  nodos = (fincaId?: number | null) => this.get<Nodo[]>(`/nodos${this.qFinca(fincaId)}`);
  nodo = (id: number) => this.get<NodoDetalle>(`/nodos/${id}`);
  crearNodo = (n: NodoUpsert) => this.send<Nodo>('POST', '/nodos', n);
  actualizarNodo = (id: number, n: NodoUpsert) => this.send<Nodo>('PUT', `/nodos/${id}`, n);
  eliminarNodo = (id: number) => this.send<{ mensaje: string }>('DELETE', `/nodos/${id}`);
  lecturasNodo = (id: number, limite = 30) => this.get<Lectura[]>(`/nodos/${id}/lecturas?limite=${limite}`);
  logPaquetes = (limite = 40, fincaId?: number | null) =>
    this.get<PaqueteLog[]>(`/gateway/log-paquetes?limite=${limite}${this.qFinca(fincaId, '&')}`);
  ingestaLoteOffline = (payload: unknown) => this.send<{ mensaje: string; lecturasIngestadas: number; duplicadasOmitidas: number }>('POST', '/gateway/ingesta-lote-offline', payload);
  ejecutarCiclo = (fincaId?: number | null) => this.send<unknown>('POST', `/simulador/ejecutar-ciclo${this.qFinca(fincaId)}`);
  dispararIncendio = (codigo: string) =>
    this.send<{ mensaje: string }>('POST', `/simulador/disparar-incendio-perimetro?codigoNodo=${encodeURIComponent(codigo)}`);

  // Gateways Hardware Plug & Play
  gateways = () => this.get<GatewayDispositivo[]>('/gateways');
  crearGateway = (g: Partial<GatewayDispositivo>) => this.send<GatewayDispositivo>('POST', '/gateways', g);
  actualizarGateway = (id: number, g: Partial<GatewayDispositivo>) => this.send<GatewayDispositivo>('PUT', `/gateways/${id}`, g);
  rotarApiKeyGateway = (id: number) => this.send<{ mensaje: string; gateway: GatewayDispositivo }>('POST', `/gateways/${id}/rotar-apikey`);
  probarConexionGateway = (id: number) => this.send<GatewayDiagnostico>('POST', `/gateways/${id}/probar-conexion`);
  eliminarGateway = (id: number) => this.send<{ mensaje: string }>('DELETE', `/gateways/${id}`);

  // IA Agronomica & Evidencia Comparativa
  analisisIa = (lang = 'es', fincaId?: number | null) =>
    this.get<AnalisisIaResponse>(`/ia/analisis-actual?lang=${lang}${this.qFinca(fincaId, '&')}`);
  benchmarkIa = (lang = 'es', fincaId?: number | null) =>
    this.get<BenchmarkIaResponse>(`/ia/benchmark?lang=${lang}${this.qFinca(fincaId, '&')}`);
  decidirRecomendacionIa = (id: number, body: { aprobar: boolean; matriculaFirma?: string; comentario?: string }) =>
    this.send<{ mensaje: string }>('POST', `/ia/recomendaciones/${id}/decidir`, body);

  // Ordenes de Trabajo (Operarios de Campo)
  ordenes = (fincaId?: number | null) => this.get<OrdenTrabajo[]>(`/ordenes${this.qFinca(fincaId)}`);
  crearOrden = (o: unknown) => this.send<OrdenTrabajo>('POST', '/ordenes', o);
  completarOrden = (id: number, body?: { horasReales?: number; cantidadUsada?: number; notasOperario?: string }) =>
    this.send<{ mensaje: string; costoTotalBob: number }>('POST', `/ordenes/${id}/completar`, body ?? {});

  // Tickets de Soporte Hardware (Cliente -> Proveedor VitiSense)
  ticketsSoporte = () => this.get<TicketSoporteHardware[]>('/soporte/tickets');
  crearTicketSoporte = (dto: { codigoDispositivo: string; tipoFalla: string; descripcion: string }) =>
    this.send<{ mensaje: string; ticket: TicketSoporteHardware }>('POST', '/soporte/tickets', dto);
  resolverTicketSoporte = (id: number, notasResolucion?: string) =>
    this.send<{ mensaje: string; ticket: TicketSoporteHardware }>('PUT', `/soporte/tickets/${id}/resolver`, { notasResolucion });

  // Dashboard / alertas
  kpis = (fincaId?: number | null) => this.get<Kpis>(`/dashboard/kpis-gerenciales${this.qFinca(fincaId)}`);
  alertas = (fincaId?: number | null) =>
    this.get<Alerta[]>(`/dashboard/alertas-recientes?soloActivas=true${this.qFinca(fincaId, '&')}`);
  atenderAlerta = (id: number) => this.send<{ mensaje: string }>('PUT', `/dashboard/alertas/${id}/atender`);

  // Control interno
  parcelas = (fincaId?: number | null) => this.get<Parcela[]>(`/parcelas${this.qFinca(fincaId)}`);
  crearParcela = (p: ParcelaUpsert) => this.send<Parcela>('POST', '/parcelas', p);
  actualizarParcela = (id: number, p: ParcelaUpsert) => this.send<Parcela>('PUT', `/parcelas/${id}`, p);
  actualizarUmbralParcela = (id: number, umbralHumedadMinPct: number) =>
    this.send<{ mensaje: string; parcelaId: number; umbralHumedadMinPct: number }>('PUT', `/parcelas/${id}/umbral`, { umbralHumedadMinPct });
  operarios = (fincaId?: number | null) => this.get<Operario[]>(`/operarios${this.qFinca(fincaId)}`);
  crearOperario = (o: OperarioCreate) => this.send<Operario>('POST', '/operarios', o);
  actualizarOperario = (id: number, o: OperarioCreate) => this.send<Operario>('PUT', `/operarios/${id}`, o);
  insumos = () => this.get<Insumo[]>('/insumos');
  crearInsumo = (i: Omit<Insumo, 'id'>) => this.send<Insumo>('POST', '/insumos', i);
  actualizarInsumo = (i: Insumo) => this.send<Insumo>('PUT', `/insumos/${i.id}`, i);
  reponerInsumo = (id: number, body: { cantidadAgregada: number; nuevoCostoUnitarioBs?: number | null }) =>
    this.send<{ mensaje: string; insumo: Insumo; valorInsumoBob: number }>('PATCH', `/insumos/${id}/reponer`, body);
  eliminarInsumo = (id: number) => this.send<{ mensaje: string }>('DELETE', `/insumos/${id}`);
  labores = (fincaId?: number | null) => this.get<Labor[]>(`/labores${this.qFinca(fincaId)}`);
  crearLabor = (l: LaborCreate) => this.send<LaborCreada>('POST', '/labores', l);
  lotes = (fincaId?: number | null) => this.get<Lote[]>(`/lotes${this.qFinca(fincaId)}`);
  crearLote = (l: LoteUpsert) => this.send<Lote>('POST', '/lotes', l);
  actualizarLote = (id: number, l: LoteUpsert) => this.send<Lote>('PUT', `/lotes/${id}`, l);
  eliminarLote = (id: number) => this.send<{ mensaje: string }>('DELETE', `/lotes/${id}`);

  // Campo / Telegram / bitacora (autorizacion en servidor, no solo ocultar botones)
  campoEstado = () => this.get<CampoEstado>('/campo/admin/estado');
  campoOperarios = () => this.get<CampoOperario[]>('/campo/admin/operarios');
  campoTelefono = (id: number, telefono: string) => this.send<{ mensaje: string }>('PUT', `/campo/admin/operarios/${id}/telefono`, { telefono });
  campoInvitacion = (id: number) => this.send<InvitacionTelegram>('POST', `/campo/admin/operarios/${id}/invitacion`, {});
  campoRevocar = (id: number) => this.send<unknown>('POST', `/campo/admin/operarios/${id}/revocar`, {});
  campoActivo = (id: number, activo: boolean) => this.send<unknown>('PUT', `/campo/admin/operarios/${id}/estado`, { activo });
  campoAsignacion = (id: number, fincaId: number, parcelaIds: number[]) => this.send<unknown>('PUT', `/campo/admin/operarios/${id}/asignacion`, { fincaId, parcelaIds });
  campoPrueba = (id: number) => this.send<{ mensaje: string; telegramActivo: boolean }>('POST', `/campo/admin/operarios/${id}/prueba`, {});
  campoAuditoria = () => this.get<{ id: number; accion: string; detalle: string; fechaUtc: string; operarioId?: number }[]>('/campo/admin/auditoria');
  campoNotificaciones = () => this.get<{ id: string; estado: string; enviadaUtc?: string; recibidaUtc?: string }[]>('/campo/admin/notificaciones');
  campoEnlaces = () => this.get<CampoEnlaces>('/campo/enlaces');
  campoResumen = () => this.get<CampoResumen>('/campo/resumen');
  campoMapa = () => this.get<CampoMapa>('/campo/mapa');
  campoSubirAdjunto = (archivo: File, datos: { incidenciaId?: number; trabajoId?: number; muestraId?: number }) => {
    const body = new FormData();
    body.append('archivo', archivo);
    if (datos.incidenciaId) body.append('incidenciaId', String(datos.incidenciaId));
    if (datos.trabajoId) body.append('trabajoId', String(datos.trabajoId));
    if (datos.muestraId) body.append('muestraId', String(datos.muestraId));
    return firstValueFrom(this.http.post<{ id: string; estado: string }>(`${this.base}/campo/adjuntos`, body));
  };
  campoDescargarAdjunto = (id: string): Promise<Blob> =>
    firstValueFrom(this.http.get(`${this.base}/campo/adjuntos/${id}`, { responseType: 'blob' }));
  campoGeografia = (id: number, geoJson: string, fuente: string) =>
    this.send<unknown>('PUT', `/campo/parcelas/${id}/geografia`, { geoJson: JSON.parse(geoJson), verificado: true, fuente });
}
