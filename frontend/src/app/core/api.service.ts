import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Alerta, Insumo, Kpis, Labor, LaborCreada, LaborCreate, Lectura, Lote,
  Nodo, NodoDetalle, Operario, PaqueteLog, Parcela,
} from './models';

/** Cliente HTTP tipado de la API monolítica (mismo origen → rutas relativas). */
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

  // Red ESP-NOW
  nodos = () => this.get<Nodo[]>('/nodos');
  nodo = (id: number) => this.get<NodoDetalle>(`/nodos/${id}`);
  lecturasNodo = (id: number, limite = 30) => this.get<Lectura[]>(`/nodos/${id}/lecturas?limite=${limite}`);
  logPaquetes = (limite = 40) => this.get<PaqueteLog[]>(`/gateway/log-paquetes?limite=${limite}`);
  ejecutarCiclo = () => this.send<unknown>('POST', '/simulador/ejecutar-ciclo');
  dispararIncendio = (codigo: string) =>
    this.send<{ mensaje: string }>('POST', `/simulador/disparar-incendio-perimetro?codigoNodo=${encodeURIComponent(codigo)}`);

  // Dashboard / alertas
  kpis = () => this.get<Kpis>('/dashboard/kpis-gerenciales');
  alertas = () => this.get<Alerta[]>('/dashboard/alertas-recientes?soloActivas=true');
  atenderAlerta = (id: number) => this.send<{ mensaje: string }>('PUT', `/dashboard/alertas/${id}/atender`);

  // Control interno
  parcelas = () => this.get<Parcela[]>('/parcelas');
  operarios = () => this.get<Operario[]>('/operarios');
  insumos = () => this.get<Insumo[]>('/insumos');
  crearInsumo = (i: Omit<Insumo, 'id'>) => this.send<Insumo>('POST', '/insumos', i);
  actualizarInsumo = (i: Insumo) => this.send<Insumo>('PUT', `/insumos/${i.id}`, i);
  eliminarInsumo = (id: number) => this.send<{ mensaje: string }>('DELETE', `/insumos/${id}`);
  labores = () => this.get<Labor[]>('/labores');
  crearLabor = (l: LaborCreate) => this.send<LaborCreada>('POST', '/labores', l);
  lotes = () => this.get<Lote[]>('/lotes');
}
