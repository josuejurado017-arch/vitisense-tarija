import * as THREE from 'three';
import { Nodo, PerfilTopografico, nodoOperativo } from '../core/models';
import { alturaTerreno, texturaResplandor } from './terrain';
import { SLOT_GAP_MS, SLOT_MS } from '../core/store';

export interface VisualNodo {
  nodo: Nodo;
  posicion: THREE.Vector3;
  grupo: THREE.Group;
  led: THREE.Mesh;
  luz: THREE.PointLight;
  pick: THREE.Mesh;
  haloTelemetria: THREE.Mesh;
  anilloSeleccion: THREE.Mesh;
}

export interface EnlaceCascada {
  hijoId: number;
  padreId: number;
  esRespaldo: boolean;
  origen: THREE.Vector3;
  destino: THREE.Vector3;
  linea: THREE.Line;
  curva: THREE.QuadraticBezierCurve3;
  rssi: number;
}

export interface PulsoCascada {
  curva: THREE.QuadraticBezierCurve3;
  color: THREE.Color;
  tInicio: number;
  duracion: number;
  sprite: THREE.Sprite;
}

export interface OndaIncendio {
  origen: THREE.Vector3;
  anillo: THREE.Mesh;
  humoSprites: THREE.Sprite[];
  tInicio: number;
}

export class RedNodos3D {
  readonly grupo = new THREE.Group();
  private readonly visualNodos = new Map<number, VisualNodo>();
  private readonly enlaces: EnlaceCascada[] = [];
  private readonly pulsos: PulsoCascada[] = [];
  private readonly ondasIncendio: OndaIncendio[] = [];
  private readonly texturaSprite = texturaResplandor();
  private readonly pickObjects: THREE.Object3D[] = [];
  private ultimoPerfil: PerfilTopografico = 'PoligonoQuebrada';
  private ultimoGwKey = '';

  constructor() {
    this.grupo.name = 'redNodos3D';
  }

  get objetosClick(): THREE.Object3D[] {
    return this.pickObjects;
  }

  get cantidadNodosRenderizados(): number {
    return this.visualNodos.size;
  }

  /**
   * Reconstruye o sincroniza la geometría de los nodos y los enlaces cascada para la finca activa.
   */
  sincronizar(nodos: Nodo[], posGateway: THREE.Vector3, perfil: PerfilTopografico): void {
    const nodosCampo = nodos.filter(n => n.nivelCascada > 0);
    const gwKey = `${perfil}:${posGateway.x.toFixed(1)},${posGateway.z.toFixed(1)}`;
    const mismosIds =
      this.ultimoPerfil === perfil &&
      this.ultimoGwKey === gwKey &&
      nodosCampo.length === this.visualNodos.size &&
      nodosCampo.every(n => this.visualNodos.has(n.id));

    if (mismosIds) {
      this.actualizarEstados(nodosCampo);
      return;
    }

    this.ultimoPerfil = perfil;
    this.ultimoGwKey = gwKey;

    // Reconstrucción limpia de la red para la finca activa
    while (this.grupo.children.length > 0) {
      this.grupo.remove(this.grupo.children[0]);
    }
    this.visualNodos.clear();
    this.enlaces.length = 0;
    this.pulsos.length = 0;
    this.ondasIncendio.length = 0;
    this.pickObjects.length = 0;

    const gatewayNodoIds = new Set(nodos.filter(n => n.nivelCascada === 0).map(n => n.id));

    // 1. Construir modelos de nodos de campo (poste + caja IP67 + panel solar + antena + halo pulsante)
    for (const nodo of nodosCampo) {
      const x = nodo.posicionX3D;
      const z = nodo.posicionZ3D;
      const ySuelo = alturaTerreno(x, z, perfil);
      const pos = new THREE.Vector3(x, ySuelo, z);

      const visual = this.crearModeloNodo(nodo, pos);
      this.visualNodos.set(nodo.id, visual);
      this.grupo.add(visual.grupo);
      this.pickObjects.push(visual.pick);
    }

    // 2. Construir enlaces topológicos ESP-NOW hacia el padre o Gateway de la finca activa
    for (const nodo of nodosCampo) {
      const origenVisual = this.visualNodos.get(nodo.id);
      if (!origenVisual) continue;
      // Un nodo en mantenimiento no transmite: se dibuja en gris pero sin enlace ESP-NOW
      if (!nodoOperativo(nodo)) continue;

      const pOrigen = origenVisual.posicion.clone().add(new THREE.Vector3(0, 2.3, 0));
      let pDestino: THREE.Vector3;

      if (!nodo.nodoPadreId || gatewayNodoIds.has(nodo.nodoPadreId) || nodo.nivelCascada === 1) {
        pDestino = posGateway.clone();
      } else {
        const padreVisual = this.visualNodos.get(nodo.nodoPadreId);
        pDestino = padreVisual ? padreVisual.posicion.clone().add(new THREE.Vector3(0, 2.3, 0)) : posGateway.clone();
      }

      this.crearEnlace(nodo.id, nodo.nodoPadreId ?? 0, pOrigen, pDestino, nodo.rssiDbm, false);

      if (nodo.nodoPadreRespaldoId) {
        const respaldoVisual = this.visualNodos.get(nodo.nodoPadreRespaldoId);
        if (respaldoVisual) {
          const pDestinoResp = respaldoVisual.posicion.clone().add(new THREE.Vector3(0, 2.3, 0));
          this.crearEnlace(nodo.id, nodo.nodoPadreRespaldoId, pOrigen, pDestinoResp, nodo.rssiDbm - 6, true);
        }
      }
    }
  }

