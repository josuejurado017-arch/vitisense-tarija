// Contratos de datos espejo de la API VitiSense (.NET 8, JSON camelCase).
// Nota: el backend omite propiedades null (WhenWritingNull) → campos opcionales.

export type EstadoNodo = 'Activo' | 'DeepSleep' | 'AlertaIncendio' | 'PerdidaSincronia';
export type CapaCalor = 'humedad' | 'temperatura' | 'riesgo';
export type Vista = 'red' | 'labores' | 'inventario' | 'lotes';

export interface Lectura {
  id: number;
  nodoId: number;
  fechaHoraUtc: string;
  temperaturaSueloC: number;
  humedadSueloPct: number;
  temperaturaAmbienteC: number;
  humedadAmbientePct: number;
  gasHumoPpm: number;
  voltajeBateria: number;
  flagsEstado: number;
}

export interface Nodo {
  id: number;
  codigoNodo: string;
  latitud: number;
  longitud: number;
  posicionX3D: number;
  posicionZ3D: number;
  nivelCascada: number;
  nodoPadreId?: number;
  nodoPadreCodigo?: string;
  nodoPadreRespaldoId?: number;
  nodoPadreRespaldoCodigo?: string;
  tieneSensorHumoMq2: boolean;
  porcentajeBateria: number;
  rssiDbm: number;
  cicloDeepSleepMin: number;
  estado: EstadoNodo;
  ultimaLectura?: Lectura;
}

export interface NodoDetalle extends Nodo {
  lecturasRecientes: Lectura[];
}

export interface ParcelaHumedadKpi {
  parcelaId: number;
  nombre: string;
  variedadUva: string;
  humedadActualPromedioPct: number;
  umbralMinimoPct: number;
  enRiesgoEstres: boolean;
}

export interface Kpis {
  totalNodos: number;
  nodosActivos: number;
  nodosDeepSleep: number;
  nodosAlertaIncendio: number;
  bateriaPromedioPct: number;
  rssiPromedioDbm: number;
  temperaturaAmbientePromedioC: number;
  humedadAmbientePromedioPct: number;
  temperaturaSueloPromedioC: number;
  humedadSueloPromedioPct: number;
  totalAlertasActivas: number;
  alertasIncendioActivas: number;
  alertasEstresHidricoActivas: number;
  totalParcelas: number;
  humedadPorParcela: ParcelaHumedadKpi[];
  insumosBajoStockMinimo: number;
  gradosBrixPromedio: number;
  costoTotalLaboresBob: number;
}

export interface Parcela {
  id: number;
  nombre: string;
  variedadUva: string;
  hectareas: number;
  umbralHumedadMinPct: number;
}

export interface Operario {
  id: number;
  nombre: string;
  ci: string;
  cargo: string;
}

export interface Insumo {
  id: number;
  nombre: string;
  categoria: string;
  stockActual: number;
  unidad: string;
  stockMinimo: number;
  costoUnitarioBob: number;
}

export interface Labor {
  id: number;
  parcelaId: number;
  parcelaNombre: string;
  operarioId: number;
  operarioNombre: string;
  operarioCargo: string;
  tipoLabor: string;
  fechaUtc: string;
  horas: number;
  insumoId?: number;
  insumoNombre?: string;
  insumoUnidad?: string;
  cantidadUsada: number;
  costoTotalBob: number;
  notas?: string;
}

export interface LaborCreate {
  parcelaId: number;
  operarioId: number;
  tipoLabor: string;
  horas: number;
  insumoId?: number | null;
  cantidadUsada: number;
  notas?: string;
}

export interface LaborCreada {
  mensaje: string;
  laborId: number;
  insumoUtilizado: string;
  stockRestante?: number;
  costoTotalBob: number;
}

export interface Lote {
  id: number;
  parcelaId: number;
  parcelaNombre: string;
  variedadUva: string;
  codigoLote: string;
  gradosBrixActuales: number;
  rendimientoEstimadoKg: number;
  estadoFenologico: string;
}

export interface PaqueteLog {
  id: number;
  codigoNodo: string;
  nivelCascada: number;
  fechaHoraUtc: string;
  temperaturaSueloC: number;
  humedadSueloPct: number;
  gasHumoPpm: number;
  voltajeBateria: number;
  flagsEstado: number;
}

export interface Alerta {
  id: number;
  nodoCodigo: string;
  fechaHoraUtc: string;
  tipoAlerta: string;
  valorDetectado: number;
  mensajeIdUnico: string;
  atendida: boolean;
  fechaAtencionUtc?: string;
}

export interface Toast {
  id: number;
  tipo: 'ok' | 'warn' | 'error';
  titulo: string;
  detalle?: string;
}
