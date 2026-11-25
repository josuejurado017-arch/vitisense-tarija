import { Lectura, Nodo } from './models';

/**
 * Layout espacial del gemelo digital (unidades de escena ≈ metros relativos al GW-01).
 * Las parcelas se identifican por palabra clave del nombre devuelto por la API.
 */
export interface ParcelaLayout {
  clave: string;          // palabra clave para emparejar con Parcela.nombre
  xMin: number; xMax: number;
  zMin: number; zMax: number;
  colorUva: number;       // color de racimo (tinta / blanca)
}

export const PARCELAS_LAYOUT: ParcelaLayout[] = [
  { clave: 'Norte', xMin: -105, xMax: 105, zMin: -95, zMax: -22, colorUva: 0x3a1450 },     // Cuartel Santa Ana Norte (Syrah)
  { clave: 'Central', xMin: -105, xMax: 105, zMin: -18, zMax: 32, colorUva: 0x24103a },    // Cuartel Santa Ana Central (Tannat)
  { clave: 'Quebrada', xMin: -105, xMax: 105, zMin: 36, zMax: 100, colorUva: 0xc9c25a },   // Cuartel Perimetral Quebrada (Moscatel)
];

export function layoutDeParcela(nombre: string): ParcelaLayout | undefined {
  return PARCELAS_LAYOUT.find(l => nombre.toLowerCase().includes(l.clave.toLowerCase()));
}

/** Asigna un nodo a la parcela que lo contiene (o la más cercana por centro). */
export function claveParcelaDeNodo(n: Pick<Nodo, 'posicionX3D' | 'posicionZ3D'>): string {
  const x = n.posicionX3D, z = n.posicionZ3D;
  const dentro = PARCELAS_LAYOUT.find(l => x >= l.xMin && x <= l.xMax && z >= l.zMin && z <= l.zMax);
  if (dentro) return dentro.clave;
  let mejor = PARCELAS_LAYOUT[0], dMin = Infinity;
  for (const l of PARCELAS_LAYOUT) {
    const cx = (l.xMin + l.xMax) / 2, cz = (l.zMin + l.zMax) / 2;
    const d = (cx - x) ** 2 + (cz - z) ** 2;
    if (d < dMin) { dMin = d; mejor = l; }
  }
  return mejor.clave;
}

// --- Normalización de capas de calor (0..1) ---------------------------------
const clamp01 = (v: number) => Math.min(1, Math.max(0, v));

/** 0 = déficit hídrico severo, 1 = humedad capacitiva óptima. */
export const normHumedad = (l: Lectura) => clamp01((l.humedadSueloPct - 20) / 35);
/** 0 = suelo frío, 1 = estrés térmico radicular (DS18B20). */
export const normTemperatura = (l: Lectura) => clamp01((l.temperaturaSueloC - 12) / 20);
/** Riesgo perimetral: máximo entre gas MQ-2 y temperatura ambiente anómala. */
export const normRiesgo = (l: Lectura) =>
  Math.max(clamp01(l.gasHumoPpm / 350), clamp01((l.temperaturaAmbienteC - 28) / 20));

export const LEYENDAS = {
  humedad: { titulo: 'Humedad capacitiva suelo', min: '20% déficit', max: '55% óptimo', gradiente: 'linear-gradient(90deg,#ff4757,#ffb84d 40%,#00e08a 70%,#00f0d0)' },
  temperatura: { titulo: 'Temperatura radicular DS18B20', min: '12 °C', max: '32 °C', gradiente: 'linear-gradient(90deg,#3aa0ff,#00e0a0 35%,#ffb84d 70%,#ff4757)' },
  riesgo: { titulo: 'Riesgo térmico / humo MQ-2', min: 'Seguro', max: 'Incendio', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
} as const;