  private crearModeloNodo(nodo: Nodo, pos: THREE.Vector3): VisualNodo {
    const grupo = new THREE.Group();
    grupo.position.copy(pos);

    // Poste de montaje táctico (aluminio anodizado oscuro)
    const geoPoste = new THREE.CylinderGeometry(0.065, 0.085, 2.3, 6);
    const matPoste = new THREE.MeshStandardMaterial({ color: 0x566471, metalness: 0.8, roughness: 0.3 });
    const poste = new THREE.Mesh(geoPoste, matPoste);
    poste.position.y = 1.15;
    poste.castShadow = true;
    grupo.add(poste);

    // Caja IP67 para ESP32 + bateria 18650
    const geoCaja = new THREE.BoxGeometry(0.44, 0.56, 0.34);
    const matCaja = new THREE.MeshStandardMaterial({ color: 0x18242c, roughness: 0.45 });
    const caja = new THREE.Mesh(geoCaja, matCaja);
    caja.position.y = 1.88;
    caja.castShadow = true;
    grupo.add(caja);

    // Panel solar inclinado (30 grados)
    const geoPanel = new THREE.BoxGeometry(0.72, 0.04, 0.56);
    const matPanel = new THREE.MeshStandardMaterial({ color: 0x0e293f, metalness: 0.9, roughness: 0.2 });
    const panel = new THREE.Mesh(geoPanel, matPanel);
    panel.position.set(0, 2.24, 0);
    panel.rotation.x = 0.52;
    panel.castShadow = true;
    grupo.add(panel);

    // Sensor de humo MQ-2 en nodos perimetrales
    if (nodo.tieneSensorHumoMq2) {
      const geoMq2 = new THREE.CylinderGeometry(0.12, 0.12, 0.24, 12);
      const matMq2 = new THREE.MeshStandardMaterial({ color: 0xd97706, metalness: 0.7, roughness: 0.35 });
      const mq2 = new THREE.Mesh(geoMq2, matMq2);
      mq2.position.set(0.25, 1.88, 0);
      mq2.rotation.z = Math.PI / 2;
      grupo.add(mq2);
    }

    // Antena omnidireccional LoRa / ESP-NOW 2.4 GHz
    const geoAntena = new THREE.CylinderGeometry(0.022, 0.022, 0.72, 6);
    const antena = new THREE.Mesh(geoAntena, matPoste);
    antena.position.set(0, 2.58, 0.16);
    grupo.add(antena);

    // LED baliza superior
    const colorTelemetria = this.determinarColorTelemetria(nodo);
    const geoLed = new THREE.SphereGeometry(0.11, 10, 8);
    const matLed = new THREE.MeshBasicMaterial({ color: colorTelemetria });
    const led = new THREE.Mesh(geoLed, matLed);
    led.position.set(0, 2.96, 0.16);
    grupo.add(led);

    const luz = new THREE.PointLight(colorTelemetria, 2.2, 9, 2);
    luz.position.copy(led.position);
    grupo.add(luz);

    // Anillo halo pulsante en el suelo segun telemetria viva (cian/verde optimo, ambar deficit, rojo MQ-2)
    const geoHalo = new THREE.RingGeometry(1.05, 1.65, 28);
    geoHalo.rotateX(-Math.PI / 2);
    const matHalo = new THREE.MeshBasicMaterial({
      color: colorTelemetria,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.65,
      depthWrite: false
    });
    const haloTelemetria = new THREE.Mesh(geoHalo, matHalo);
    haloTelemetria.position.y = 0.18;
    grupo.add(haloTelemetria);

    // Anillo tactico exterior de seleccion
    const geoAnillo = new THREE.RingGeometry(2.0, 2.35, 32);
    geoAnillo.rotateX(-Math.PI / 2);
    const matAnillo = new THREE.MeshBasicMaterial({
      color: 0xf8fafc,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0,
      depthWrite: false
    });
    const anilloSeleccion = new THREE.Mesh(geoAnillo, matAnillo);
    anilloSeleccion.position.y = 0.24;
    grupo.add(anilloSeleccion);

    // Cilindro invisible ampliado para Raycast picking interactivo
    const geoPick = new THREE.CylinderGeometry(2.1, 2.1, 4.0, 8);
    const matPick = new THREE.MeshBasicMaterial({ visible: false });
    const pick = new THREE.Mesh(geoPick, matPick);
    pick.position.y = 1.9;
    pick.userData = { tipo: 'nodo', nodoId: nodo.id };
    grupo.add(pick);

    return {
      nodo,
      posicion: pos,
      grupo,
      led,
      luz,
      pick,
      haloTelemetria,
      anilloSeleccion
    };
  }

