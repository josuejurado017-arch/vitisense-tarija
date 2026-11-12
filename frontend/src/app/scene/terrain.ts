import * as THREE from 'three';
import { PARCELAS_LAYOUT, ParcelaLayout } from '../core/layout';

/** Relieve: valle suave (viñedo) rodeado por serranías (Sama / cerros de Tolomosa). */
export function alturaTerreno(x: number, z: number): number {
  const ondulacion =
    Math.sin(x * 0.025) * 1.4 +
    Math.cos(z * 0.03) * 1.1 +
    Math.sin((x + z) * 0.012) * 1.8 +
    Math.sin(x * 0.11 + z * 0.07) * 0.25;
  const r = Math.hypot(x, z);
  const a = Math.atan2(z, x);
  const borde = THREE.MathUtils.smoothstep(r, 140, 300);
  const sierra =
    42 + 22 * Math.sin(a * 3 + 1.3) + 11 * Math.sin(a * 7 + 0.4) + 6 * Math.sin(a * 13 + 2.1) +
    4 * Math.sin(x * 0.05) * Math.cos(z * 0.045);
  return ondulacion + borde * sierra;
}

/** Terreno principal con colores por vértice (suelo de viñedo → ladera → cumbre). */
export function crearTerreno(): THREE.Group {
  const grupo = new THREE.Group();
  const size = 760, seg = 230;
  const geo = new THREE.PlaneGeometry(size, size, seg, seg);
  geo.rotateX(-Math.PI / 2);

  const pos = geo.attributes['position'] as THREE.BufferAttribute;
  const colores = new Float32Array(pos.count * 3);
  const suelo = new THREE.Color(0x2f271c);
  const pasto = new THREE.Color(0x26301f);
  const ladera = new THREE.Color(0x2a2a2a);
  const cumbre = new THREE.Color(0x4a4640);
  const c = new THREE.Color();

  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i), z = pos.getZ(i);
    const y = alturaTerreno(x, z);
    pos.setY(i, y);
    const r = Math.hypot(x, z);
    const tVal = THREE.MathUtils.smoothstep(r, 105, 170);
    c.copy(suelo).lerp(pasto, tVal);
    c.lerp(ladera, THREE.MathUtils.smoothstep(y, 6, 30));
    c.lerp(cumbre, THREE.MathUtils.smoothstep(y, 45, 75));
    const ruido = (Math.sin(x * 0.9) * Math.cos(z * 1.1)) * 0.025;
    colores.set([c.r + ruido, c.g + ruido, c.b + ruido], i * 3);
  }
  geo.setAttribute('color', new THREE.BufferAttribute(colores, 3));
  geo.computeVertexNormals();

  const terreno = new THREE.Mesh(geo, new THREE.MeshStandardMaterial({
    vertexColors: true, roughness: 0.96, metalness: 0.0,
  }));
  terreno.receiveShadow = true;
  terreno.name = 'terreno';
  grupo.add(terreno);

  // Malla táctica de contorno (wireframe tenue) sobre todo el relieve.
  const geoMalla = new THREE.PlaneGeometry(size, size, 76, 76);
  geoMalla.rotateX(-Math.PI / 2);
  const pm = geoMalla.attributes['position'] as THREE.BufferAttribute;
  for (let i = 0; i < pm.count; i++) pm.setY(i, alturaTerreno(pm.getX(i), pm.getZ(i)) + 0.08);
  const malla = new THREE.LineSegments(
    new THREE.WireframeGeometry(geoMalla),
    new THREE.LineBasicMaterial({ color: 0x00f0b5, transparent: true, opacity: 0.045, depthWrite: false }),
  );
  grupo.add(malla);
  return grupo;
}

