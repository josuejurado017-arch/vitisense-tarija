import {
  AfterViewInit,
  Component,
  ElementRef,
  NgZone,
  OnDestroy,
  ViewChild,
  effect,
  inject
} from '@angular/core';
import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { AuthService } from '../core/auth.service';
import { centroidePoligono, parsePoligono } from '../core/layout';
import { FincaVinedo, PerfilTopografico } from '../core/models';
import { VitiStore } from '../core/store';
import { HeatmapOverlay } from './heatmap';
import { RedNodos3D } from './nodes';
import {
  PickParcela3D,
  crearContextoFinca,
  crearGateway,
  crearTerreno,
  crearVinedoPoligonal
} from './terrain';

declare global {
  interface Window {
    __VITISENSE_3D__?: {
      fincaId: number | null;
      fincaCodigo: string;
      fincaNombre: string;
      perfil: PerfilTopografico;
      verticesCount: number;
      verticesHash: string;
      totalPostes: number;
      totalCanopias: number;
      nodosRenderizados: number;
      gatewayCodigo: string;
    };
  }
}

@Component({
  selector: 'app-scene',
  standalone: true,
  template: `
    <div class="scene-container" #container>
      <canvas #canvas class="webgl-canvas"></canvas>
    </div>
  `,
  styles: [`
    :host {
      display: block;
      width: 100vw;
      height: 100vh;
      position: absolute;
      top: 0;
      left: 0;
      overflow: hidden;
      z-index: 1;
    }
    .scene-container {
      width: 100%;
      height: 100%;
      position: relative;
    }
    .webgl-canvas {
      width: 100%;
      height: 100%;
      display: block;
      outline: none;
    }
  `]
})
export class SceneComponent implements AfterViewInit, OnDestroy {
  @ViewChild('container', { static: true }) containerRef!: ElementRef<HTMLDivElement>;
  @ViewChild('canvas', { static: true }) canvasRef!: ElementRef<HTMLCanvasElement>;

  private readonly store = inject(VitiStore);
  private readonly auth = inject(AuthService);
  private readonly ngZone = inject(NgZone);

  private renderer!: THREE.WebGLRenderer;
  private scene!: THREE.Scene;
  private camera!: THREE.PerspectiveCamera;
  private controls!: OrbitControls;

  private fincaGroup = new THREE.Group();
  private heatmap!: HeatmapOverlay;
  private redNodos!: RedNodos3D;
  private gatewayInfo!: ReturnType<typeof crearGateway>;
  private parcelasPickMeshes: PickParcela3D[] = [];
  private escenaLista = false;
  private ultimaFirmaFinca = '';

  private animFrameId: number | null = null;
  private clock = new THREE.Clock();

  private raycaster = new THREE.Raycaster();
  private mouse = new THREE.Vector2();
  private isPointerDown = false;
  private pointerDownPos = { x: 0, y: 0 };

  private camLerping = false;
  private camTargetPos = new THREE.Vector3(0, 118, 178);
  private controlsTargetPos = new THREE.Vector3(0, 4, 0);

