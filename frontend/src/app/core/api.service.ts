import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Alerta, AnalisisIaResponse, BenchmarkIaResponse, GatewayDiagnostico, GatewayDispositivo,
  Insumo, Kpis, Labor, LaborCreada, LaborCreate, Lectura, Lote, LoteUpsert,
  Nodo, NodoDetalle, NodoUpsert, Operario, OperarioCreate, OrdenTrabajo, PaqueteLog, Parcela, TicketSoporteHardware,
} from './models';

/** Cliente HTTP tipado de la API monolitica (mismo origen -> rutas relativas). */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api';

  private get<T>(url: string): Promise<T> {
    return firstValueFrom(this.http.get<T>(`${this.base}${url}`));
  }

  private send<T>(method: 'POST' | 'PUT' | 'DELETE', url: string, body?: unknown): Promise<T> {
    return firstValueFrom(this.http.request<T>(method, `${this.base}${url}`, { body }));
  }

  // Red ESP-NOW & Nodos CRUD
  nodos = () => this.get<Nodo[]>('/nodos');
  nodo = (id: number) => this.get<NodoDetalle>(`/nodos/${id}`);
  crearNodo = (n: NodoUpsert) => this.send<Nodo>('POST', '/nodos', n);
  actualizarNodo = (id: number, n: NodoUpsert) => this.send<Nodo>('PUT', `/nodos/${id}`, n);
  eliminarNodo = (id: number) => this.send<{ mensaje: string }>('DELETE', `/nodos/${id}`);
  lecturasNodo = (id: number, limite = 30) => this.get<Lectura[]>(`/nodos/${id}/lecturas?limite=${limite}`);
  logPaquetes = (limite = 40) => this.get<PaqueteLog[]>(`/gateway/log-paquetes?limite=${limite}`);
  ingestaLoteOffline = (payload: unknown) => this.send<{ mensaje: string; lecturasIngestadas: number; duplicadasOmitidas: number }>('POST', '/gateway/ingesta-lote-offline', payload);
  ejecutarCiclo = () => this.send<unknown>('POST', '/simulador/ejecutar-ciclo');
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
  analisisIa = (lang = 'es') => this.get<AnalisisIaResponse>(`/ia/analisis-actual?lang=${lang}`);
  benchmarkIa = (lang = 'es') => this.get<BenchmarkIaResponse>(`/ia/benchmark?lang=${lang}`);
  decidirRecomendacionIa = (id: number, body: { aprobar: boolean; matriculaFirma?: string; comentario?: string }) =>
    this.send<{ mensaje: string }>('POST', `/ia/recomendaciones/${id}/decidir`, body);

  // Ordenes de Trabajo (Operarios de Campo)
  ordenes = () => this.get<OrdenTrabajo[]>('/ordenes');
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
  kpis = () => this.get<Kpis>('/dashboard/kpis-gerenciales');
  alertas = () => this.get<Alerta[]>('/dashboard/alertas-recientes?soloActivas=true');
  atenderAlerta = (id: number) => this.send<{ mensaje: string }>('PUT', `/dashboard/alertas/${id}/atender`);

  // Control interno
  parcelas = () => this.get<Parcela[]>('/parcelas');
  actualizarUmbralParcela = (id: number, umbralHumedadMinPct: number) =>
    this.send<{ mensaje: string; parcelaId: number; umbralHumedadMinPct: number }>('PUT', `/parcelas/${id}/umbral`, { umbralHumedadMinPct });
  operarios = () => this.get<Operario[]>('/operarios');
  crearOperario = (o: OperarioCreate) => this.send<Operario>('POST', '/operarios', o);
  insumos = () => this.get<Insumo[]>('/insumos');
  crearInsumo = (i: Omit<Insumo, 'id'>) => this.send<Insumo>('POST', '/insumos', i);
  actualizarInsumo = (i: Insumo) => this.send<Insumo>('PUT', `/insumos/${i.id}`, i);
  eliminarInsumo = (id: number) => this.send<{ mensaje: string }>('DELETE', `/insumos/${id}`);
  labores = () => this.get<Labor[]>('/labores');
  crearLabor = (l: LaborCreate) => this.send<LaborCreada>('POST', '/labores', l);
  lotes = () => this.get<Lote[]>('/lotes');
  crearLote = (l: LoteUpsert) => this.send<Lote>('POST', '/lotes', l);
  actualizarLote = (id: number, l: LoteUpsert) => this.send<Lote>('PUT', `/lotes/${id}`, l);
  eliminarLote = (id: number) => this.send<{ mensaje: string }>('DELETE', `/lotes/${id}`);
}
