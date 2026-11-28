import * as THREE from 'three';
import {
  Point2D,
  centroidePoligono,
  colorUvaPorVariedad,
  distanceToPolygonEdge,
  indiceCuartelEnPunto,
  obtenerBBox,
  pointInPolygon
} from '../core/layout';
import { Parcela, PerfilTopografico } from '../core/models';

/**
 * Relieve topografico diferenciado por perfil de finca en Tarija:
 * - PoligonoQuebrada (Santa Ana): ladera suave hacia quebrada perimetral al sur.
 * - ValleEnL (La Cabana): valle aluvial en L bordeando cauce de rio al noreste.
 * - TerrazaRio (El Monte): terrazas escalonadas hacia acequia de Tolomosa al sur.
 */
export function alturaTerreno(x: number, z: number, perfil: PerfilTopografico = 'PoligonoQuebrada'): number {
  const ondulacion =
    Math.sin(x * 0.024) * 1.1 +
    Math.cos(z * 0.028) * 0.9 +
    Math.sin((x + z) * 0.012) * 1.4 +
    Math.sin(x * 0.11 + z * 0.07) * 0.2;

  let relievePerfil = 0;
  if (perfil === 'PoligonoQuebrada') {
    // Punto alto al norte (-z) descendiendo hacia la quebrada sur (+z)
    const pendiente = -z * 0.045;
    const quebradaSur = THREE.MathUtils.smoothstep(z, 76, 104) * -5.2;
    relievePerfil = pendiente + quebradaSur;
  } else if (perfil === 'ValleEnL') {
    // Cabecera alta al noroeste, descendiendo hacia el rio en el cuadrante noreste (x > 2, z < -4)
    const pendiente = (-x * 0.025) + (-z * 0.022);
    const rioMaskX = THREE.MathUtils.smoothstep(x, -2, 32);
    const rioMaskZ = 1 - THREE.MathUtils.smoothstep(z, -24, 4);
    const cauceRio = rioMaskX * rioMaskZ * -4.6;
    relievePerfil = pendiente + cauceRio;
  } else {
    // TerrazaRio: 3 bancales escalonados suaves descendiendo de norte a sur + acequia sur
    const escalon1 = (1 - THREE.MathUtils.smoothstep(z, -30, -16)) * 4.4;
    const escalon2 = (1 - THREE.MathUtils.smoothstep(z, 12, 26)) * 3.4;
    const acequia = THREE.MathUtils.smoothstep(z, 60, 78) * -2.8;
    relievePerfil = escalon1 + escalon2 + acequia;
  }

  const r = Math.hypot(x, z);
  const a = Math.atan2(z, x);
  const borde = THREE.MathUtils.smoothstep(r, 145, 310);
  const sierra =
    40 + 20 * Math.sin(a * 3 + 1.3) + 10 * Math.sin(a * 7 + 0.4) + 5 * Math.sin(a * 13 + 2.1) +
    3.5 * Math.sin(x * 0.05) * Math.cos(z * 0.045);

  return ondulacion + relievePerfil + borde * sierra;
}