  constructor() {
    // Reconstruir geometria 3D irregular al cambiar de finca o al cargarse parcelas/nodos de la finca
    effect(() => {
      const finca = this.store.fincaActiva();
      const nodos = this.store.nodos();
      const parcelas = this.store.parcelas();
      const cambioTick = this.store.cambiarFincaTick();
      if (!this.escenaLista) return;

      const gwNode = nodos.find(n => n.nivelCascada === 0);
      const firma = `${finca?.id ?? 0}|${finca?.perfilTopografico ?? 'PoligonoQuebrada'}|${finca?.verticesPoligonoJson ?? ''}|${parcelas.length}|${gwNode?.codigoNodo ?? ''}|${cambioTick}`;
      if (firma !== this.ultimaFirmaFinca) {
        this.ultimaFirmaFinca = firma;
        this.ngZone.runOutsideAngular(() => {
          this.reconstruirFinca3D(finca, cambioTick > 0);
        });
      } else if (this.redNodos && this.gatewayInfo && nodos.length > 0) {
        const perfil = finca?.perfilTopografico ?? 'PoligonoQuebrada';
        this.redNodos.sincronizar(nodos, this.gatewayInfo.posEnlace, perfil);
        if (window.__VITISENSE_3D__) {
          window.__VITISENSE_3D__.nodosRenderizados = this.redNodos.cantidadNodosRenderizados;
        }
      }
    });

    effect(() => {
      const nodoId = this.store.nodoSeleccionadoId();
      if (this.redNodos) {
        this.redNodos.setSeleccion(nodoId);
        if (nodoId) {
          const p = this.redNodos.obtenerPosicionNodo(nodoId);
          if (p) this.enfocarPunto(p, 32);
        }
      }
    });

    effect(() => {
      const pId = this.store.parcelaSeleccionadaId();
      if (pId) {
        const item = this.parcelasPickMeshes.find(m => m.parcela.id === pId);
        if (item) this.enfocarPunto(item.centro, 72);
      }
    });

    effect(() => {
      const tick = this.store.cascadaTick();
      if (tick > 0 && this.redNodos) {
        this.redNodos.iniciarCicloCascada(this.clock.getElapsedTime());
      }
    });

    effect(() => {
      const inc = this.store.incendioTick();
      if (inc && this.redNodos) {
        this.redNodos.dispararOndaIncendio(inc.codigo, this.clock.getElapsedTime());
      }
    });

    effect(() => {
      const r = this.store.resetCamaraTick();
      if (r > 0) {
        this.enfocarVistaFinca(this.store.fincaActiva());
      }
    });

    effect(() => {
      const isAuth = this.auth.isAuthenticated();
      if (this.controls) {
        this.controls.autoRotate = !isAuth;
        this.controls.autoRotateSpeed = 0.55;
      }
    });
  }

  ngAfterViewInit(): void {
    this.ngZone.runOutsideAngular(() => {
      this.initThree();
      this.construirEscenaBase();
      this.bindEventos();
      this.iniciarLoop();
    });
  }

  ngOnDestroy(): void {
    if (this.animFrameId !== null) {
      cancelAnimationFrame(this.animFrameId);
    }
    window.removeEventListener('resize', this.onWindowResize);
    this.limpiarFincaGroup();
    this.controls?.dispose();
    this.renderer?.dispose();
  }

  private initThree(): void {
    const width = this.containerRef.nativeElement.clientWidth || window.innerWidth;
    const height = this.containerRef.nativeElement.clientHeight || window.innerHeight;

    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x0f1419);
    this.scene.fog = new THREE.FogExp2(0x0f1419, 0.0024);

    this.camera = new THREE.PerspectiveCamera(46, width / height, 0.5, 950);
    this.camera.position.set(0, 118, 178);

