import { Lectura, Nodo } from './models';

/**
 * Codificación de la trama binaria ESP-NOW (12 bytes, little-endian) que el nodo ESP32
 * envía en su slot. El Gateway la desempaqueta antes de llamar a /api/gateway/ingesta-paquete.
 *
 *  [0]     nodeId          u8
 *  [1..2]  T suelo ×100    i16   (DS18B20)
 *  [3..4]  H suelo ×100    u16   (capacitivo ADC1)
 *  [5..6]  T ambiente ×100 i16
 *  [7]     H ambiente %    u8
 *  [8..9]  Gas MQ-2 ppm    u16
 *  [10]    (Vbat-2.5)×100  u8    (Li-ion 18650)
 *  [11]    flags           u8
 */
export interface CampoTrama { etiqueta: string; bytes: string[]; clase: string; valor: string; }

export function codificarTrama(nodo: Nodo, l: Lectura): CampoTrama[] {
  const buf = new DataView(new ArrayBuffer(12));
  const nodeId = Number(nodo.codigoNodo.replace(/\D/g, '')) || 0;
  buf.setUint8(0, nodeId & 0xff);
  buf.setInt16(1, Math.round((l.temperaturaSueloC ?? 0) * 100), true);
  buf.setUint16(3, Math.round(Math.max(0, l.humedadSueloPct) * 100), true);
  buf.setInt16(5, Math.round(l.temperaturaAmbienteC * 100), true);
  buf.setUint8(7, Math.round(Math.min(255, Math.max(0, l.humedadAmbientePct))));
  buf.setUint16(8, Math.round(Math.min(65535, Math.max(0, l.gasHumoPpm ?? 0))), true);
  buf.setUint8(10, Math.round(Math.min(255, Math.max(0, ((l.voltajeBateria ?? 2.5) - 2.5) * 100))));
  buf.setUint8(11, l.flagsEstado & 0xff);

  const hex = (i: number) => buf.getUint8(i).toString(16).padStart(2, '0').toUpperCase();
  const rango = (a: number, b: number) => Array.from({ length: b - a + 1 }, (_, k) => hex(a + k));

  return [
    { etiqueta: 'ID', bytes: rango(0, 0), clase: 'b-id', valor: nodo.codigoNodo },
    { etiqueta: 'T.SUELO', bytes: rango(1, 2), clase: 'b-ts', valor: l.temperaturaSueloC == null ? '--' : `${l.temperaturaSueloC.toFixed(2)}°C` },
    { etiqueta: 'H.SUELO', bytes: rango(3, 4), clase: 'b-hs', valor: `${l.humedadSueloPct.toFixed(2)}%` },
    { etiqueta: 'T.AMB', bytes: rango(5, 6), clase: 'b-ta', valor: `${l.temperaturaAmbienteC.toFixed(2)}°C` },
    { etiqueta: 'H.AMB', bytes: rango(7, 7), clase: 'b-ha', valor: `${Math.round(l.humedadAmbientePct)}%` },
    { etiqueta: 'MQ-2', bytes: rango(8, 9), clase: 'b-gas', valor: l.gasHumoPpm == null ? '--' : `${Math.round(l.gasHumoPpm)}ppm` },
    { etiqueta: 'VBAT', bytes: rango(10, 10), clase: 'b-v', valor: l.voltajeBateria == null ? '--' : `${l.voltajeBateria.toFixed(2)}V` },
    { etiqueta: 'FLAGS', bytes: rango(11, 11), clase: 'b-f', valor: `0b${(l.flagsEstado & 0xff).toString(2).padStart(8, '0')}` },
  ];
}
