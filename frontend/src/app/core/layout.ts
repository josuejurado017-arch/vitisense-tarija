import { Lectura, Nodo, Parcela, PerfilTopografico } from './models';

export type Point2D = [number, number]; // [x, z] en metros de escena

export interface BBox2D {
  xMin: number;
  xMax: number;
  zMin: number;
  zMax: number;
}

export const PERFIL_POLIGONO_DEFAULT: Record<PerfilTopografico, Point2D[]> = {
  PoligonoQuebrada: [
    [-98, -82], [-18, -94], [78, -78], [104, -14],
    [94, 52], [42, 92], [-28, 76], [-88, 64], [-106, -12]
  ],
  ValleEnL: [
    [-96, -86], [-16, -88], [-6, -12], [88, -8],
    [98, 48], [64, 86], [-18, 90], [-84, 74], [-102, 4]
  ],
  TerrazaRio: [
    [-94, -52], [-22, -78], [66, -64], [102, -24],
    [84, 38], [16, 66], [-58, 54], [-100, 12]
  ]
};

/** Parsea vertices JSON [[x,z], ...] de una finca con respaldo seguro al perfil topografico. */
export function parsePoligono(json?: string | null, perfil: PerfilTopografico = 'PoligonoQuebrada'): Point2D[] {
  if (json) {
    try {
      const parsed = JSON.parse(json);
      if (Array.isArray(parsed) && parsed.length >= 3) {
        const pts: Point2D[] = [];
        for (const item of parsed) {
          if (Array.isArray(item) && item.length >= 2 && Number.isFinite(Number(item[0])) && Number.isFinite(Number(item[1]))) {
            pts.push([Number(item[0]), Number(item[1])]);
          }
        }
        if (pts.length >= 3) return pts;
      }
    } catch {
      // fallback below
    }
  }
  return PERFIL_POLIGONO_DEFAULT[perfil] ?? PERFIL_POLIGONO_DEFAULT.PoligonoQuebrada;
}

/** Prueba exacta punto-en-poligono (Ray Casting) para recortar hileras y terreno a bordes organicos. */
export function pointInPolygon(x: number, z: number, poly: Point2D[]): boolean {
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const xi = poly[i][0], zi = poly[i][1];
    const xj = poly[j][0], zj = poly[j][1];
    const intersect = ((zi > z) !== (zj > z)) &&
      (x < ((xj - xi) * (z - zi)) / ((zj - zi) || 1e-9) + xi);
    if (intersect) inside = !inside;
  }
  return inside;
}

/** Distancia minima en metros desde (x, z) al perimetro de un poligono. */
export function distanceToPolygonEdge(x: number, z: number, poly: Point2D[]): number {
  let minD = Infinity;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const ax = poly[j][0], az = poly[j][1];
    const bx = poly[i][0], bz = poly[i][1];
    const dx = bx - ax, dz = bz - az;
    const lenSq = dx * dx + dz * dz;
    const t = lenSq > 0 ? Math.max(0, Math.min(1, ((x - ax) * dx + (z - az) * dz) / lenSq)) : 0;
    const px = ax + t * dx, pz = az + t * dz;
    const d = Math.hypot(x - px, z - pz);
    if (d < minD) minD = d;
  }
  return minD;
}

export function obtenerBBox(poly: Point2D[]): BBox2D {
  let xMin = Infinity, xMax = -Infinity, zMin = Infinity, zMax = -Infinity;
  for (const [x, z] of poly) {
    if (x < xMin) xMin = x;
    if (x > xMax) xMax = x;
    if (z < zMin) zMin = z;
    if (z > zMax) zMax = z;
  }
  return { xMin, xMax, zMin, zMax };
}

export function centroidePoligono(poly: Point2D[]): Point2D {
  if (poly.length === 0) return [0, 0];
  let sx = 0, sz = 0;
  for (const [x, z] of poly) { sx += x; sz += z; }
  return [sx / poly.length, sz / poly.length];
}

