// Contratos de datos espejo de la API VitiSense (.NET 8, JSON camelCase).
// Nota: el backend omite propiedades null (WhenWritingNull) -> campos opcionales.

export type EstadoNodo =
  | 'Activo'
  | 'DeepSleep'
  | 'AlertaIncendio'
  | 'PerdidaSincronia'
  | 'EnMantenimiento'
  | 'Reemplazado';

export type CapaCalor = 'humedad' | 'temperatura' | 'riesgo' | 'tempAire' | 'humAire' | 'mildiu' | 'drenaje' | 'oidio' | 'botrytis' | 'helada';

/** Historial productivo de un cuartel (P2) calculado con lecturas medidas. Sin costos. */
export interface HistorialCuartel {
  parcelaId: number; parcela: string; variedad: string;
  lote?: string | null; gradosBrix?: number | null; fenologia?: string | null;
  nodosReales: number; horasDatos: number;
  humedadSueloPromPct?: number | null; humedadSueloMinPct?: number | null; humedadSueloMaxPct?: number | null;
  gradosDia: number; horasRiesgoMildiu: number; horasRiesgoOidio: number; horasRiesgoBotrytis: number;
  horasHelada: number; horasCalor: number;
  riegos: number; riegosVerificados: number; riegosNoVerificados: number; riegosPendientes: number;
  aplicacionesFitosanitarias: number;
  insumos: { nombre: string; unidad: string; cantidad: number }[];
}

/** Nodos fuera de servicio: se dibujan en 3D pero no aportan telemetria a mapas, promedios ni IA. */
export const ESTADOS_NODO_FUERA_SERVICIO: readonly string[] = ['EnMantenimiento', 'Reemplazado'];
export const nodoOperativo = (n: { estado: string }): boolean => !ESTADOS_NODO_FUERA_SERVICIO.includes(n.estado);
export type Vista = 'vivo' | 'ordenes' | 'red' | 'ia' | 'infra' | 'labores' | 'inventario' | 'lotes' | 'impacto' | 'campo' | 'agua';
export type PerfilTopografico = 'PoligonoQuebrada' | 'ValleEnL' | 'TerrazaRio';

export interface FincaVinedo {
  id: number;
  codigo: string;
  nombre: string;
  ubicacionTarija: string;
  superficieHa: number;
  perfilTopografico: PerfilTopografico;
  verticesPoligonoJson: string;
  gatewayAsignado: string;
  totalParcelas: number;
  totalNodos: number;
  totalLotes: number;
}

export interface CrearFincaDto {
  nombre: string;
  ubicacionTarija: string;
  superficieHa: number;
  perfilTopografico: PerfilTopografico;
  variedadPrincipal?: string;
  gatewayAsignado?: string;
}

export type RolUsuario = 'OperarioCampo' | 'AdminEnologoBodega' | 'SoporteIoTVitiSense';

export interface TicketSoporteHardware {
  id: number;
  codigoTicket: string;
  codigoDispositivo: string;
  tipoFalla: string;
  descripcion: string;
  reportadoPor: string;
  rolReportante: string;
  fechaUtc: string;
  estado: 'Abierto' | 'Resuelto';
  resueltoPor?: string;
  notasResolucion?: string;
  fechaResolucionUtc?: string;
}

