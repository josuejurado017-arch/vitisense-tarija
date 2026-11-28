import * as THREE from 'three';
import { CapaCalor, Nodo, PerfilTopografico, nodoOperativo } from '../core/models';
import { alturaTerreno } from './terrain';
import {
  PERFIL_POLIGONO_DEFAULT, Point2D, normBotrytis, normDrenaje, normHelada, normHumAire, normHumedad, normMildiu, normOidio,
  normRiesgo, normTempAire, normTemperatura
} from '../core/layout';

const MAX_NODOS = 16;
const MAX_POLY = 12;

/**
 * Malla volumetrica IDW recortada exactamente al poligono irregular de la finca activa
 * mediante prueba point-in-polygon ejecutada en el fragment shader GLSL.
 */
export class HeatmapOverlay {
  readonly mesh: THREE.Mesh;
  private readonly geo: THREE.PlaneGeometry;
  private readonly material: THREE.ShaderMaterial;
  private readonly nodePositions: THREE.Vector2[] = [];
  private readonly nodeValues = new Float32Array(MAX_NODOS);
  private readonly polyVerts: THREE.Vector2[] = [];
  /** Valor mostrado por nodo: se acerca al valor real de forma gradual para animar el cambio de color. */
  private readonly valoresMostrados = new Map<string, number>();
  private ultimoTiempo = 0;