  private crearEnlace(
    hijoId: number,
    padreId: number,
    origen: THREE.Vector3,
    destino: THREE.Vector3,
    rssi: number,
    esRespaldo: boolean
  ): void {
    const distancia = origen.distanceTo(destino);
    const mid = new THREE.Vector3().addVectors(origen, destino).multiplyScalar(0.5);
    mid.y += Math.min(distancia * 0.14, 8.5);

    const curva = new THREE.QuadraticBezierCurve3(origen, mid, destino);
    const puntos = curva.getPoints(24);
    const geo = new THREE.BufferGeometry().setFromPoints(puntos);
    const colorHex = this.determinarColorRssi(rssi);

    const mat = esRespaldo
      ? new THREE.LineDashedMaterial({
          color: colorHex,
          dashSize: 1.5,
          gapSize: 1.2,
          transparent: true,
          opacity: 0.35,
          depthWrite: false
        })
      : new THREE.LineBasicMaterial({
          color: colorHex,
          transparent: true,
          opacity: 0.65,
          depthWrite: false
        });

    const linea = new THREE.Line(geo, mat);
    if (esRespaldo) linea.computeLineDistances();
    this.grupo.add(linea);

    this.enlaces.push({ hijoId, padreId, esRespaldo, origen, destino, linea, curva, rssi });
  }