/** Terreno principal coloreado segun poligono irregular de la finca + cauce + serranias. */
export function crearTerreno(poly: Point2D[], perfil: PerfilTopografico): THREE.Group {
  const grupo = new THREE.Group();
  const size = 760, seg = 220;
  const geo = new THREE.PlaneGeometry(size, size, seg, seg);
  geo.rotateX(-Math.PI / 2);

  const pos = geo.attributes['position'] as THREE.BufferAttribute;
  const colores = new Float32Array(pos.count * 3);
  const sueloVinedo = new THREE.Color(0x31281d);
  const caminoBorde = new THREE.Color(0x4b3f30);
  const pasto = new THREE.Color(0x232d1e);
  const cauce = new THREE.Color(0x1b2730);
  const ladera = new THREE.Color(0x282b2e);
  const cumbre = new THREE.Color(0x474540);
  const c = new THREE.Color();

  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i), z = pos.getZ(i);
    const y = alturaTerreno(x, z, perfil);
    pos.setY(i, y);

    const inside = pointInPolygon(x, z, poly);
    if (inside) {
      c.copy(sueloVinedo);
    } else {
      const distEdge = distanceToPolygonEdge(x, z, poly);
      if (distEdge < 7.5) {
        c.copy(caminoBorde).lerp(pasto, THREE.MathUtils.smoothstep(distEdge, 3.5, 7.5));
      } else {
        c.copy(pasto);
      }
      if (y < -2.2) {
        c.lerp(cauce, THREE.MathUtils.smoothstep(-y, 2.2, 4.5));
      }
    }

    c.lerp(ladera, THREE.MathUtils.smoothstep(y, 9, 32));
    c.lerp(cumbre, THREE.MathUtils.smoothstep(y, 44, 72));
    const ruido = (Math.sin(x * 0.85) * Math.cos(z * 1.05)) * 0.022;
    colores.set([
      THREE.MathUtils.clamp(c.r + ruido, 0, 1),
      THREE.MathUtils.clamp(c.g + ruido, 0, 1),
      THREE.MathUtils.clamp(c.b + ruido, 0, 1)
    ], i * 3);
  }

  geo.setAttribute('color', new THREE.BufferAttribute(colores, 3));
  geo.computeVertexNormals();

  const terreno = new THREE.Mesh(geo, new THREE.MeshStandardMaterial({
    vertexColors: true, roughness: 0.96, metalness: 0.0,
  }));
  terreno.receiveShadow = true;
  terreno.name = 'terreno';
  grupo.add(terreno);

  // Malla tactica tenue sobre el relieve
  const geoMalla = new THREE.PlaneGeometry(size, size, 72, 72);
  geoMalla.rotateX(-Math.PI / 2);
  const pm = geoMalla.attributes['position'] as THREE.BufferAttribute;
  for (let i = 0; i < pm.count; i++) {
    pm.setY(i, alturaTerreno(pm.getX(i), pm.getZ(i), perfil) + 0.08);
  }
  const malla = new THREE.LineSegments(
    new THREE.WireframeGeometry(geoMalla),
    new THREE.LineBasicMaterial({ color: 0x10b981, transparent: true, opacity: 0.04, depthWrite: false }),
  );
  grupo.add(malla);
  return grupo;
}

export interface ResultadoVinedo3D {
  grupo: THREE.Group;
  totalPostes: number;
  totalCanopias: number;
}

/**
 * Espalderas de vid recortadas estrictamente con pointInPolygon sobre los vertices irregulares
 * de la finca activa (InstancedMesh para postes metalicos, canopias y racimos).
 */
