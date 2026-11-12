import * as THREE from 'three';
import { Nodo } from '../core/models';
import { alturaTerreno, texturaResplandor } from './terrain';
import { SLOT_GAP_MS, SLOT_MS } from '../core/store';

export interface VisualNodo {
  nodo: Nodo;
  posicion: THREE.Vector3;
  grupo: THREE.Group;
  led: THREE.Mesh;
  luz: THREE.PointLight;
  pick: THREE.Mesh;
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

  private tSimulacionInicio = -1;
  private animandoCiclo = false;

  constructor() {
    this.grupo.name = 'redNodos3D';
  }

  get objetosClick(): THREE.Object3D[] {
    return this.pickObjects;
  }

  /**
   * Reconstruye o sincroniza la geometría de los nodos y los enlaces cascada.
   */
  sincronizar(nodos: Nodo[], alturaGateway: number): void {
    // Si no cambiaron los IDs, sólo actualizamos estados visuales
    const mismosIds = nodos.length === this.visualNodos.size && nodos.every(n => this.visualNodos.has(n.id));

    if (mismosIds) {
      this.actualizarEstados(nodos);
      return;
    }

    // Reconstrucción completa de la red
    while (this.grupo.children.length > 0) {
      this.grupo.remove(this.grupo.children[0]);
    }
    this.visualNodos.clear();
    this.enlaces.length = 0;
    this.pickObjects.length = 0;

    const nodoMap = new Map<number, Nodo>(nodos.map(n => [n.id, n]));

    // 1. Construir modelos de nodos de campo
    for (const nodo of nodos) {
      if (nodo.nivelCascada === 0) continue; // El Gateway GW-01 se modela en terrain.ts

      const x = nodo.posicionX3D;
      const z = nodo.posicionZ3D;
      const ySuelo = alturaTerreno(x, z);
      const pos = new THREE.Vector3(x, ySuelo, z);

      const visual = this.crearModeloNodo(nodo, pos);
      this.visualNodos.set(nodo.id, visual);
      this.grupo.add(visual.grupo);
      this.pickObjects.push(visual.pick);
    }

    // Posición del cabezal receptor del Gateway
    const posGw = new THREE.Vector3(0, alturaGateway, 0);

    // 2. Construir enlaces topológicos ESP-NOW
    for (const nodo of nodos) {
      if (nodo.nivelCascada === 0 || !nodo.nodoPadreId) continue;

      const origenVisual = this.visualNodos.get(nodo.id);
      if (!origenVisual) continue;

      const pOrigen = origenVisual.posicion.clone().add(new THREE.Vector3(0, 2.2, 0));
      let pDestino: THREE.Vector3;

      if (nodo.nodoPadreId === 1 || nodo.nodoPadreCodigo === 'GW-01' || nodo.nivelCascada === 1) {
        pDestino = posGw;
      } else {
        const padreVisual = this.visualNodos.get(nodo.nodoPadreId);
        pDestino = padreVisual ? padreVisual.posicion.clone().add(new THREE.Vector3(0, 2.2, 0)) : posGw;
      }

      this.crearEnlace(nodo.id, nodo.nodoPadreId, pOrigen, pDestino, nodo.rssiDbm, false);

      // Enlace de respaldo si existe
      if (nodo.nodoPadreRespaldoId) {
        const respaldoVisual = this.visualNodos.get(nodo.nodoPadreRespaldoId);
        if (respaldoVisual) {
          const pDestinoResp = respaldoVisual.posicion.clone().add(new THREE.Vector3(0, 2.2, 0));
          this.crearEnlace(nodo.id, nodo.nodoPadreRespaldoId, pOrigen, pDestinoResp, nodo.rssiDbm - 6, true);
        }
      }
    }
  }