  /** Color de halo y baliza segun telemetria viva: rojo MQ-2, ambar deficit hidrico, esmeralda/cian optimo. */
  private determinarColorTelemetria(nodo: Nodo): number {
    if (!nodoOperativo(nodo)) {
      return 0x64748b; // Gris: nodo en mantenimiento, sin telemetria valida
    }
    if (nodo.estado === 'AlertaIncendio' || (nodo.ultimaLectura && (nodo.ultimaLectura.gasHumoPpm ?? 0) >= 120)) {
      return 0xdc2626; // Rojo alerta MQ-2
    }
    if (nodo.estado === 'PerdidaSincronia' || (nodo.ultimaLectura && nodo.ultimaLectura.humedadSueloPct < 36.0)) {
      return 0xd97706; // Ambar deficit hidrico
    }
    if (nodo.estado === 'DeepSleep') {
      return 0x38bdf8; // Cian tecnico reposo
    }
    return 0x10b981; // Esmeralda optimo
  }

  private determinarColorRssi(rssi: number): number {
    if (rssi >= -70) return 0x10b981;
    if (rssi >= -80) return 0xd97706;
    return 0xdc2626;
  }

  private actualizarEstados(nodos: Nodo[]): void {
    for (const nodo of nodos) {
      const visual = this.visualNodos.get(nodo.id);
      if (!visual) continue;
      visual.nodo = nodo;
      const c = this.determinarColorTelemetria(nodo);
      (visual.led.material as THREE.MeshBasicMaterial).color.setHex(c);
      (visual.haloTelemetria.material as THREE.MeshBasicMaterial).color.setHex(c);
      visual.luz.color.setHex(c);
    }
  }

  setSeleccion(nodoId: number | null): void {
    for (const [id, visual] of this.visualNodos.entries()) {
      const mat = visual.anilloSeleccion.material as THREE.MeshBasicMaterial;
      mat.opacity = id === nodoId ? 0.92 : 0.0;
    }
  }

  iniciarCicloCascada(tiempoActual: number): void {
    for (const enlace of this.enlaces) {
      if (enlace.esRespaldo) continue;
      const visualHijo = this.visualNodos.get(enlace.hijoId);
      if (!visualHijo) continue;

      const nivel = visualHijo.nodo.nivelCascada;
      const slotIndex = Math.max(0, 3 - nivel);
      const slotStart = tiempoActual + slotIndex * ((SLOT_MS + SLOT_GAP_MS) / 1000);

      const matSprite = new THREE.SpriteMaterial({
        map: this.texturaSprite,
        color: 0x10b981,
        transparent: true,
        opacity: 0,
        blending: THREE.AdditiveBlending,
        depthWrite: false
      });
      const sprite = new THREE.Sprite(matSprite);
      sprite.scale.set(2.4, 2.4, 1.0);
      this.grupo.add(sprite);

      this.pulsos.push({
        curva: enlace.curva,
        color: new THREE.Color(this.determinarColorRssi(enlace.rssi)),
        tInicio: slotStart,
        duracion: SLOT_MS / 1000,
        sprite
      });
    }
  }

  dispararOndaIncendio(codigoNodo: string, tiempoActual: number): void {
    let targetVisual: VisualNodo | undefined;
    for (const v of this.visualNodos.values()) {
      if (v.nodo.codigoNodo === codigoNodo) {
        targetVisual = v;
        break;
      }
    }
    if (!targetVisual) return;

    const pos = targetVisual.posicion.clone().add(new THREE.Vector3(0, 0.4, 0));
    const geo = new THREE.RingGeometry(0.5, 1.2, 32);
    geo.rotateX(-Math.PI / 2);
    const mat = new THREE.MeshBasicMaterial({
      color: 0xdc2626,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.9,
      depthWrite: false
    });
    const anillo = new THREE.Mesh(geo, mat);
    anillo.position.copy(pos);
    this.grupo.add(anillo);

    const humos: THREE.Sprite[] = [];
    for (let i = 0; i < 5; i++) {
      const matHumo = new THREE.SpriteMaterial({
        map: this.texturaSprite,
        color: 0xdc2626,
        transparent: true,
        opacity: 0.7,
        blending: THREE.AdditiveBlending,
        depthWrite: false
      });
      const s = new THREE.Sprite(matHumo);
      s.position.copy(pos).add(new THREE.Vector3((Math.random() - 0.5) * 2, Math.random() * 2, (Math.random() - 0.5) * 2));
      s.scale.set(4, 4, 1);
      this.grupo.add(s);
      humos.push(s);
    }

    this.ondasIncendio.push({ origen: pos, anillo, humoSprites: humos, tInicio: tiempoActual });
  }

