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
import { VitiStore } from '../core/store';
import { HeatmapOverlay } from './heatmap';
import { RedNodos3D } from './nodes';
import { crearContornoParcela, crearGateway, crearTerreno, crearViñedo } from './terrain';
import { PARCELAS_LAYOUT, ParcelaLayout } from '../core/layout';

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

  private heatmap!: HeatmapOverlay;
  private redNodos!: RedNodos3D;
  private gatewayInfo!: ReturnType<typeof crearGateway>;
  private parcelasPickMeshes: { mesh: THREE.Mesh; layout: ParcelaLayout; centro: THREE.Vector3 }[] = [];

  private animFrameId: number | null = null;
  private clock = new THREE.Clock();

  // Raycaster & Interacción táctica
  private raycaster = new THREE.Raycaster();
  private mouse = new THREE.Vector2();
  private isPointerDown = false;
  private pointerDownPos = { x: 0, y: 0 };

  // Suavizado cinemático de cámara (Lerp)
  private camLerping = false;
  private camTargetPos = new THREE.Vector3(0, 115, 175);
  private controlsTargetPos = new THREE.Vector3(0, 5, 0);

  constructor() {
    // Sincronizar reactivamente con el store
    effect(() => {
      const nodos = this.store.nodos();
      if (this.redNodos && nodos.length > 0) {
        this.redNodos.sincronizar(nodos, this.gatewayInfo.alturaEnlace);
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
        const parcela = this.store.parcelas().find(p => p.id === pId);
        if (parcela) {
          const item = this.parcelasPickMeshes.find(m =>
            parcela.nombre.toLowerCase().includes(m.layout.clave.toLowerCase())
          );
          if (item) this.enfocarPunto(item.centro, 75);
        }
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
        this.camTargetPos.set(0, 115, 175);
        this.controlsTargetPos.set(0, 5, 0);
        this.camLerping = true;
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
    // Inicializar Three.js fuera de Angular Zone para evitar disparar ciclos de detección innecesarios
    this.ngZone.runOutsideAngular(() => {
      this.initThree();
      this.construirEscena();
      this.bindEventos();
      this.iniciarLoop();
    });
  }

  ngOnDestroy(): void {
    if (this.animFrameId !== null) {
      cancelAnimationFrame(this.animFrameId);
    }
    window.removeEventListener('resize', this.onWindowResize);
    this.controls?.dispose();
    this.renderer?.dispose();
  }

  private initThree(): void {
    const width = this.containerRef.nativeElement.clientWidth || window.innerWidth;
    const height = this.containerRef.nativeElement.clientHeight || window.innerHeight;

    // 1. Escena & Niebla atmosférica del Valle Central de Tarija
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x0f1419);
    this.scene.fog = new THREE.FogExp2(0x0f1419, 0.0026);

    // 2. Cámara táctica
    this.camera = new THREE.PerspectiveCamera(46, width / height, 0.5, 950);
    this.camera.position.set(0, 115, 175);

    // 3. Renderer con ACESFilmic ToneMapping y PCFShadowMap (según Context7)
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
    this.renderer.toneMappingExposure = 1.08;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;

    // 4. OrbitControls cinemáticos suaves
    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.055;
    this.controls.maxPolarAngle = Math.PI / 2 - 0.03; // Evitar pasar por debajo del suelo
    this.controls.minDistance = 14;
    this.controls.maxDistance = 420;
    this.controls.target.set(0, 5, 0);
    this.controls.autoRotate = !this.auth.isAuthenticated();
    this.controls.autoRotateSpeed = 0.55;
  }

  private construirEscena(): void {
    // 1. Iluminación hemisférica y solar direccional
    const hemiLight = new THREE.HemisphereLight(0xd6e8fa, 0x1a241e, 0.95);
    hemiLight.position.set(0, 150, 0);
    this.scene.add(hemiLight);

    const sunLight = new THREE.DirectionalLight(0xfff5e6, 2.4);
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

    const fillLight = new THREE.DirectionalLight(0x00f0b5, 0.28);
    fillLight.position.set(-120, 80, -100);
    this.scene.add(fillLight);

    // 2. Terreno del Valle de Tarija
    const terreno = crearTerreno();
    this.scene.add(terreno);

    // 3. Viñedo: espalderas, postes y alambre (evitando nodos de campo)
    const nodos = this.store.nodos();
    const evitarPuntos = nodos.map(n => ({ x: n.posicionX3D, z: n.posicionZ3D }));
    const viñedo = crearViñedo(evitarPuntos);
    this.scene.add(viñedo);

    // 4. Contornos perimetrales de las parcelas vitivinícolas
    for (const layout of PARCELAS_LAYOUT) {
      const { linea, pick, centro } = crearContornoParcela(layout);
      this.scene.add(linea);
      this.scene.add(pick);
      this.parcelasPickMeshes.push({ mesh: pick, layout, centro });
    }

    // 5. Gateway GW-01 central con torre táctica
    this.gatewayInfo = crearGateway();
    this.scene.add(this.gatewayInfo.grupo);

    // 6. Malla de Calor Volumétrica IDW
    this.heatmap = new HeatmapOverlay();
    this.scene.add(this.heatmap.mesh);

    // 7. Red de Nodos ESP32 y topología en cascada ESP-NOW
    this.redNodos = new RedNodos3D();
    this.scene.add(this.redNodos.grupo);
    if (nodos.length > 0) {
      this.redNodos.sincronizar(nodos, this.gatewayInfo.alturaEnlace);
    }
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
      // Solo consideramos clic si no fue arrastre de cámara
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

    // 1. Probar clics en nodos de campo
    const pickNodos = this.redNodos.objetosClick;
    const nodoIntersects = this.raycaster.intersectObjects(pickNodos, false);
    if (nodoIntersects.length > 0) {
      const nodoId = nodoIntersects[0].object.userData['nodoId'] as number;
      if (nodoId) {
        this.ngZone.run(() => {
          this.store.seleccionarNodo(nodoId);
        });
        return;
      }
    }

    // 2. Probar clics en parcelas
    const pickParcelas = this.parcelasPickMeshes.map(p => p.mesh);
    const parcelaIntersects = this.raycaster.intersectObjects(pickParcelas, false);
    if (parcelaIntersects.length > 0) {
      const hitMesh = parcelaIntersects[0].object;
      const encontrado = this.parcelasPickMeshes.find(p => p.mesh === hitMesh);
      if (encontrado) {
        const par = this.store.parcelas().find(p =>
          p.nombre.toLowerCase().includes(encontrado.layout.clave.toLowerCase())
        );
        if (par) {
          this.ngZone.run(() => {
            this.store.seleccionarParcela(par.id);
          });
          return;
        }
      }
    }

    // Clic en el suelo libre -> cerrar selección si no fue intencional
  }

  private enfocarPunto(punto: THREE.Vector3, distanciaCamara: number): void {
    this.controlsTargetPos.copy(punto);
    // Posición elevada y en ángulo suroeste para vista táctica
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

      // 1. Animar cámara suavemente si está en transición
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

      // 2. Actualizar baliza Gateway
      if (this.gatewayInfo) {
        const pulsoGw = 0.5 + 0.5 * Math.sin(elapsed * 4.0);
        this.gatewayInfo.luz.intensity = 3.5 + 2.5 * pulsoGw;
      }

      // 3. Actualizar Malla de Calor IDW
      if (this.heatmap) {
        this.heatmap.actualizar(this.store.nodos(), this.store.capa(), elapsed);
      }

      // 4. Actualizar Red de Nodos (pulsos, LEDs y ondas)
      if (this.redNodos) {
        this.redNodos.actualizar(elapsed);
      }

      this.renderer.render(this.scene, this.camera);
    };

    render();
  }
}