/** Espalderas de vid: postes, alambre, canopia y racimos con InstancedMesh (≈4 draw calls por parcela). */
export function crearViñedo(evitar: { x: number; z: number }[]): THREE.Group {
  const grupo = new THREE.Group();
  const SEP_HILERA = 4.6, SEP_POSTE = 10;

  const geoPoste = new THREE.CylinderGeometry(0.09, 0.11, 2.4, 5);
  geoPoste.translate(0, 1.2, 0);
  const geoCanopia = new THREE.BoxGeometry(1, 1, 1);
  const geoRacimo = new THREE.IcosahedronGeometry(0.28, 0);
  const matPoste = new THREE.MeshStandardMaterial({ color: 0x6b5a45, roughness: 0.9 });
  const matCanopia = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.85 });
  const matAlambre = new THREE.LineBasicMaterial({ color: 0x8da4b4, transparent: true, opacity: 0.35 });

  const libre = (x: number, z: number) =>
    Math.hypot(x, z) > 11 && evitar.every(p => Math.hypot(p.x - x, p.z - z) > 2.6);

  for (const parcela of PARCELAS_LAYOUT) {
    const postes: THREE.Matrix4[] = [];
    const canopias: { m: THREE.Matrix4; c: THREE.Color }[] = [];
    const racimos: THREE.Matrix4[] = [];
    const alambre: number[] = [];
    const m = new THREE.Matrix4();
    const q = new THREE.Quaternion();

    for (let z = parcela.zMin + 2.5; z <= parcela.zMax - 2; z += SEP_HILERA) {
      const xs: number[] = [];
      for (let x = parcela.xMin + 3; x <= parcela.xMax - 3; x += SEP_POSTE) xs.push(x);
      for (let i = 0; i < xs.length; i++) {
        const x = xs[i];
        const y = alturaTerreno(x, z);
        if (libre(x, z)) postes.push(new THREE.Matrix4().makeTranslation(x, y, z));
        if (i === xs.length - 1) continue;
        const x2 = xs[i + 1], xm = (x + x2) / 2, ym = alturaTerreno(xm, z);
        if (!libre(xm, z) || !libre(x, z) || !libre(x2, z)) continue;
        const y2 = alturaTerreno(x2, z);
        alambre.push(x, y + 1.9, z, x2, y2 + 1.9, z);
        const alto = 1.25 + Math.sin(x * 0.7 + z) * 0.18;
        const inclin = Math.atan2(y2 - y, x2 - x);
        q.setFromEuler(new THREE.Euler(0, 0, inclin));
        m.compose(new THREE.Vector3(xm, ym + 1.55, z), q, new THREE.Vector3(SEP_POSTE - 0.6, alto, 0.95));
        const tono = new THREE.Color().setHSL(0.27 + Math.sin(x * 0.3 + z * 0.2) * 0.03, 0.42, 0.2 + Math.cos(x * 0.21) * 0.03);
        canopias.push({ m: m.clone(), c: tono });
        for (let k = 0; k < 3; k++) {
          const rx = xm - 3.6 + k * 3.6 + Math.sin(z + k) * 0.6;
          racimos.push(new THREE.Matrix4().makeTranslation(rx, alturaTerreno(rx, z) + 0.95, z + (k % 2 ? 0.52 : -0.52)));
        }
      }
    }

    grupo.add(instanciar(geoPoste, matPoste, postes));
    const imCanopia = instanciar(geoCanopia, matCanopia, canopias.map(c => c.m));
    canopias.forEach((c, i) => imCanopia.setColorAt(i, c.c));
    if (imCanopia.instanceColor) imCanopia.instanceColor.needsUpdate = true;
    grupo.add(imCanopia);
    grupo.add(instanciar(geoRacimo, new THREE.MeshStandardMaterial({ color: parcela.colorUva, roughness: 0.5 }), racimos));
    const geoAl = new THREE.BufferGeometry();
    geoAl.setAttribute('position', new THREE.Float32BufferAttribute(alambre, 3));
    grupo.add(new THREE.LineSegments(geoAl, matAlambre));
  }
  return grupo;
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