  actualizar(tiempoSegundos: number): void {
    // 1. Latido del anillo halo en el suelo + LED segun telemetria viva
    for (const visual of this.visualNodos.values()) {
      const enAlarma = visual.nodo.estado === 'AlertaIncendio' || (visual.nodo.ultimaLectura?.gasHumoPpm ?? 0) >= 120;
      const enDeficit = (visual.nodo.ultimaLectura?.humedadSueloPct ?? 45) < 36.0;
      const freq = enAlarma ? 9.0 : enDeficit ? 4.2 : 2.2;
      const pulso = 0.5 + 0.5 * Math.sin(tiempoSegundos * freq + visual.nodo.id);

      const scaleHalo = enAlarma ? 1.0 + pulso * 0.65 : 0.92 + pulso * 0.28;
      visual.haloTelemetria.scale.set(scaleHalo, scaleHalo, 1);
      (visual.haloTelemetria.material as THREE.MeshBasicMaterial).opacity = enAlarma
        ? 0.45 + pulso * 0.5
        : 0.32 + pulso * 0.38;

      if (enAlarma) {
        visual.luz.intensity = Math.sin(tiempoSegundos * 12.0) > 0 ? 3.5 : 0.4;
      } else {
        visual.luz.intensity = 1.6 + 0.45 * pulso;
      }
    }

    // 2. Animar pulsos cascada
    for (let i = this.pulsos.length - 1; i >= 0; i--) {
      const p = this.pulsos[i];
      const elapsed = tiempoSegundos - p.tInicio;
      if (elapsed < 0) {
        p.sprite.visible = false;
        continue;
      }
      p.sprite.visible = true;
      const progreso = elapsed / p.duracion;

      if (progreso >= 1.0) {
        this.grupo.remove(p.sprite);
        p.sprite.geometry.dispose();
        (p.sprite.material as THREE.Material).dispose();
        this.pulsos.splice(i, 1);
      } else {
        const pt = p.curva.getPoint(progreso);
        p.sprite.position.copy(pt);
        (p.sprite.material as THREE.SpriteMaterial).opacity = Math.sin(progreso * Math.PI) * 0.95;
      }
    }

    // 3. Animar ondas expansivas de incendio
    for (let i = this.ondasIncendio.length - 1; i >= 0; i--) {
      const onda = this.ondasIncendio[i];
      const elapsed = tiempoSegundos - onda.tInicio;
      const duracion = 5.0;
      if (elapsed > duracion) {
        this.grupo.remove(onda.anillo);
        onda.anillo.geometry.dispose();
        for (const s of onda.humoSprites) {
          this.grupo.remove(s);
          s.geometry.dispose();
        }
        this.ondasIncendio.splice(i, 1);
      } else {
        const tNorm = elapsed / duracion;
        const radio = 2.0 + tNorm * 38.0;
        onda.anillo.scale.set(radio, radio, radio);
        (onda.anillo.material as THREE.MeshBasicMaterial).opacity = (1.0 - tNorm) * 0.85;
        for (const s of onda.humoSprites) {
          s.position.y += 0.04;
          s.scale.multiplyScalar(1.006);
          (s.material as THREE.SpriteMaterial).opacity = (1.0 - tNorm) * 0.55;
        }
      }
    }
  }

  obtenerPosicionNodo(id: number): THREE.Vector3 | null {
    const v = this.visualNodos.get(id);
    return v ? v.posicion.clone().add(new THREE.Vector3(0, 2.2, 0)) : null;
  }
}