export function crearVinedoPoligonal(
  poly: Point2D[],
  parcelas: Parcela[],
  perfil: PerfilTopografico,
  evitar: { x: number; z: number }[]
): ResultadoVinedo3D {
  const grupo = new THREE.Group();
  const SEP_HILERA = 4.6;
  const SEP_POSTE = 9.0;
  const MARGEN_BORDE = 2.8;

  const bbox = obtenerBBox(poly);
  const geoPoste = new THREE.CylinderGeometry(0.085, 0.10, 2.35, 5);
  geoPoste.translate(0, 1.175, 0);
  const geoCanopia = new THREE.BoxGeometry(1, 1, 1);
  const geoRacimo = new THREE.IcosahedronGeometry(0.26, 0);

  const matPoste = new THREE.MeshStandardMaterial({ color: 0x7b8794, metalness: 0.65, roughness: 0.4 });
  const matCanopia = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.85 });
  const matAlambre = new THREE.LineBasicMaterial({ color: 0x93a4b3, transparent: true, opacity: 0.34 });

  const libre = (x: number, z: number) =>
    pointInPolygon(x, z, poly) &&
    distanceToPolygonEdge(x, z, poly) >= MARGEN_BORDE &&
    evitar.every(p => Math.hypot(p.x - x, p.z - z) > 2.9);

  const numParcelas = Math.max(1, parcelas.length);
  const postesAll: THREE.Matrix4[] = [];
  const canopiasAll: { m: THREE.Matrix4; c: THREE.Color }[] = [];
  const racimosPorParcela: THREE.Matrix4[][] = Array.from({ length: numParcelas }, () => []);
  const alambre: number[] = [];

  const m = new THREE.Matrix4();
  const q = new THREE.Quaternion();

  for (let z = bbox.zMin + 2; z <= bbox.zMax - 2; z += SEP_HILERA) {
    // Recorrer a lo largo de la hilera generando segmentos contiguos recortados al poligono
    let prevValid: { x: number; y: number } | null = null;
    for (let x = bbox.xMin + 2; x <= bbox.xMax - 2; x += SEP_POSTE) {
      if (!libre(x, z)) {
        prevValid = null;
        continue;
      }
      const y = alturaTerreno(x, z, perfil);
      postesAll.push(new THREE.Matrix4().makeTranslation(x, y, z));

      if (prevValid) {
        const xm = (prevValid.x + x) / 2;
        if (libre(xm, z)) {
          const ym = alturaTerreno(xm, z, perfil);
          alambre.push(prevValid.x, prevValid.y + 1.85, z, x, y + 1.85, z);

          const alto = 1.24 + Math.sin(x * 0.65 + z) * 0.16;
          const inclin = Math.atan2(y - prevValid.y, x - prevValid.x);
          q.setFromEuler(new THREE.Euler(0, 0, inclin));
          m.compose(
            new THREE.Vector3(xm, ym + 1.52, z),
            q,
            new THREE.Vector3(SEP_POSTE - 0.55, alto, 0.92)
          );

          const pIdx = indiceCuartelEnPunto(xm, z, poly, parcelas, perfil);
          const hueBase = pIdx % 2 === 0 ? 0.275 : 0.255;
          const tono = new THREE.Color().setHSL(
            hueBase + Math.sin(x * 0.25 + z * 0.2) * 0.025,
            0.40,
            0.19 + Math.cos(x * 0.19 + pIdx) * 0.028
          );
          canopiasAll.push({ m: m.clone(), c: tono });

          for (let k = 0; k < 3; k++) {
            const rx = xm - 3.0 + k * 3.0 + Math.sin(z + k) * 0.45;
            racimosPorParcela[pIdx].push(
              new THREE.Matrix4().makeTranslation(rx, alturaTerreno(rx, z, perfil) + 0.95, z + (k % 2 ? 0.50 : -0.50))
            );
          }
        }
      }
      prevValid = { x, y };
    }
  }

  if (postesAll.length > 0) {
    grupo.add(instanciar(geoPoste, matPoste, postesAll));
  }
  if (canopiasAll.length > 0) {
    const imCanopia = instanciar(geoCanopia, matCanopia, canopiasAll.map(c => c.m));
    canopiasAll.forEach((c, i) => imCanopia.setColorAt(i, c.c));
    if (imCanopia.instanceColor) imCanopia.instanceColor.needsUpdate = true;
    grupo.add(imCanopia);
  }
  for (let pIdx = 0; pIdx < numParcelas; pIdx++) {
    const lista = racimosPorParcela[pIdx];
    if (lista.length === 0) continue;
    const color = colorUvaPorVariedad(parcelas[pIdx]?.variedadUva ?? 'Syrah');
    grupo.add(instanciar(geoRacimo, new THREE.MeshStandardMaterial({ color, roughness: 0.55 }), lista));
  }
  if (alambre.length > 0) {
    const geoAl = new THREE.BufferGeometry();
    geoAl.setAttribute('position', new THREE.Float32BufferAttribute(alambre, 3));
    grupo.add(new THREE.LineSegments(geoAl, matAlambre));
  }

  return { grupo, totalPostes: postesAll.length, totalCanopias: canopiasAll.length };
}