  constructor() {
    const size = 280;
    const segments = 150;
    this.geo = new THREE.PlaneGeometry(size, size, segments, segments);
    this.geo.rotateX(-Math.PI / 2);

    for (let i = 0; i < MAX_NODOS; i++) this.nodePositions.push(new THREE.Vector2(0, 0));
    for (let i = 0; i < MAX_POLY; i++) this.polyVerts.push(new THREE.Vector2(0, 0));

    this.material = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      blending: THREE.NormalBlending,
      side: THREE.DoubleSide,
      uniforms: {
        u_nodePositions: { value: this.nodePositions },
        u_nodeValues: { value: this.nodeValues },
        u_nodeCount: { value: 0 },
        u_poly: { value: this.polyVerts },
        u_polyCount: { value: 0 },
        u_layerType: { value: 0 },
        u_time: { value: 0.0 },
        u_opacity: { value: 0.68 }
      },
      vertexShader: `
        varying vec3 vWorldPosition;
        void main() {
          vec4 worldPos = modelMatrix * vec4(position, 1.0);
          vWorldPosition = worldPos.xyz;
          gl_Position = projectionMatrix * viewMatrix * worldPos;
        }
      `,
      fragmentShader: `
        uniform vec2 u_nodePositions[${MAX_NODOS}];
        uniform float u_nodeValues[${MAX_NODOS}];
        uniform int u_nodeCount;
        uniform vec2 u_poly[${MAX_POLY}];
        uniform int u_polyCount;
        uniform int u_layerType;
        uniform float u_time;
        uniform float u_opacity;

        varying vec3 vWorldPosition;

        bool pointInPoly(vec2 p) {
          if (u_polyCount < 3) return false;
          bool inside = false;
          int j = u_polyCount - 1;
          for (int i = 0; i < ${MAX_POLY}; i++) {
            if (i >= u_polyCount) break;
            vec2 vi = u_poly[i];
            vec2 vj = u_poly[j];
            bool cond = ((vi.y > p.y) != (vj.y > p.y)) &&
                        (p.x < (vj.x - vi.x) * (p.y - vi.y) / (vj.y - vi.y + 0.00001) + vi.x);
            if (cond) inside = !inside;
            j = i;
          }
          return inside;
        }

        vec4 getColorHumedad(float val) {
          vec3 cRojo = vec3(0.86, 0.15, 0.15);
          vec3 cAmbar = vec3(0.85, 0.47, 0.02);
          vec3 cVerde = vec3(0.06, 0.72, 0.51);
          vec3 cCian = vec3(0.02, 0.80, 0.72);
          vec3 color;
          if (val < 0.35) color = mix(cRojo, cAmbar, val / 0.35);
          else if (val < 0.7) color = mix(cAmbar, cVerde, (val - 0.35) / 0.35);
          else color = mix(cVerde, cCian, (val - 0.7) / 0.3);
          return vec4(color, u_opacity * 0.70);
        }

        vec4 getColorTemperatura(float val) {
          vec3 cAzul = vec3(0.22, 0.58, 0.96);
          vec3 cVerde = vec3(0.06, 0.72, 0.51);
          vec3 cAmbar = vec3(0.85, 0.47, 0.02);
          vec3 cRojo = vec3(0.86, 0.15, 0.15);
          vec3 color;
          if (val < 0.4) color = mix(cAzul, cVerde, val / 0.4);
          else if (val < 0.75) color = mix(cVerde, cAmbar, (val - 0.4) / 0.35);
          else color = mix(cAmbar, cRojo, (val - 0.75) / 0.25);
          return vec4(color, u_opacity * 0.65);
        }

        vec4 getColorRiesgo(float val) {
          vec3 cNormal = vec3(0.06, 0.72, 0.51);
          vec3 cAlerta = vec3(0.85, 0.47, 0.02);
          vec3 cIncendio = vec3(0.86, 0.15, 0.15);
          vec3 color;
          float alpha = u_opacity * 0.30;
          if (val < 0.35) {
            color = mix(cNormal, cAlerta, val / 0.35);
            alpha = mix(0.16, 0.42, val / 0.35);
          } else {
            color = mix(cAlerta, cIncendio, (val - 0.35) / 0.65);
            float pulse = 0.5 + 0.5 * sin(u_time * 6.0);
            alpha = mix(0.50, 0.90, (val - 0.35) / 0.65) * (0.8 + 0.2 * pulse);
          }
          return vec4(color, alpha);
        }

        void main() {
          vec2 pos2D = vWorldPosition.xz;
          if (u_nodeCount == 0 || !pointInPoly(pos2D)) {
            discard;
          }

          float sumWeights = 0.0;
          float sumValues = 0.0;
          for (int i = 0; i < ${MAX_NODOS}; i++) {
            if (i >= u_nodeCount) break;
            float d = length(pos2D - u_nodePositions[i]);
            float w = 1.0 / max(d * d, 18.0);
            sumWeights += w;
            sumValues += w * u_nodeValues[i];
          }

          float interpolado = clamp(sumValues / max(sumWeights, 0.0001), 0.0, 1.0);

          vec4 finalColor;
          if (u_layerType == 0) finalColor = getColorHumedad(interpolado);
          else if (u_layerType == 1) finalColor = getColorTemperatura(interpolado);
          else finalColor = getColorRiesgo(interpolado);

          vec2 grid = abs(fract(pos2D / 4.6 - 0.5) - 0.5) / fwidth(pos2D / 4.6);
          float line = min(grid.x, grid.y);
          float gridFactor = 1.0 - min(line, 1.0);
          finalColor.rgb += vec3(0.06) * gridFactor;

          gl_FragColor = finalColor;
        }
      `
    });

    this.mesh = new THREE.Mesh(this.geo, this.material);
    this.mesh.name = 'heatmapOverlay';
    this.reconfigurarPoligono(PERFIL_POLIGONO_DEFAULT.PoligonoQuebrada, 'PoligonoQuebrada');
  }

  reconfigurarPoligono(poly: Point2D[], perfil: PerfilTopografico): void {
    const pos = this.geo.attributes['position'] as THREE.BufferAttribute;
    for (let i = 0; i < pos.count; i++) {
      const x = pos.getX(i);
      const z = pos.getZ(i);
      pos.setY(i, alturaTerreno(x, z, perfil) + 0.36);
    }
    pos.needsUpdate = true;
    this.geo.computeVertexNormals();

    const count = Math.min(poly.length, MAX_POLY);
    for (let i = 0; i < count; i++) {
      this.polyVerts[i].set(poly[i][0], poly[i][1]);
    }
    this.material.uniforms['u_polyCount'].value = count;
  }

  actualizar(nodos: Nodo[], capa: CapaCalor, tiempoSegundos: number): void {
    const nodosConLectura = nodos.filter(n => n.nivelCascada > 0 && n.ultimaLectura && nodoOperativo(n));

    // Interpolacion exponencial (~2 s) hacia el valor real: el color sube o baja de forma visible
    const dt = Math.min(0.25, Math.max(0, tiempoSegundos - this.ultimoTiempo));
    this.ultimoTiempo = tiempoSegundos;
    const factor = 1 - Math.exp(-dt * 2.2);

    let count = 0;
    for (const n of nodosConLectura) {
      if (count >= MAX_NODOS) break;
      const l = n.ultimaLectura!;

      let objetivo: number | null = null;
      switch (capa) {
        case 'humedad': objetivo = normHumedad(l); break;
        case 'temperatura': objetivo = normTemperatura(l); break;
        case 'riesgo': objetivo = normRiesgo(l); break;
        case 'tempAire': objetivo = normTempAire(l); break;
        case 'humAire': objetivo = normHumAire(l); break;
        case 'mildiu': objetivo = normMildiu(l); break;
        case 'drenaje': objetivo = normDrenaje(l); break;
        case 'oidio': objetivo = normOidio(l); break;
        case 'botrytis': objetivo = normBotrytis(l); break;
        case 'helada': objetivo = normHelada(l); break;
      }
      // Sin sensor para esta capa (ej. temperatura de suelo en nodos reales): el nodo no se interpola
      if (objetivo === null) continue;
      const clave = `${capa}:${n.id}`;
      const previo = this.valoresMostrados.get(clave) ?? objetivo;
      const mostrado = previo + (objetivo - previo) * factor;
      this.valoresMostrados.set(clave, mostrado);
      this.nodePositions[count].set(n.posicionX3D, n.posicionZ3D);
      this.nodeValues[count] = mostrado;
      count++;
    }

    // 0: escala hidrica, 1: escala termica, 2: escala de riesgo (verde -> ambar -> rojo pulsante)
    const layerTypeInt = capa === 'temperatura' || capa === 'tempAire' ? 1
      : capa === 'riesgo' || capa === 'mildiu' || capa === 'drenaje' || capa === 'oidio' || capa === 'botrytis' || capa === 'helada' ? 2
      : 0;

    this.material.uniforms['u_nodeCount'].value = count;
    this.material.uniforms['u_layerType'].value = layerTypeInt;
    this.material.uniforms['u_time'].value = tiempoSegundos;
  }
}