export interface UsuarioSistema {
  id: number;
  nombreCompleto: string;
  email: string;
  rol: RolUsuario;
  matriculaProfesional?: string;
  activo: boolean;
  ultimoAccesoUtc?: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface LoginResponse {
  token: string;
  expiracionUtc: string;
  usuario: UsuarioSistema;
}

export interface GatewayDispositivo {
  id: number;
  codigoGateway: string;
  nombreUbicacion: string;
  direccionIpLocal: string;
  puertoHttp: number;
  modoComunicacion: 'PushDesdeGateway' | 'PollingHaciaIp';
  apiKey: string;
  intervaloSincronizacionMin: number;
  ultimaConexionUtc?: string;
  estado: 'EnLinea' | 'OfflineBuffer' | 'Desconectado';
  notasTecnicas?: string;
}

export interface GatewayDiagnostico {
  gatewayId: string;
  modo: string;
  direccionIpLocal: string;
  puertoHttp: number;
  alcanzableDirecto: boolean;
  diagnostico: string;
  endpoints: {
    endpointPush: string;
    endpointOffline: string;
    endpointAlerta: string;
  };
  snippetEsp32: string;
}

export interface Lectura {
  id: number;
  nodoId: number;
  fechaHoraUtc: string;
  /** null: el nodo fisico no tiene sonda de suelo. */
  temperaturaSueloC?: number | null;
  humedadSueloPct: number;
  temperaturaAmbienteC: number;
  humedadAmbientePct: number;
  gasHumoPpm?: number | null;
  lluviaMm?: number | null;
  voltajeBateria?: number | null;
  flagsEstado: number;
  /** Enlace live de hardware: humedad cruda del sensor (humedadSueloPct guarda el promedio movil de 5). */
  humedadSueloCrudaPct?: number | null;
  /** Enlace live de hardware: lectura ADC cruda del sensor capacitivo de suelo. */
  sueloRawAdc?: number | null;
}

export interface Nodo {
  id: number;
  fincaId?: number;
  parcelaId?: number;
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

export interface NodoUpsert {
  id?: number;
  fincaId?: number;
  parcelaId?: number | null;
  codigoNodo: string;
  latitud: number;
  longitud: number;
  posicionX3D: number;
  posicionZ3D: number;
  nivelCascada: number;
  nodoPadreId?: number | null;
  nodoPadreRespaldoId?: number | null;
  tieneSensorHumoMq2: boolean;
  porcentajeBateria?: number;
  rssiDbm?: number;
  cicloDeepSleepMin: number;
  estado: EstadoNodo;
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
  fincaId?: number;
  nombre: string;
  variedadUva: string;
  hectareas: number;
  umbralHumedadMinPct: number;
}

export interface Operario {
  telefono?: string | null;
  id: number;
  nombre: string;
  ci: string;
  cargo: string;
  fincaId?: number;
  parcelaId?: number;
  usuarioId?: number;
  fincaNombre?: string;
  parcelaNombre?: string;
  email?: string;
  tieneCuenta?: boolean;
}

export interface OperarioCreate {
  telefono?: string;
  nombre: string;
  ci: string;
  cargo: string;
  fincaId: number | null;
  parcelaId: number | null;
  crearCuenta: boolean;
  email?: string;
  password?: string;
}

export interface ParcelaUpsert {
  fincaId: number;
  nombre: string;
  variedadUva: string;
  hectareas: number;
  umbralHumedadMinPct: number;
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
  usuarioRegistro?: string;
  usuarioRol?: string;
  /** Control interno con sensor real: Pendiente | Verificado | NoVerificado (null si no aplica). */
  verificacionSensor?: 'Pendiente' | 'Verificado' | 'NoVerificado' | null;
  humedadAntesPct?: number | null;
  humedadDespuesPct?: number | null;
  fechaVerificacionUtc?: string | null;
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

export interface LoteUpsert {
  id?: number;
  parcelaId: number;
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
  temperaturaSueloC?: number | null;
  humedadSueloPct: number;
  temperaturaAmbienteC?: number;
  humedadAmbientePct?: number;
  /** Presente solo en lecturas del enlace en vivo de hardware real. */
  humedadSueloCrudaPct?: number | null;
  sueloRawAdc?: number | null;
  gasHumoPpm?: number | null;
  lluviaMm?: number | null;
  voltajeBateria?: number | null;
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
  atendidaPor?: string;
}

export interface OrdenTrabajo {
  id: number;
  codigoOrden: string;
  parcelaId: number;
  parcelaNombre: string;
  variedadUva: string;
  operarioAsignadoId?: number;
  operarioNombre: string;
  tipoLabor: string;
  descripcionTarea: string;
  horasEstimadas: number;
  volumenAguaM3?: number;
  insumoSugeridoId?: number;
  insumoNombre?: string;
  insumoUnidad?: string;
  insumoStockActual?: number;
  cantidadSugerida: number;
  prioridad: 'Normal' | 'Alta' | 'Urgente';
  estado: 'Pendiente' | 'EnProgreso' | 'Completada';
  origen: 'IA_Aprobada' | 'Manual';
  firmaAutorizacion?: string;
  fechaCreacionUtc: string;
  fechaCompletadaUtc?: string;
  completadoPor?: string;
}

export interface PrediccionParcelaIa {
  recomendacionId?: number;
  parcelaId: number;
  parcelaNombre: string;
  variedadUva: string;
  hectareas: number;
  estadoFenologico: string;
  gradosBrix: number;
  humedadActualPct: number;
  humedadProyectada24hPct: number;
  humedadProyectada48hPct: number;
  umbralBasePct: number;
  umbralEfectivoRdiPct: number;
  temperaturaSueloC: number;
  vpdKpa: number;
  evapotranspiracionMmDia: number;
  lluviaMm?: number;
  riegoPospuestoPorLluvia?: boolean;
  indiceRiesgoFungicoPct: number;
  plagaObjetivo: string;
  nivelRiesgo: 'Bajo' | 'Moderado' | 'Alto' | 'Critico';
  dosisRecomendadaM3: number;
  horasRiegoRecomendadas: number;
  confianzaModeloPct: number;
  calidadSensor: string;
  anomaliaDetectada: boolean;
  explicacionFactores: string;
  estadoAprobacion: string;
  nodosAnalizados: number;
}

export interface AnalisisIaResponse {
  timestampUtc: string;
  modelo: string;
  ejecucionEdgeLocal: boolean;
  costoTokensApiUsd: number;
  predicciones: PrediccionParcelaIa[];
  historialHumanInTheLoop: {
    id: number;
    parcela: string;
    dosisRecomendadaM3: number;
    horasRiegoRecomendadas: number;
    estadoAprobacion: string;
    aprobadoPor: string;
    aprobadorRol?: string;
    matriculaFirma?: string;
    fechaDecisionUtc?: string;
    comentarioHumano?: string;
  }[];
}

export interface BenchmarkIaResponse {
  fechaEvaluacionUtc: string;
  totalCasosPrueba: number;
  metricas: {
    tradicional: {
      nombre: string;
      falsosPositivos: number;
      tasaFalsosPositivosPct: number;
      deteccionesTardias: number;
      anticipacionHoras: number;
      aguaProyectadaM3: number;
      precisionEstimadaPct: number;
    };
    vitisenseIa: {
      nombre: string;
      falsosPositivos: number;
      tasaFalsosPositivosPct: number;
      deteccionesAnticipadas: number;
      anticipacionHoras: number;
      aguaProyectadaM3: number;
      precisionEstimadaPct: number;
    };
    impactoComparativo: {
      reduccionFalsosPositivosPct: number;
      ahorroAguaM3: number;
      ahorroAguaPct: number;
      ahorroCostosBob: number;
    };
  };
  casosEvaluadosPorParcela: {
    parcela: string;
    variedad: string;
    fenologia: string;
    humedadObservadaPct: number;
    umbralEstaticoPct: number;
    umbralIaRdiPct: number;
    decisionTradicional: string;
    decisionVitiSenseIa: string;
    ventajaIa: string;
  }[];
  matrizArquitecturaIa: {
    modulo: string;
    usaIa: boolean;
    tecnica: string;
    justificacion: string;
  }[];
  verificacionEtica: {
    pilar: string;
    estado: string;
    detalle: string;
  }[];
}

export interface Toast {
  id: number;
  tipo: 'ok' | 'warn' | 'error';
  titulo: string;
  detalle?: string;
}

// --- Gestion de campo / Telegram / bitacora ---------------------------------
export interface CampoOperario {
  id: number; nombre: string; ci: string; cargo: string;
  usuarioId?: number; cuenta: string | null; telefono: string | null;
  telefonoActualizadoPor: number | null; telefonoActualizadoUtc: string | null;
  fincaId: number | null; parcelaId: number | null; parcelaIds: number[];
  activo: boolean; telegram: 'Vinculado' | 'Sin vincular';
}
export interface InvitacionTelegram { enlace: string; venceUtc: string }
export interface CampoEstado {
  estado: string; tokenConfigurado: boolean; transporte: string; receptorActivo: boolean; credencialesValidadas: boolean; ultimoPollingUtc?: string;
  telegramActivo: boolean; modo: string; bot: string; botEsperado?: string; enlaceWebValido: boolean; diagnostico: string; farmbox: string;
}
export interface CampoEnlaces { telegram: string; web: string; mensaje: string }
export interface CampoIncidence { id: number; codigo: string; parcelaId: number; categoria: string; descripcion: string; prioridad: string; estado: string; operarioId: number; usuarioId: number; fechaRegistroUtc: string }
export interface CampoProposal { id: number; incidenciaId: number; descripcion: string; origen: string; estado: string; fechaUtc: string }
export interface CampoWork { id: number; parcelaId: number; ordenId: number | null; incidenciaId: number | null; operarioId: number; usuarioId: number; actividad: string; observaciones: string; resultado: string; verificacion: string; finUtc: string }
export interface CampoConsumption { id: number; trabajoId: number; insumoId: number; cantidad: number; unidad: string; almacen: string | null; loteInventario: string | null; costoUnitarioBob: number }
export interface CampoMovement { id: number; consumoId: number; trabajoId: number; delta: number; motivo: string; fechaUtc: string }
export interface CampoAttachment { id: string; incidenciaId: number | null; trabajoId: number | null; muestraId: number | null; nombre: string; estado: string; mime: string }
export interface CampoSample { id: number; parcelaId: number; fechaTomaUtc: string; profundidadCm: number | null; resultados: string; estado: string }
export interface CampoResumen {
  parcelas: Parcela[];
  incidencias: CampoIncidence[];
  propuestas: CampoProposal[];
  trabajos: CampoWork[];
  autores: { id: number; nombreCompleto: string }[];
  consumos: CampoConsumption[];
  movimientos: CampoMovement[];
  insumos: { id: number; nombre: string; unidad: string; stockActual: number }[];
  muestras: CampoSample[];
  adjuntos: CampoAttachment[];
  actualizadoUtc: string;
}
export interface CampoMapa {
  parcelas: { id: number; nombre: string; geoJson: string | null; geografiaVerificadaUtc: string | null }[];
  sensores: { id: number; codigoNodo: string; parcelaId: number; latitud: number; longitud: number }[];
  problemas: { id: number; codigo: string; parcelaId: number; latitud: number; longitud: number }[];
  muestras: { id: number; parcelaId: number; latitud: number; longitud: number }[];
  actualizadoUtc: string; aviso: string;
}