/** Contorno punteado de parcela adaptado al relieve + plano invisible para picking. */
export function crearContornoParcela(p: ParcelaLayout): { linea: THREE.Line; pick: THREE.Mesh; centro: THREE.Vector3 } {
  const pts: THREE.Vector3[] = [];
  const esquinas: [number, number][] = [[p.xMin, p.zMin], [p.xMax, p.zMin], [p.xMax, p.zMax], [p.xMin, p.zMax], [p.xMin, p.zMin]];
  for (let i = 0; i < 4; i++) {
    const [ax, az] = esquinas[i], [bx, bz] = esquinas[i + 1];
    const pasos = Math.ceil(Math.hypot(bx - ax, bz - az) / 3);
    for (let s = 0; s < pasos; s++) {
      const x = ax + (bx - ax) * (s / pasos), z = az + (bz - az) * (s / pasos);
      pts.push(new THREE.Vector3(x, alturaTerreno(x, z) + 0.45, z));
    }
  }
  pts.push(pts[0].clone());
  const linea = new THREE.Line(
    new THREE.BufferGeometry().setFromPoints(pts),
    new THREE.LineDashedMaterial({ color: 0xffb84d, dashSize: 2.2, gapSize: 1.4, transparent: true, opacity: 0.55 }),
  );
  linea.computeLineDistances();

  const w = p.xMax - p.xMin, d = p.zMax - p.zMin;
  const cx = (p.xMin + p.xMax) / 2, cz = (p.zMin + p.zMax) / 2;
  const geo = new THREE.PlaneGeometry(w, d, 24, 12);
  geo.rotateX(-Math.PI / 2);
  const pa = geo.attributes['position'] as THREE.BufferAttribute;
  for (let i = 0; i < pa.count; i++) pa.setY(i, alturaTerreno(pa.getX(i) + cx, pa.getZ(i) + cz) + 2.2);
  geo.translate(cx, 0, cz);
  const pick = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({
    color: 0xffb84d, transparent: true, opacity: 0, depthWrite: false, side: THREE.DoubleSide,
  }));
  return { linea, pick, centro: new THREE.Vector3(cx, alturaTerreno(cx, cz), cz) };
}

/** Torre del Gateway GW-01: gabinete, celosía, antenas sectoriales y baliza. */
export function crearGateway(): { grupo: THREE.Group; baliza: THREE.Mesh; luz: THREE.PointLight; alturaEnlace: number } {
  const grupo = new THREE.Group();
  const y0 = alturaTerreno(0, 0);
  grupo.position.set(0, y0, 0);

  const metal = new THREE.MeshStandardMaterial({ color: 0x9aa7b0, metalness: 0.7, roughness: 0.35 });
  const gabinete = new THREE.Mesh(new THREE.BoxGeometry(2.6, 1.8, 1.8), new THREE.MeshStandardMaterial({ color: 0x1b2730, metalness: 0.4, roughness: 0.5 }));
  gabinete.position.set(2.4, 0.9, 0);
  gabinete.castShadow = true;
  grupo.add(gabinete);
  const franja = new THREE.Mesh(new THREE.BoxGeometry(2.62, 0.12, 1.82), new THREE.MeshBasicMaterial({ color: 0x00f0b5 }));
  franja.position.set(2.4, 1.5, 0);
  grupo.add(franja);

  const panel = new THREE.Mesh(new THREE.BoxGeometry(3.2, 0.08, 2), new THREE.MeshStandardMaterial({ color: 0x14243a, metalness: 0.8, roughness: 0.25 }));
  panel.position.set(-2.6, 1.6, 0);
  panel.rotation.z = 0.5;
  panel.castShadow = true;
  grupo.add(panel);

  const ALTO = 14;
  const celosia = new THREE.CylinderGeometry(0.45, 1.7, ALTO, 4, 7, true);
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
  const mastil = new THREE.Mesh(new THREE.CylinderGeometry(0.05, 0.05, 3.2, 6), metal);
  mastil.position.y = ALTO + 1.6;
  grupo.add(mastil);

  const baliza = new THREE.Mesh(new THREE.SphereGeometry(0.32, 16, 12), new THREE.MeshBasicMaterial({ color: 0x00f0b5 }));
  baliza.position.y = ALTO + 3.3;
  grupo.add(baliza);
  const luz = new THREE.PointLight(0x00f0b5, 6, 40, 1.6);
  luz.position.y = ALTO + 3.3;
  grupo.add(luz);

  return { grupo, baliza, luz, alturaEnlace: y0 + ALTO };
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