/** Color de racimo realista segun variedad de uva (tintas vs blancas). */
export function colorUvaPorVariedad(variedad: string): number {
  const v = variedad.toLowerCase();
  if (v.includes('moscatel') || v.includes('sauvignon') || v.includes('ugni') || v.includes('chardonnay') || v.includes('torront')) {
    return 0xc8c058; // Blanca dorada
  }
  if (v.includes('tannat') || v.includes('cabernet')) {
    return 0x220f36; // Tinta profunda
  }
  return 0x3b1552; // Syrah / Malbec
}

/** Determina el indice de cuartel al que pertenece una posicion (x, z) dentro del poligono. */
export function indiceCuartelEnPunto(
  x: number,
  z: number,
  poly: Point2D[],
  parcelas: Parcela[],
  perfil: PerfilTopografico
): number {
  if (parcelas.length <= 1) return 0;
  const bbox = obtenerBBox(poly);

  if (perfil === 'ValleEnL' && parcelas.length === 2) {
    // Brazo vertical oeste vs brazo ribera este
    return x < -8 ? 0 : 1;
  }

  const t = (z - bbox.zMin) / Math.max(1, bbox.zMax - bbox.zMin);
  const idx = Math.floor(t * parcelas.length);
  return Math.max(0, Math.min(parcelas.length - 1, idx));
}

/** Asigna un nodo a una parcela (usa parcelaId explicito si viene de BD, o cae a division espacial). */
export function parcelaIdDeNodo(
  n: Pick<Nodo, 'parcelaId' | 'posicionX3D' | 'posicionZ3D'>,
  parcelas: Parcela[],
  poly: Point2D[],
  perfil: PerfilTopografico
): number | null {
  if (n.parcelaId && parcelas.some(p => p.id === n.parcelaId)) {
    return n.parcelaId;
  }
  if (parcelas.length === 0) return null;
  const idx = indiceCuartelEnPunto(n.posicionX3D, n.posicionZ3D, poly, parcelas, perfil);
  return parcelas[idx]?.id ?? parcelas[0].id;
}

// --- Normalización de capas de calor (0..1) ---------------------------------
const clamp01 = (v: number) => Math.min(1, Math.max(0, v));

/** 0 = déficit hídrico severo, 1 = humedad capacitiva óptima. */
export const normHumedad = (l: Lectura) => clamp01((l.humedadSueloPct - 20) / 35);
/** 0 = suelo frío, 1 = estrés térmico radicular (DS18B20). */
export const normTemperatura = (l: Lectura): number | null =>
  l.temperaturaSueloC == null ? null : clamp01((l.temperaturaSueloC - 12) / 20);
/** Riesgo perimetral: máximo entre gas MQ-2 y temperatura ambiente anómala. */
export const normRiesgo = (l: Lectura): number | null =>
  l.gasHumoPpm == null ? null : Math.max(clamp01(l.gasHumoPpm / 350), clamp01((l.temperaturaAmbienteC - 28) / 20));