  private crearModeloNodo(nodo: Nodo, pos: THREE.Vector3): VisualNodo {
    const grupo = new THREE.Group();
    grupo.position.copy(pos);

    // Poste de montaje táctico (aluminio anodizado oscuro)
    const geoPoste = new THREE.CylinderGeometry(0.06, 0.08, 2.2, 6);
    const matPoste = new THREE.MeshStandardMaterial({ color: 0x4a5560, metalness: 0.8, roughness: 0.3 });
    const poste = new THREE.Mesh(geoPoste, matPoste);
    poste.position.y = 1.1;
    poste.castShadow = true;
    grupo.add(poste);

    // Caja IP67 para ESP32 + Módulo de carga LiPo
    const geoCaja = new THREE.BoxGeometry(0.42, 0.55, 0.32);
    const matCaja = new THREE.MeshStandardMaterial({ color: 0x18242c, roughness: 0.45 });
    const caja = new THREE.Mesh(geoCaja, matCaja);
    caja.position.y = 1.85;
    caja.castShadow = true;
    grupo.add(caja);

    // Pequeño Panel Solar superior (tilted 30 grados)
    const geoPanel = new THREE.BoxGeometry(0.65, 0.04, 0.52);
    const matPanel = new THREE.MeshStandardMaterial({ color: 0x0c2538, metalness: 0.9, roughness: 0.2 });
    const panel = new THREE.Mesh(geoPanel, matPanel);
    panel.position.set(0, 2.18, 0);
    panel.rotation.x = 0.5;
    panel.castShadow = true;
    grupo.add(panel);

    // Si tiene sensor de humo MQ-2 (solo perímetro)
    if (nodo.tieneSensorHumoMq2) {
      const geoMq2 = new THREE.CylinderGeometry(0.12, 0.12, 0.24, 12);
      const matMq2 = new THREE.MeshStandardMaterial({ color: 0xd4af37, metalness: 0.7, roughness: 0.35 });
      const mq2 = new THREE.Mesh(geoMq2, matMq2);
      mq2.position.set(0.24, 1.85, 0);
      mq2.rotation.z = Math.PI / 2;
      grupo.add(mq2);
    }

    // Antena omnidireccional tipo látigo 2.4 GHz
    const geoAntena = new THREE.CylinderGeometry(0.02, 0.02, 0.65, 6);
    const antena = new THREE.Mesh(geoAntena, matPoste);
    antena.position.set(0, 2.5, 0.15);
    grupo.add(antena);

    // LED de baliza / estado telemetría
    const geoLed = new THREE.SphereGeometry(0.1, 10, 8);
    const colorLed = this.determinarColorEstado(nodo.estado);
    const matLed = new THREE.MeshBasicMaterial({ color: colorLed });
    const led = new THREE.Mesh(geoLed, matLed);
    led.position.set(0, 2.85, 0.15);
    grupo.add(led);

    const luz = new THREE.PointLight(colorLed, 2.5, 8, 2);
    luz.position.copy(led.position);
    grupo.add(luz);

    // Anillo táctico de selección en el suelo
    const geoAnillo = new THREE.RingGeometry(1.4, 1.7, 24);
    geoAnillo.rotateX(-Math.PI / 2);
    const matAnillo = new THREE.MeshBasicMaterial({
      color: 0x00f0b5,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0,
      depthWrite: false
    });
    const anilloSeleccion = new THREE.Mesh(geoAnillo, matAnillo);
    anilloSeleccion.position.y = 0.08;
    grupo.add(anilloSeleccion);

    // Cilindro invisible ampliado para Raycast picking interactivo
    const geoPick = new THREE.CylinderGeometry(1.6, 1.6, 3.5, 8);
    const matPick = new THREE.MeshBasicMaterial({ visible: false });
    const pick = new THREE.Mesh(geoPick, matPick);
    pick.position.y = 1.75;
    pick.userData = { tipo: 'nodo', nodoId: nodo.id };
    grupo.add(pick);

    return {
      nodo,
      posicion: pos,
      grupo,
      led,
      luz,
      pick,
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
    // Curvatura suave con elevación intermedia para visibilidad táctica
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

    this.enlaces.push({
      hijoId,
      padreId,
      esRespaldo,
      origen,
      destino,
      linea,
      curva,
      rssi
    });
  }

  private determinarColorEstado(estado: string): number {
    switch (estado) {
      case 'AlertaIncendio': return 0xff2e43; // Rojo carmesí
      case 'DeepSleep': return 0x3aa0ff;     // Azul reposo
      case 'PerdidaSincronia': return 0xffb84d; // Ámbar
      default: return 0x00f0b5;              // Cian/Esmeralda activo
    }
  }

  private determinarColorRssi(rssi: number): number {
    if (rssi >= -70) return 0x00f0b5; // Fuerte: cian
    if (rssi >= -80) return 0xffb84d; // Medio: ámbar
    return 0xff4757;                 // Débil: rojo
  }

  private actualizarEstados(nodos: Nodo[]): void {
    for (const nodo of nodos) {
      const visual = this.visualNodos.get(nodo.id);
      if (!visual) continue;
      visual.nodo = nodo;
      const c = this.determinarColorEstado(nodo.estado);
      (visual.led.material as THREE.MeshBasicMaterial).color.setHex(c);
      visual.luz.color.setHex(c);
    }
  }

  /**
   * Resalta el nodo seleccionado con su halo táctico.
   */
  setSeleccion(nodoId: number | null): void {
    for (const [id, visual] of this.visualNodos.entries()) {
      const mat = visual.anilloSeleccion.material as THREE.MeshBasicMaterial;
      mat.opacity = id === nodoId ? 0.9 : 0.0;
    }
  }

  /**
   * Dispara la animación secuencial de slots TDMA de la red en cascada:
   * Slot 1 (Nivel 3) -> Slot 2 (Nivel 2) -> Slot 3 (Nivel 1 -> GW).
   */
  iniciarCicloCascada(tiempoActual: number): void {
    this.tSimulacionInicio = tiempoActual;
    this.animandoCiclo = true;

    // Generar pulsos luminosos agrupados por niveles
    for (const enlace of this.enlaces) {
      if (enlace.esRespaldo) continue;

      const visualHijo = this.visualNodos.get(enlace.hijoId);
      if (!visualHijo) continue;

      const nivel = visualHijo.nodo.nivelCascada; // 3, 2, o 1
      // Nivel 3 transmite en slot 1, Nivel 2 en slot 2, Nivel 1 en slot 3
      const slotIndex = 3 - nivel; // 0, 1, 2
      const slotStart = tiempoActual + slotIndex * ((SLOT_MS + SLOT_GAP_MS) / 1000);

      const matSprite = new THREE.SpriteMaterial({
        map: this.texturaSprite,
        color: 0x00f0b5,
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

  /**
   * Genera onda expansiva pulsante en el nodo afectado por alerta MQ-2.
   */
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

    // Anillo de choque expansivo
    const geo = new THREE.RingGeometry(0.5, 1.2, 32);
    geo.rotateX(-Math.PI / 2);
    const mat = new THREE.MeshBasicMaterial({
      color: 0xff2e43,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.9,
      depthWrite: false
    });
    const anillo = new THREE.Mesh(geo, mat);
    anillo.position.copy(pos);
    this.grupo.add(anillo);

    // Humo / calor perimetral
    const humos: THREE.Sprite[] = [];
    for (let i = 0; i < 5; i++) {
      const matHumo = new THREE.SpriteMaterial({
        map: this.texturaSprite,
        color: 0xff4757,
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

    this.ondasIncendio.push({
      origen: pos,
      anillo,
      humoSprites: humos,
      tInicio: tiempoActual
    });
  }

  /**
   * Animación continua por fotograma (render loop).
   */
  actualizar(tiempoSegundos: number): void {
    // 1. Titileo de LEDs según estado (Alerta = parpadeo rápido)
    for (const visual of this.visualNodos.values()) {
      if (visual.nodo.estado === 'AlertaIncendio') {
        const parpadeo = Math.sin(tiempoSegundos * 12.0) > 0 ? 3.5 : 0.4;
        visual.luz.intensity = parpadeo;
      } else {
        visual.luz.intensity = 1.8 + 0.4 * Math.sin(tiempoSegundos * 3.0 + visual.nodo.id);
      }
    }

    // 2. Animar pulsos de transmisión cascada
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
        const mat = p.sprite.material as THREE.SpriteMaterial;
        mat.opacity = Math.sin(progreso * Math.PI) * 0.95;
      }
    }

    // 3. Animar ondas expansivas de incendio
    for (let i = this.ondasIncendio.length - 1; i >= 0; i--) {
      const onda = this.ondasIncendio[i];
      const elapsed = tiempoSegundos - onda.tInicio;
      const duracion = 5.0; // 5 segundos de onda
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

        // Humo elevándose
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
