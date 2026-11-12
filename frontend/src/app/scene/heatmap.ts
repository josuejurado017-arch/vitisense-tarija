import * as THREE from 'three';
import { CapaCalor, Nodo } from '../core/models';
import { alturaTerreno } from './terrain';
import { normHumedad, normRiesgo, normTemperatura } from '../core/layout';

const MAX_NODOS = 16;

/**
 * Malla volumétrica de interpolación IDW (Inverse Distance Weighting) proyectada
 * sobre el relieve topográfico de Tarija con un Custom ShaderMaterial en Three.js.
 */
export class HeatmapOverlay {
  readonly mesh: THREE.Mesh;
  private readonly material: THREE.ShaderMaterial;
  private readonly nodePositions: THREE.Vector2[] = [];
  private readonly nodeValues = new Float32Array(MAX_NODOS);

  constructor() {
    const size = 320;
    const segments = 160;
    const geo = new THREE.PlaneGeometry(size, size, segments, segments);
    geo.rotateX(-Math.PI / 2);

    // Ajustar los vértices a la topografía del terreno con un ligero offset Y (0.35m)
    const pos = geo.attributes['position'] as THREE.BufferAttribute;
    for (let i = 0; i < pos.count; i++) {
      const x = pos.getX(i);
      const z = pos.getZ(i);
      pos.setY(i, alturaTerreno(x, z) + 0.35);
    }
    geo.computeVertexNormals();

    for (let i = 0; i < MAX_NODOS; i++) {
      this.nodePositions.push(new THREE.Vector2(0, 0));
    }

    this.material = new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      blending: THREE.NormalBlending,
      side: THREE.DoubleSide,
      uniforms: {
        u_nodePositions: { value: this.nodePositions },
        u_nodeValues: { value: this.nodeValues },
        u_nodeCount: { value: 0 },
        u_layerType: { value: 0 }, // 0: Humedad, 1: Temp radicular, 2: Riesgo MQ-2
        u_time: { value: 0.0 },
        u_opacity: { value: 0.72 }
      },
      vertexShader: `
        varying vec3 vWorldPosition;
        varying vec2 vUv;
        void main() {
          vUv = uv;
          vec4 worldPos = modelMatrix * vec4(position, 1.0);
          vWorldPosition = worldPos.xyz;
          gl_Position = projectionMatrix * viewMatrix * worldPos;
        }
      `,
      fragmentShader: `
        uniform vec2 u_nodePositions[${MAX_NODOS}];
        uniform float u_nodeValues[${MAX_NODOS}];
        uniform int u_nodeCount;
        uniform int u_layerType;
        uniform float u_time;
        uniform float u_opacity;

        varying vec3 vWorldPosition;
        varying vec2 vUv;

        // Paleta táctica VitiSense según capa
        vec4 getColorHumedad(float val) {
          // 0.0 (Déficit rojo) -> 0.35 (Ámbar) -> 0.7 (Esmeralda) -> 1.0 (Cian óptimo)
          vec3 cRojo = vec3(1.0, 0.28, 0.34);
          vec3 cAmbar = vec3(1.0, 0.72, 0.30);
          vec3 cVerde = vec3(0.0, 0.88, 0.54);
          vec3 cCian = vec3(0.0, 0.94, 0.82);

          vec3 color;
          if (val < 0.35) {
            color = mix(cRojo, cAmbar, val / 0.35);
          } else if (val < 0.7) {
            color = mix(cAmbar, cVerde, (val - 0.35) / 0.35);
          } else {
            color = mix(cVerde, cCian, (val - 0.7) / 0.3);
          }
          return vec4(color, u_opacity * 0.75);
        }

        vec4 getColorTemperatura(float val) {
          // 0.0 (Frío azul) -> 0.4 (Verde) -> 0.75 (Ámbar) -> 1.0 (Calor rojo)
          vec3 cAzul = vec3(0.23, 0.63, 1.0);
          vec3 cVerde = vec3(0.0, 0.88, 0.63);
          vec3 cAmbar = vec3(1.0, 0.72, 0.30);
          vec3 cRojo = vec3(1.0, 0.28, 0.34);

          vec3 color;
          if (val < 0.4) {
            color = mix(cAzul, cVerde, val / 0.4);
          } else if (val < 0.75) {
            color = mix(cVerde, cAmbar, (val - 0.4) / 0.35);
          } else {
            color = mix(cAmbar, cRojo, (val - 0.75) / 0.25);
          }
          return vec4(color, u_opacity * 0.70);
        }

        vec4 getColorRiesgo(float val) {
          // 0.0 (Normal esmeralda suave) -> 0.4 (Alerta ámbar) -> 1.0 (Fuego carmesí brillante)
          vec3 cNormal = vec3(0.0, 0.88, 0.54);
          vec3 cAlerta = vec3(1.0, 0.68, 0.15);
          vec3 cIncendio = vec3(1.0, 0.12, 0.22);

          vec3 color;
          float alpha = u_opacity * 0.35;
          if (val < 0.35) {
            color = mix(cNormal, cAlerta, val / 0.35);
            alpha = mix(0.18, 0.45, val / 0.35);
          } else {
            color = mix(cAlerta, cIncendio, (val - 0.35) / 0.65);
            // Pulso dinámico cuando hay riesgo alto de humo/fuego
            float pulse = 0.5 + 0.5 * sin(u_time * 6.0);
            alpha = mix(0.55, 0.95, (val - 0.35) / 0.65) * (0.8 + 0.2 * pulse);
          }
          return vec4(color, alpha);
        }

        void main() {
          vec2 pos2D = vWorldPosition.xz;

          // Delimitar radio de influencia alrededor del polígono del viñedo
          float distCentro = length(pos2D);
          if (distCentro > 135.0 || u_nodeCount == 0) {
            discard;
          }

          // Interpolación IDW (Inverse Distance Weighting, potencia p = 2)
          float sumWeights = 0.0;
          float sumValues = 0.0;

          for (int i = 0; i < ${MAX_NODOS}; i++) {
            if (i >= u_nodeCount) break;
            float d = length(pos2D - u_nodePositions[i]);
            // Regularización para evitar singularidades en el punto del nodo
            float w = 1.0 / max(d * d, 18.0);
            sumWeights += w;
            sumValues += w * u_nodeValues[i];
          }

          float interpolado = clamp(sumValues / max(sumWeights, 0.0001), 0.0, 1.0);

          vec4 finalColor;
          if (u_layerType == 0) {
            finalColor = getColorHumedad(interpolado);
          } else if (u_layerType == 1) {
            finalColor = getColorTemperatura(interpolado);
          } else {
            finalColor = getColorRiesgo(interpolado);
          }

          // Desvanecimiento suave en los bordes del viñedo
          float fade = 1.0 - smoothstep(95.0, 130.0, distCentro);
          finalColor.a *= fade;

          // Malla sutil isométrica
          vec2 grid = abs(fract(pos2D / 4.6 - 0.5) - 0.5) / fwidth(pos2D / 4.6);
          float line = min(grid.x, grid.y);
          float gridFactor = 1.0 - min(line, 1.0);
          finalColor.rgb += vec3(0.08) * gridFactor * fade;

          gl_FragColor = finalColor;
        }
      `
    });

    this.mesh = new THREE.Mesh(geo, this.material);
    this.mesh.name = 'heatmapOverlay';
  }

  actualizar(nodos: Nodo[], capa: CapaCalor, tiempoSegundos: number): void {
    const nodosConLectura = nodos.filter(n => n.nivelCascada > 0 && n.ultimaLectura);
    const count = Math.min(nodosConLectura.length, MAX_NODOS);

    for (let i = 0; i < count; i++) {
      const n = nodosConLectura[i];
      const l = n.ultimaLectura!;
      this.nodePositions[i].set(n.posicionX3D, n.posicionZ3D);

      let val = 0.5;
      if (capa === 'humedad') val = normHumedad(l);
      else if (capa === 'temperatura') val = normTemperatura(l);
      else if (capa === 'riesgo') val = normRiesgo(l);

      this.nodeValues[i] = val;
    }

    let layerTypeInt = 0;
    if (capa === 'temperatura') layerTypeInt = 1;
    else if (capa === 'riesgo') layerTypeInt = 2;

    this.material.uniforms['u_nodeCount'].value = count;
    this.material.uniforms['u_layerType'].value = layerTypeInt;
    this.material.uniforms['u_time'].value = tiempoSegundos;
  }
}