function instanciar(geo: THREE.BufferGeometry, mat: THREE.Material, matrices: THREE.Matrix4[]): THREE.InstancedMesh {
  const im = new THREE.InstancedMesh(geo, mat, Math.max(1, matrices.length));
  matrices.forEach((mm, i) => im.setMatrixAt(i, mm));
  im.count = matrices.length;
  im.castShadow = true;
  im.receiveShadow = true;
  im.instanceMatrix.needsUpdate = true;
  im.computeBoundingSphere();
  return im;
}

export interface PickParcela3D {
  mesh: THREE.Mesh;
  parcela: Parcela;
  centro: THREE.Vector3;
}

/**
 * Contexto vitivinicola realista alrededor del poligono:
 * - Borde poligonal tecnico
 * - Camino perimetral de tierra compactada
 * - Cauce de quebrada / rio / acequia de riego en el borde bajo
 * - Caseta de bombeo y filtrado con tanque reservorio
 * - Zonas de picking de cuarteles
 */
export function crearContextoFinca(
  poly: Point2D[],
  parcelas: Parcela[],
  perfil: PerfilTopografico
): { grupo: THREE.Group; picks: PickParcela3D[] } {
  const grupo = new THREE.Group();
  const picks: PickParcela3D[] = [];
  const [cxPoly, czPoly] = centroidePoligono(poly);

  // 1. Contorno perimetral poligonal exacto siguiendo el relieve
  const ptsContorno: THREE.Vector3[] = [];
  for (let i = 0; i < poly.length; i++) {
    const [ax, az] = poly[i];
    const [bx, bz] = poly[(i + 1) % poly.length];
    const pasos = Math.max(4, Math.ceil(Math.hypot(bx - ax, bz - az) / 3.5));
    for (let s = 0; s < pasos; s++) {
      const x = ax + (bx - ax) * (s / pasos);
      const z = az + (bz - az) * (s / pasos);
      ptsContorno.push(new THREE.Vector3(x, alturaTerreno(x, z, perfil) + 0.45, z));
    }
  }
  if (ptsContorno.length > 0) ptsContorno.push(ptsContorno[0].clone());
  const lineaPerimetro = new THREE.Line(
    new THREE.BufferGeometry().setFromPoints(ptsContorno),
    new THREE.LineDashedMaterial({ color: 0x10b981, dashSize: 2.6, gapSize: 1.4, transparent: true, opacity: 0.72 })
  );
  lineaPerimetro.computeLineDistances();
  grupo.add(lineaPerimetro);

  // 2. Camino perimetral de tierra alrededor del poligono (cinta exterior)
  const caminoPtsInner: THREE.Vector3[] = [];
  const caminoPtsOuter: THREE.Vector3[] = [];
  for (let i = 0; i < poly.length; i++) {
    const [ax, az] = poly[i];
    const [bx, bz] = poly[(i + 1) % poly.length];
    const pasos = Math.max(3, Math.ceil(Math.hypot(bx - ax, bz - az) / 8));
    for (let s = 0; s < pasos; s++) {
      const x = ax + (bx - ax) * (s / pasos);
      const z = az + (bz - az) * (s / pasos);
      const vx = x - cxPoly, vz = z - czPoly;
      const len = Math.hypot(vx, vz) || 1;
      const nx = vx / len, nz = vz / len;
      const ix = x + nx * 1.4, iz = z + nz * 1.4;
      const ox = x + nx * 6.2, oz = z + nz * 6.2;
      caminoPtsInner.push(new THREE.Vector3(ix, alturaTerreno(ix, iz, perfil) + 0.14, iz));
      caminoPtsOuter.push(new THREE.Vector3(ox, alturaTerreno(ox, oz, perfil) + 0.14, oz));
    }
  }
  if (caminoPtsInner.length >= 3) {
    const verts: number[] = [];
    const n = caminoPtsInner.length;
    for (let i = 0; i < n; i++) {
      const j = (i + 1) % n;
      const a = caminoPtsInner[i], b = caminoPtsOuter[i], c = caminoPtsInner[j], d = caminoPtsOuter[j];
      verts.push(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
      verts.push(b.x, b.y, b.z, d.x, d.y, d.z, c.x, c.y, c.z);
    }
    const geoCamino = new THREE.BufferGeometry();
    geoCamino.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
    geoCamino.computeVertexNormals();
    const caminoMesh = new THREE.Mesh(
      geoCamino,
      new THREE.MeshStandardMaterial({ color: 0x5c4f3d, roughness: 0.95, metalness: 0.0, side: THREE.DoubleSide })
    );
    caminoMesh.receiveShadow = true;
    grupo.add(caminoMesh);
  }

  // 3. Cauce de quebrada / rio / acequia de riego segun perfil topografico
  let rutaAgua: Point2D[];
  let anchoAgua = 8.5;
  let posCaseta: Point2D;

  if (perfil === 'ValleEnL') {
    // Rio bordeando el recodo noreste de la L (Valle de la Concepcion)
    rutaAgua = [[8, -108], [16, -68], [26, -34], [54, -22], [96, -18], [134, -10]];
    anchoAgua = 12.5;
    posCaseta = [6, -24];
  } else if (perfil === 'TerrazaRio') {
    // Acequia de riego al pie sur de la terraza escalonada (Tolomosa)
    rutaAgua = [[-118, 42], [-64, 70], [16, 80], [88, 56], [122, 24]];
    anchoAgua = 6.0;
    posCaseta = [-48, 66];
  } else {
    // Quebrada perimetral al sur de Finca Santa Ana
    rutaAgua = [[-124, 82], [-72, 92], [-18, 96], [42, 108], [108, 80], [132, 48]];
    anchoAgua = 10.5;
    posCaseta = [-68, 76];
  }

  grupo.add(crearCauceAgua(rutaAgua, anchoAgua, perfil));
  grupo.add(crearCasetaBombeo(posCaseta[0], posCaseta[1], perfil));

  // 4. Picking invisible de cada cuartel recortado por puntos dentro del poligono
  const bbox = obtenerBBox(poly);
  const w = bbox.xMax - bbox.xMin;
  const d = bbox.zMax - bbox.zMin;
  parcelas.forEach((parcela, idx) => {
    let sx = 0, sz = 0, cnt = 0;
    for (let z = bbox.zMin; z <= bbox.zMax; z += 10) {
      for (let x = bbox.xMin; x <= bbox.xMax; x += 10) {
        if (pointInPolygon(x, z, poly) && indiceCuartelEnPunto(x, z, poly, parcelas, perfil) === idx) {
          sx += x; sz += z; cnt++;
        }
      }
    }
    const px = cnt > 0 ? sx / cnt : cxPoly;
    const pz = cnt > 0 ? sz / cnt : czPoly;
    const geoPick = new THREE.PlaneGeometry(Math.max(24, w / 2.2), Math.max(24, d / Math.max(1.5, parcelas.length)));
    geoPick.rotateX(-Math.PI / 2);
    const pick = new THREE.Mesh(
      geoPick,
      new THREE.MeshBasicMaterial({ visible: false, side: THREE.DoubleSide })
    );
    pick.position.set(px, alturaTerreno(px, pz, perfil) + 2.4, pz);
    grupo.add(pick);
    picks.push({ mesh: pick, parcela, centro: new THREE.Vector3(px, alturaTerreno(px, pz, perfil), pz) });
  });

  return { grupo, picks };
}

function crearCauceAgua(ruta: Point2D[], ancho: number, perfil: PerfilTopografico): THREE.Group {
  const g = new THREE.Group();
  const curva = new THREE.CatmullRomCurve3(
    ruta.map(([x, z]) => new THREE.Vector3(x, alturaTerreno(x, z, perfil) + 0.35, z))
  );
  const muestras = curva.getPoints(42);
  const verts: number[] = [];

  for (let i = 0; i < muestras.length - 1; i++) {
    const p1 = muestras[i], p2 = muestras[i + 1];
    const dir = new THREE.Vector3().subVectors(p2, p1).normalize();
    const perp = new THREE.Vector3(-dir.z, 0, dir.x).multiplyScalar(ancho * 0.5);
    const a = p1.clone().add(perp), b = p1.clone().sub(perp);
    const c = p2.clone().add(perp), d = p2.clone().sub(perp);
    verts.push(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);
    verts.push(b.x, b.y, b.z, d.x, d.y, d.z, c.x, c.y, c.z);
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  geo.computeVertexNormals();
  const agua = new THREE.Mesh(
    geo,
    new THREE.MeshStandardMaterial({
      color: 0x1b526d,
      roughness: 0.22,
      metalness: 0.35,
      transparent: true,
      opacity: 0.88,
      side: THREE.DoubleSide
    })
  );
  g.add(agua);
  return g;
}

function crearCasetaBombeo(x: number, z: number, perfil: PerfilTopografico): THREE.Group {
  const g = new THREE.Group();
  const y = alturaTerreno(x, z, perfil);
  g.position.set(x, y, z);

  // Losa de hormigon
  const base = new THREE.Mesh(
    new THREE.BoxGeometry(11.5, 0.5, 8.0),
    new THREE.MeshStandardMaterial({ color: 0x3b444e, roughness: 0.9 })
  );
  base.position.y = 0.25;
  base.receiveShadow = true;
  g.add(base);

  // Caseta de filtrado y bombas
  const cuerpo = new THREE.Mesh(
    new THREE.BoxGeometry(5.2, 3.2, 4.2),
    new THREE.MeshStandardMaterial({ color: 0x2a343d, roughness: 0.78 })
  );
  cuerpo.position.set(-2.2, 2.0, 0);
  cuerpo.castShadow = true;
  g.add(cuerpo);

  const techo = new THREE.Mesh(
    new THREE.BoxGeometry(5.8, 0.22, 4.8),
    new THREE.MeshStandardMaterial({ color: 0x4b5866, metalness: 0.5, roughness: 0.45 })
  );
  techo.position.set(-2.2, 3.72, 0);
  techo.rotation.z = 0.09;
  techo.castShadow = true;
  g.add(techo);

  // Tanque reservorio de agua de riego + manifold
  const tanque = new THREE.Mesh(
    new THREE.CylinderGeometry(2.1, 2.1, 3.5, 16),
    new THREE.MeshStandardMaterial({ color: 0x1f3a4a, metalness: 0.35, roughness: 0.5 })
  );
  tanque.position.set(2.8, 2.15, 0);
  tanque.castShadow = true;
  g.add(tanque);

  const franja = new THREE.Mesh(
    new THREE.CylinderGeometry(2.14, 2.14, 0.25, 16),
    new THREE.MeshBasicMaterial({ color: 0x10b981 })
  );
  franja.position.set(2.8, 3.2, 0);
  g.add(franja);

  return g;
}

/** Torre solar del Gateway ubicada en el punto alto del terreno de la finca activa. */
export function crearGateway(
  x = 0,
  z = 0,
  perfil: PerfilTopografico = 'PoligonoQuebrada'
): { grupo: THREE.Group; baliza: THREE.Mesh; luz: THREE.PointLight; posEnlace: THREE.Vector3 } {
  const grupo = new THREE.Group();
  const y0 = alturaTerreno(x, z, perfil);
  grupo.position.set(x, y0, z);

  const metal = new THREE.MeshStandardMaterial({ color: 0x9aa7b0, metalness: 0.7, roughness: 0.35 });
  const zapata = new THREE.Mesh(
    new THREE.BoxGeometry(7.2, 0.45, 4.4),
    new THREE.MeshStandardMaterial({ color: 0x36404a, roughness: 0.9 })
  );
  zapata.position.y = 0.22;
  zapata.receiveShadow = true;
  grupo.add(zapata);

  const gabinete = new THREE.Mesh(
    new THREE.BoxGeometry(2.4, 1.7, 1.6),
    new THREE.MeshStandardMaterial({ color: 0x1b2730, metalness: 0.4, roughness: 0.5 })
  );
  gabinete.position.set(2.2, 1.15, 0);
  gabinete.castShadow = true;
  grupo.add(gabinete);

  const franja = new THREE.Mesh(new THREE.BoxGeometry(2.44, 0.12, 1.64), new THREE.MeshBasicMaterial({ color: 0x10b981 }));
  franja.position.set(2.2, 1.7, 0);
  grupo.add(franja);

  const panel = new THREE.Mesh(
    new THREE.BoxGeometry(3.2, 0.08, 2.0),
    new THREE.MeshStandardMaterial({ color: 0x14243a, metalness: 0.8, roughness: 0.25 })
  );
  panel.position.set(-2.3, 1.9, 0);
  panel.rotation.z = 0.48;
  panel.castShadow = true;
  grupo.add(panel);

  const ALTO = 14;
  const celosia = new THREE.CylinderGeometry(0.45, 1.65, ALTO, 4, 7, true);
  celosia.translate(0, ALTO / 2, 0);
  grupo.add(new THREE.LineSegments(new THREE.WireframeGeometry(celosia), new THREE.LineBasicMaterial({ color: 0xa8b8c4, transparent: true, opacity: 0.85 })));

  const nucleo = new THREE.Mesh(new THREE.CylinderGeometry(0.12, 0.2, ALTO, 6), metal);
  nucleo.position.y = ALTO / 2;
  nucleo.castShadow = true;
  grupo.add(nucleo);

  for (let k = 0; k < 3; k++) {
    const a = (k / 3) * Math.PI * 2;
    const sector = new THREE.Mesh(new THREE.BoxGeometry(0.3, 1.6, 0.5), new THREE.MeshStandardMaterial({ color: 0xe6f1f5, roughness: 0.4 }));
    sector.position.set(Math.cos(a) * 0.75, ALTO - 0.6, Math.sin(a) * 0.75);
    sector.rotation.y = -a;
    sector.castShadow = true;
    grupo.add(sector);
  }

  const mastil = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 3.0, 6), metal);
  mastil.position.y = ALTO + 1.5;
  grupo.add(mastil);

  const baliza = new THREE.Mesh(new THREE.SphereGeometry(0.32, 16, 12), new THREE.MeshBasicMaterial({ color: 0x10b981 }));
  baliza.position.y = ALTO + 3.1;
  grupo.add(baliza);

  const luz = new THREE.PointLight(0x10b981, 5.5, 42, 1.6);
  luz.position.y = ALTO + 3.1;
  grupo.add(luz);

  return { grupo, baliza, luz, posEnlace: new THREE.Vector3(x, y0 + ALTO, z) };
}

/** Textura radial para sprites de pulso / humo (generada en canvas, sin assets externos). */
export function texturaResplandor(): THREE.CanvasTexture {
  const c = document.createElement('canvas');
  c.width = c.height = 64;
  const g = c.getContext('2d')!;
  const grad = g.createRadialGradient(32, 32, 0, 32, 32, 32);
  grad.addColorStop(0, 'rgba(255,255,255,1)');
  grad.addColorStop(0.25, 'rgba(255,255,255,0.75)');
  grad.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = grad;
  g.fillRect(0, 0, 64, 64);
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}