    this.renderer = new THREE.WebGLRenderer({
      canvas: this.canvasRef.nativeElement,
      antialias: true,
      powerPreference: 'high-performance'
    });
    this.renderer.setSize(width, height);
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFShadowMap;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.06;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.055;
    this.controls.maxPolarAngle = Math.PI / 2 - 0.03;
    this.controls.minDistance = 14;
    this.controls.maxDistance = 420;
    this.controls.target.set(0, 4, 0);
    this.controls.autoRotate = !this.auth.isAuthenticated();
    this.controls.autoRotateSpeed = 0.55;
  }

  private construirEscenaBase(): void {
    const hemiLight = new THREE.HemisphereLight(0xd6e8fa, 0x1a241e, 0.95);
    hemiLight.position.set(0, 150, 0);
    this.scene.add(hemiLight);

    const sunLight = new THREE.DirectionalLight(0xfff5e6, 2.35);
    sunLight.position.set(130, 190, 85);
    sunLight.castShadow = true;
    sunLight.shadow.mapSize.width = 2048;
    sunLight.shadow.mapSize.height = 2048;
    sunLight.shadow.camera.near = 10;
    sunLight.shadow.camera.far = 480;
    const d = 160;
    sunLight.shadow.camera.left = -d;
    sunLight.shadow.camera.right = d;
    sunLight.shadow.camera.top = d;
    sunLight.shadow.camera.bottom = -d;
    sunLight.shadow.bias = -0.0004;
    this.scene.add(sunLight);

    const fillLight = new THREE.DirectionalLight(0x10b981, 0.24);
    fillLight.position.set(-120, 80, -100);
    this.scene.add(fillLight);

    this.fincaGroup.name = 'fincaPoligonalGroup';
    this.scene.add(this.fincaGroup);

    this.heatmap = new HeatmapOverlay();
    this.scene.add(this.heatmap.mesh);

    this.redNodos = new RedNodos3D();
    this.scene.add(this.redNodos.grupo);

    this.escenaLista = true;
    this.reconstruirFinca3D(this.store.fincaActiva(), false);
  }

  private limpiarFincaGroup(): void {
    this.fincaGroup.traverse(obj => {
      if ((obj as THREE.Mesh).geometry) {
        (obj as THREE.Mesh).geometry.dispose();
      }
      const mat = (obj as THREE.Mesh).material;
      if (Array.isArray(mat)) mat.forEach(m => m.dispose());
      else if (mat) mat.dispose();
    });
    while (this.fincaGroup.children.length > 0) {
      this.fincaGroup.remove(this.fincaGroup.children[0]);
    }
    this.parcelasPickMeshes = [];
  }

  private reconstruirFinca3D(finca: FincaVinedo | null, animarCamara: boolean): void {
    this.limpiarFincaGroup();

    const perfil: PerfilTopografico = finca?.perfilTopografico ?? 'PoligonoQuebrada';
    const poly = parsePoligono(finca?.verticesPoligonoJson, perfil);
    const nodos = this.store.nodos();
    const parcelas = this.store.parcelas();

    // 1. Terreno topografico coloreado con la silueta poligonal irregular
    const terreno = crearTerreno(poly, perfil);
    this.fincaGroup.add(terreno);

    // 2. Ubicacion del Gateway solar en el punto alto del terreno
    const gwNodo = nodos.find(n => n.nivelCascada === 0);
    const gwX = gwNodo ? gwNodo.posicionX3D : (perfil === 'ValleEnL' ? -56 : perfil === 'TerrazaRio' ? -34 : -18);
    const gwZ = gwNodo ? gwNodo.posicionZ3D : (perfil === 'ValleEnL' ? -62 : perfil === 'TerrazaRio' ? -48 : -68);
    this.gatewayInfo = crearGateway(gwX, gwZ, perfil);
    this.fincaGroup.add(this.gatewayInfo.grupo);

    // 3. Hileras de vid recortadas exactamente mediante pointInPolygon
    const evitar = nodos.map(n => ({ x: n.posicionX3D, z: n.posicionZ3D }));
    evitar.push({ x: gwX, z: gwZ });
    const vinedo = crearVinedoPoligonal(poly, parcelas, perfil, evitar);
    this.fincaGroup.add(vinedo.grupo);

    // 4. Contexto vitivinicola realista (perimetro, camino, quebrada/rio/acequia, caseta de bombeo)
    const contexto = crearContextoFinca(poly, parcelas, perfil);
    this.fincaGroup.add(contexto.grupo);
    this.parcelasPickMeshes = contexto.picks;

    // 5. Reconfigurar malla de calor IDW al poligono exacto de la finca
    this.heatmap.reconfigurarPoligono(poly, perfil);

    // 6. Reconstruir sensores ESP-NOW y enlaces hacia la torre Gateway de la finca
    this.redNodos.sincronizar(nodos, this.gatewayInfo.posEnlace, perfil);

    // 7. Transicion suave de camara al cambiar de finca
    if (animarCamara) {
      this.enfocarVistaFinca(finca);
    }

    // 8. Telemetria de diagnostico de escena 3D para verificacion automatizada
    window.__VITISENSE_3D__ = {
      fincaId: finca?.id ?? null,
      fincaCodigo: finca?.codigo ?? 'FIN-STA-ANA',
      fincaNombre: finca?.nombre ?? 'Finca Santa Ana',
      perfil,
      verticesCount: poly.length,
      verticesHash: poly.map(p => `${p[0]},${p[1]}`).join('|'),
      totalPostes: vinedo.totalPostes,
      totalCanopias: vinedo.totalCanopias,
      nodosRenderizados: this.redNodos.cantidadNodosRenderizados,
      gatewayCodigo: finca?.gatewayAsignado ?? 'GW-01'
    };
  }

  private enfocarVistaFinca(finca: FincaVinedo | null): void {
    const perfil: PerfilTopografico = finca?.perfilTopografico ?? 'PoligonoQuebrada';
    const poly = parsePoligono(finca?.verticesPoligonoJson, perfil);
    const [cx, cz] = centroidePoligono(poly);

    this.controlsTargetPos.set(cx, 4, cz);
    if (perfil === 'ValleEnL') {
      // Angulo noreste elevado para apreciar la forma en L y el rio
      this.camTargetPos.set(cx + 125, 128, cz + 148);
    } else if (perfil === 'TerrazaRio') {
      // Angulo suroeste para apreciar las terrazas escalonadas y acequia
      this.camTargetPos.set(cx - 108, 108, cz + 158);
    } else {
      // Encuadre clasico sobre el poligono trapezoidal y quebrada sur
      this.camTargetPos.set(cx + 22, 118, cz + 178);
    }
    this.camLerping = true;
  }

  private bindEventos(): void {
    window.addEventListener('resize', this.onWindowResize);
    const canvas = this.canvasRef.nativeElement;
    canvas.addEventListener('pointerdown', (e) => {
      this.isPointerDown = true;
      this.pointerDownPos = { x: e.clientX, y: e.clientY };
    });
    canvas.addEventListener('pointerup', (e) => {
      if (!this.isPointerDown) return;
      this.isPointerDown = false;
      const dx = Math.abs(e.clientX - this.pointerDownPos.x);
      const dy = Math.abs(e.clientY - this.pointerDownPos.y);
      if (dx < 5 && dy < 5) {
        this.handleClick(e);
      }
    });
  }

  private onWindowResize = (): void => {
    if (!this.containerRef?.nativeElement) return;
    const width = this.containerRef.nativeElement.clientWidth || window.innerWidth;
    const height = this.containerRef.nativeElement.clientHeight || window.innerHeight;
    this.camera.aspect = width / height;
    this.camera.updateProjectionMatrix();
    this.renderer.setSize(width, height);
  };

  private handleClick(event: MouseEvent): void {
    const rect = this.canvasRef.nativeElement.getBoundingClientRect();
    this.mouse.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
    this.mouse.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;
    this.raycaster.setFromCamera(this.mouse, this.camera);

    const nodoIntersects = this.raycaster.intersectObjects(this.redNodos.objetosClick, false);
    if (nodoIntersects.length > 0) {
      const nodoId = nodoIntersects[0].object.userData['nodoId'] as number;
      if (nodoId) {
        this.ngZone.run(() => this.store.seleccionarNodo(nodoId));
        return;
      }
    }

    const pickParcelas = this.parcelasPickMeshes.map(p => p.mesh);
    const parcelaIntersects = this.raycaster.intersectObjects(pickParcelas, false);
    if (parcelaIntersects.length > 0) {
      const hit = this.parcelasPickMeshes.find(p => p.mesh === parcelaIntersects[0].object);
      if (hit) {
        this.ngZone.run(() => this.store.seleccionarParcela(hit.parcela.id));
      }
    }
  }

  private enfocarPunto(punto: THREE.Vector3, distanciaCamara: number): void {
    this.controlsTargetPos.copy(punto);
    this.camTargetPos.set(
      punto.x + distanciaCamara * 0.55,
      punto.y + distanciaCamara * 0.72,
      punto.z + distanciaCamara * 0.78
    );
    this.camLerping = true;
  }

  private iniciarLoop(): void {
    const render = () => {
      this.animFrameId = requestAnimationFrame(render);
      const elapsed = this.clock.getElapsedTime();

      if (this.camLerping) {
        this.camera.position.lerp(this.camTargetPos, 0.065);
        this.controls.target.lerp(this.controlsTargetPos, 0.065);
        if (
          this.camera.position.distanceTo(this.camTargetPos) < 0.25 &&
          this.controls.target.distanceTo(this.controlsTargetPos) < 0.25
        ) {
          this.camLerping = false;
        }
      }

      this.controls.update();

      if (this.gatewayInfo) {
        const pulsoGw = 0.5 + 0.5 * Math.sin(elapsed * 4.0);
        this.gatewayInfo.luz.intensity = 3.5 + 2.5 * pulsoGw;
      }

      if (this.heatmap) {
        this.heatmap.actualizar(this.store.nodos(), this.store.capa(), elapsed);
      }

      if (this.redNodos) {
        this.redNodos.actualizar(elapsed);
      }

      this.renderer.render(this.scene, this.camera);
    };
    render();
  }
}