/** Misma formula del Copiloto local (IaAgronomicaService.ScoreMildiu), acotada a 0..95 %. */
export const riesgoMildiuPct = (l: Lectura) => {
  const t = l.temperaturaAmbienteC;
  const score = (t >= 17 && t <= 27 ? 32 : 12)
    + Math.max(0, (l.humedadAmbientePct - 36) * 1.4)
    + (l.humedadSueloPct > 44 ? 18 : 6)
    + ((l.lluviaMm ?? 0) > 2 ? 14 : 0);
  return Math.min(95, Math.max(0, score));
};
/** Oidio (Erysiphe necator): optimo 20-27 C con humedad del aire 40-70 % (igual que AgroRiesgos.cs). */
export const riesgoOidioPct = (l: Lectura) => {
  const t = l.temperaturaAmbienteC, h = l.humedadAmbientePct;
  const pt = t >= 20 && t <= 27 ? 55 : t >= 15 && t <= 30 ? 30 : 5;
  const ph = h >= 40 && h <= 70 ? 40 : h > 70 && h <= 85 ? 22 : 5;
  return Math.min(95, pt + ph);
};
/** Botrytis (Botrytis cinerea): 15-25 C con humedad del aire >= 90 % (igual que AgroRiesgos.cs). */
export const riesgoBotrytisPct = (l: Lectura) => {
  const t = l.temperaturaAmbienteC, h = l.humedadAmbientePct;
  const pt = t >= 15 && t <= 25 ? 40 : t >= 10 && t <= 30 ? 20 : 3;
  const ph = h >= 90 ? 50 : h >= 80 ? 32 : h >= 70 ? 15 : 2;
  return Math.min(95, pt + ph + (l.humedadSueloPct >= 75 ? 5 : 0));
};
export const normOidio = (l: Lectura) => clamp01((riesgoOidioPct(l) - 30) / 65);
export const normBotrytis = (l: Lectura) => clamp01((riesgoBotrytisPct(l) - 30) / 65);
/** Riesgo de helada: 0 con 8 C o mas, 1 con 0 C o menos. */
export const normHelada = (l: Lectura) => clamp01((8 - l.temperaturaAmbienteC) / 8);
/** 0 = 5 °C, 1 = 35 °C (temperatura del aire, sensor del nodo). */
export const normTempAire = (l: Lectura) => clamp01((l.temperaturaAmbienteC - 5) / 30);
/** 0 = aire seco (20 %), 1 = aire saturado (100 %). */
export const normHumAire = (l: Lectura) => clamp01((l.humedadAmbientePct - 20) / 80);
/** 0 = riesgo bajo (<= 30 %), umbral de alerta ~55 %, 1 = riesgo maximo (95 %). */
export const normMildiu = (l: Lectura) => clamp01((riesgoMildiuPct(l) - 30) / 65);
/** Exceso hidrico / drenaje deficiente: 0 = suelo drenado (<= 60 %), 1 = saturado (95 %). */
export const normDrenaje = (l: Lectura) => clamp01((l.humedadSueloPct - 60) / 35);

export const LEYENDAS = {
  humedad: { titulo: 'Humedad capacitiva suelo', min: '20% déficit', max: '55% óptimo', gradiente: 'linear-gradient(90deg,#ff4757,#ffb84d 40%,#00e08a 70%,#00f0d0)' },
  temperatura: { titulo: 'Temperatura radicular DS18B20', min: '12 °C', max: '32 °C', gradiente: 'linear-gradient(90deg,#3aa0ff,#00e0a0 35%,#ffb84d 70%,#ff4757)' },
  riesgo: { titulo: 'Riesgo térmico / humo MQ-2', min: 'Seguro', max: 'Incendio', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
  tempAire: { titulo: 'Temperatura del aire', min: '5 °C', max: '35 °C', gradiente: 'linear-gradient(90deg,#3aa0ff,#00e0a0 35%,#ffb84d 70%,#ff4757)' },
  humAire: { titulo: 'Humedad del aire', min: '20 %', max: '100 %', gradiente: 'linear-gradient(90deg,#ff4757,#ffb84d 40%,#00e08a 70%,#00f0d0)' },
  mildiu: { titulo: 'Riesgo de Mildiu', min: 'Bajo', max: 'Alto', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
  drenaje: { titulo: 'Exceso hidrico / drenaje', min: '60 % drenado', max: '95 % saturado', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
  oidio: { titulo: 'Riesgo de Oidio', min: 'Bajo', max: 'Alto', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
  botrytis: { titulo: 'Riesgo de Botrytis', min: 'Bajo', max: 'Alto', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
  helada: { titulo: 'Riesgo de helada', min: '8 C', max: '0 C', gradiente: 'linear-gradient(90deg,rgba(0,224,138,.25),#ffb84d 55%,#ff2e43)' },
} as const;
