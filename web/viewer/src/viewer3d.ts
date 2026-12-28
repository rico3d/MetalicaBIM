import * as THREE from 'three';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import type {
  BeamDto,
  GridDto,
  ModelDto,
  ProfileDto,
  SnapKind,
  SnapPoint3D,
  SnapSettings,
  ViewerStateDto,
} from './types';

const X_COLOR = 0x5fb0ff;
const Y_COLOR = 0xffb454;
const COLUMN_COLOR = 0x7fa8d4;
const BEAM_COLOR = 0xe0b56a;

const SNAP_COLORS: Record<SnapKind, string> = {
  intersect: '#FFB454',
  midpoint: '#5ED3A3',
  nearest: '#5FB0FF',
  free: '#C9D6E3',
};

const DEFAULT_SNAP_SETTINGS: SnapSettings = {
  intersect: true,
  midpoint: true,
  nearest: false,
  free: false,
};

const DEFAULT_AZIMUTH_DEG = -58;
const DEFAULT_ELEVATION_DEG = 32;
const LINE_EXTENSION_MM = 500;
const X_BUBBLE_OFFSET_MM = 500;
const Y_BUBBLE_OFFSET_MM = 1500;
const LINE_THICKNESS_MM = 60;
const FIT_BOUNDS_PADDING_MM = 2200;
const MIN_VIEW_WIDTH = 600;
const MAX_VIEW_WIDTH = 5_000_000;
const SNAP_THRESHOLD_PX = 16;

interface SceneBounds {
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
  minZ: number;
  maxZ: number;
}

interface BubbleEntry {
  el: HTMLDivElement;
  point: THREE.Vector3;
}

interface TriadRefs {
  svg: SVGSVGElement;
  lines: Record<'x' | 'y' | 'z', SVGLineElement>;
  texts: Record<'x' | 'y' | 'z', SVGTextElement>;
}

interface Vec3 {
  x: number;
  y: number;
  z: number;
}

interface ScreenPoint {
  x: number;
  y: number;
}

interface SnapLine3D {
  a: Vec3;
  b: Vec3;
  label: string;
}

interface SnapResult3D {
  snap: SnapPoint3D;
  screen: ScreenPoint;
}

type DragMode = 'orbit' | 'pan' | null;

function cross3(a: Vec3, b: Vec3): Vec3 {
  return {
    x: a.y * b.z - a.z * b.y,
    y: a.z * b.x - a.x * b.z,
    z: a.x * b.y - a.y * b.x,
  };
}

function normalize3(v: Vec3): Vec3 {
  const length = Math.hypot(v.x, v.y, v.z);
  if (length < 1e-12) {
    return { x: 0, y: 0, z: 0 };
  }
  return { x: v.x / length, y: v.y / length, z: v.z / length };
}

interface BeamBasis {
  ax: Vec3;
  ay: Vec3;
  az: Vec3;
  length: number;
}

function getBeamBasis(beam: BeamDto): BeamBasis {
  const dx = beam.ex - beam.sx;
  const dy = beam.ey - beam.sy;
  const dz = beam.ez - beam.sz;
  const length = Math.hypot(dx, dy, dz);
  const ax = length > 1e-9 ? { x: dx / length, y: dy / length, z: dz / length } : { x: 1, y: 0, z: 0 };
  let ay = cross3({ x: 0, y: 0, z: 1 }, ax);
  if (Math.hypot(ay.x, ay.y, ay.z) < 1e-6) {
    ay = { x: 1, y: 0, z: 0 };
  } else {
    ay = normalize3(ay);
  }
  const az = normalize3(cross3(ax, ay));
  return { ax, ay, az, length };
}

function getBeamCorners(beam: BeamDto): Vec3[] {
  const { ax, ay, az, length } = getBeamBasis(beam);
  const halfBf = beam.profile.flangeWidth / 2;
  const depth = beam.profile.depth;
  const corners: Vec3[] = [];
  for (const lx of [0, length]) {
    for (const ly of [-halfBf, halfBf]) {
      for (const lz of [-depth, 0]) {
        corners.push({
          x: beam.sx + ax.x * lx + ay.x * ly + az.x * lz,
          y: beam.sy + ax.y * lx + ay.y * ly + az.y * lz,
          z: beam.sz + ax.z * lx + ay.z * ly + az.z * lz,
        });
      }
    }
  }
  return corners;
}

function snapPriority(kind: SnapKind): number {
  switch (kind) {
    case 'intersect':
      return 0;
    case 'midpoint':
      return 1;
    case 'nearest':
      return 2;
    default:
      return 3;
  }
}

export class Viewer3D {
  private readonly canvas: HTMLCanvasElement;
  private readonly labelsLayer: HTMLElement;
  private readonly pickCanvas: HTMLCanvasElement;
  private readonly pickCtx: CanvasRenderingContext2D | null;
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene: THREE.Scene;
  private readonly camera: THREE.OrthographicCamera;
  private readonly gridGroup = new THREE.Group();
  private readonly modelGroup = new THREE.Group();
  private readonly columnMaterial: THREE.MeshStandardMaterial;
  private readonly beamMaterial: THREE.MeshStandardMaterial;
  private readonly xMaterial: THREE.MeshBasicMaterial;
  private readonly yMaterial: THREE.MeshBasicMaterial;
  private readonly geometryCache = new Map<string, THREE.BufferGeometry>();
  private readonly labels: BubbleEntry[] = [];
  private readonly triad: TriadRefs;

  private grid: GridDto | null = null;
  private model: ModelDto = { columns: [], beams: [] };
  private gridRevision = -1;
  private modelRevision = -1;

  private width = 0;
  private height = 0;
  private dpr = 1;
  private target = new THREE.Vector3();
  private viewWidth = 25_000;
  private azimuthDeg = DEFAULT_AZIMUTH_DEG;
  private elevationDeg = DEFAULT_ELEVATION_DEG;
  private needsFit = true;
  private userAdjusted = false;
  private active = false;
  private dragMode: DragMode = null;
  private lastX = 0;
  private lastY = 0;

  private pickMode = false;
  private pickSettings: SnapSettings = { ...DEFAULT_SNAP_SETTINGS };
  private pickStart: SnapPoint3D | null = null;
  private hoverSnap: SnapPoint3D | null = null;
  private hoverScreen: ScreenPoint | null = null;
  private pointerX = 0;
  private pointerY = 0;
  private pointerValid = false;
  private snap3DNodes: SnapPoint3D[] = [];
  private snap3DMidpoints: SnapPoint3D[] = [];
  private snap3DLines: SnapLine3D[] = [];
  private snapCacheKey = '';

  public onBeamPickStart?: (snap: SnapPoint3D) => void;
  public onBeamPickComplete?: (start: SnapPoint3D, end: SnapPoint3D) => void;
  public onBeamPickCancel?: () => void;

  constructor(canvas: HTMLCanvasElement, labelsLayer: HTMLElement, pickCanvas: HTMLCanvasElement) {
    this.canvas = canvas;
    this.labelsLayer = labelsLayer;
    this.pickCanvas = pickCanvas;
    this.pickCtx = pickCanvas.getContext('2d');

    this.renderer = new THREE.WebGLRenderer({
      canvas,
      antialias: true,
      alpha: false,
      powerPreference: 'high-performance',
    });
    this.renderer.setClearColor(0x0d1218, 1);

    this.scene = new THREE.Scene();

    const ambient = new THREE.AmbientLight(0xffffff, 1.05);
    this.scene.add(ambient);

    const keyLight = new THREE.DirectionalLight(0xffffff, 2.1);
    keyLight.position.set(350, 550, 760);
    this.scene.add(keyLight);

    const fillLight = new THREE.DirectionalLight(0xa9c2dc, 0.9);
    fillLight.position.set(-600, -450, 300);
    this.scene.add(fillLight);

    this.camera = new THREE.OrthographicCamera(-1, 1, 1, -1, 1, 1_000_000);
    this.camera.up.set(0, 0, 1);

    this.columnMaterial = new THREE.MeshStandardMaterial({
      color: COLUMN_COLOR,
      roughness: 0.55,
      metalness: 0.15,
    });
    this.beamMaterial = new THREE.MeshStandardMaterial({
      color: BEAM_COLOR,
      roughness: 0.55,
      metalness: 0.15,
    });
    this.xMaterial = new THREE.MeshBasicMaterial({ color: X_COLOR });
    this.yMaterial = new THREE.MeshBasicMaterial({ color: Y_COLOR });

    this.scene.add(this.gridGroup);
    this.scene.add(this.modelGroup);

    this.triad = this.createTriad(labelsLayer);
    this.bindEvents();
  }

  setActive(active: boolean): void {
    this.active = active;
    if (!active) {
      this.endDrag();
      if (this.pickMode) {
        this.resetPickState();
      }
    }
    this.canvas.classList.toggle('mv-active', active);
  }

  update(state: ViewerStateDto): void {
    const gridChanged = state.gridRevision !== this.gridRevision;
    const modelChanged = state.modelRevision !== this.modelRevision;

    if (gridChanged) {
      this.grid = state.grid;
      this.model = state.model;
      this.rebuildScene();
      this.resetAngles();
      this.needsFit = true;
      this.userAdjusted = false;
      this.snapCacheKey = '';
    } else if (modelChanged) {
      this.grid = state.grid;
      this.model = state.model;
      this.rebuildScene();
      if (!this.userAdjusted) {
        this.needsFit = true;
      }
    } else {
      this.grid = state.grid;
      this.model = state.model;
    }

    if (this.pickMode && (gridChanged || !state.grid)) {
      this.resetPickState();
    }

    this.gridRevision = state.gridRevision;
    this.modelRevision = state.modelRevision;
    this.render();
  }

  fit(): void {
    this.needsFit = true;
    this.userAdjusted = false;
    this.render();
  }

  resize(): void {
    if (this.width <= 0 || this.height <= 0) {
      return;
    }
    this.render();
  }

  setBeamPickActive(active: boolean, settings: SnapSettings | null): void {
    if (active) {
      if (!this.grid || !this.active) {
        return;
      }
      this.pickSettings = settings ? { ...settings } : { ...DEFAULT_SNAP_SETTINGS };
      this.pickMode = true;
      this.pickStart = null;
      this.hoverSnap = null;
      this.hoverScreen = null;
      this.pointerValid = false;
      this.pickCanvas.style.display = 'block';
    } else {
      this.resetPickState();
    }
    this.render();
  }

  // -------------------------------------------------------------------
  // Cena
  // -------------------------------------------------------------------

  updatePickSettings(settings: SnapSettings | null): void {
    if (!this.pickMode) {
      return;
    }
    this.pickSettings = settings ? { ...settings } : { ...DEFAULT_SNAP_SETTINGS };
    if (this.pointerValid) {
      const result = this.findSnap3D(this.pointerX, this.pointerY);
      this.hoverSnap = result?.snap ?? null;
      this.hoverScreen = result?.screen ?? null;
    }
    this.render();
  }

  resetCurrentPick(): void {
    if (!this.pickMode) {
      return;
    }
    this.pickStart = null;
    this.hoverSnap = null;
    this.hoverScreen = null;
    this.render();
  }

  private resetAngles(): void {
    this.azimuthDeg = DEFAULT_AZIMUTH_DEG;
    this.elevationDeg = DEFAULT_ELEVATION_DEG;
  }

  private clearGroup(group: THREE.Group, disposeGeometry: boolean): void {
    for (const child of [...group.children]) {
      group.remove(child);
      if (child instanceof THREE.Mesh && disposeGeometry) {
        child.geometry.dispose();
      }
    }
  }

  private clearLabels(): void {
    for (const entry of this.labels) {
      entry.el.remove();
    }
    this.labels.length = 0;
  }

  private addBubble(label: string, point: THREE.Vector3, color: string): void {
    const el = document.createElement('div');
    el.className = 'mv-bubble';
    el.textContent = label;
    el.style.borderColor = color;
    this.labelsLayer.appendChild(el);
    this.labels.push({ el, point });
  }

  private rebuildScene(): void {
    this.clearGroup(this.gridGroup, true);
    this.clearGroup(this.modelGroup, false);
    this.clearLabels();

    const grid = this.grid;
    if (!grid || grid.xAxes.length === 0 || grid.yAxes.length === 0) {
      return;
    }

    const minX = grid.xAxes[0].pos;
    const maxX = grid.xAxes[grid.xAxes.length - 1].pos;
    const minY = grid.yAxes[0].pos;
    const maxY = grid.yAxes[grid.yAxes.length - 1].pos;
    const centerX = (minX + maxX) / 2;
    const centerY = (minY + maxY) / 2;

    // Eixos X: linhas paralelas a Y.
    for (const axis of grid.xAxes) {
      const lengthY = maxY - minY + 2 * LINE_EXTENSION_MM;
      const geometry = new THREE.BoxGeometry(LINE_THICKNESS_MM, lengthY, LINE_THICKNESS_MM);
      const mesh = new THREE.Mesh(geometry, this.xMaterial);
      mesh.position.set(axis.pos, centerY, 0);
      this.gridGroup.add(mesh);

      this.addBubble(
        axis.label,
        new THREE.Vector3(axis.pos, minY - LINE_EXTENSION_MM - X_BUBBLE_OFFSET_MM, 0),
        '#5FB0FF',
      );
    }

    // Eixos Y: linhas paralelas a X.
    for (const axis of grid.yAxes) {
      const lengthX = maxX - minX + 2 * LINE_EXTENSION_MM;
      const geometry = new THREE.BoxGeometry(lengthX, LINE_THICKNESS_MM, LINE_THICKNESS_MM);
      const mesh = new THREE.Mesh(geometry, this.yMaterial);
      mesh.position.set(centerX, axis.pos, 0);
      this.gridGroup.add(mesh);

      this.addBubble(
        axis.label,
        new THREE.Vector3(maxX + LINE_EXTENSION_MM + Y_BUBBLE_OFFSET_MM, axis.pos, 0),
        '#FFB454',
      );
    }

    // Colunas.
    for (const column of this.model.columns) {
      const height = column.top - column.base;
      if (height <= 0) {
        continue;
      }
      const geometry = this.getIBeamGeometry(height, column.profile);
      const mesh = new THREE.Mesh(geometry, this.columnMaterial);
      mesh.rotation.y = Math.PI / 2;
      mesh.position.set(column.x + column.profile.depth / 2, column.y, column.top);
      this.modelGroup.add(mesh);
    }

    // Vigas 3D arbitrárias (horizontais ou inclinadas).
    for (const beam of this.model.beams) {
      const basis = getBeamBasis(beam);
      if (basis.length <= 1e-6) {
        continue;
      }
      const geometry = this.getIBeamGeometry(basis.length, beam.profile);
      const mesh = new THREE.Mesh(geometry, this.beamMaterial);
      const matrix = new THREE.Matrix4().makeBasis(
        new THREE.Vector3(basis.ax.x, basis.ax.y, basis.ax.z),
        new THREE.Vector3(basis.ay.x, basis.ay.y, basis.ay.z),
        new THREE.Vector3(basis.az.x, basis.az.y, basis.az.z),
      );
      matrix.setPosition(beam.sx, beam.sy, beam.sz);
      mesh.matrixAutoUpdate = false;
      mesh.matrix.copy(matrix);
      this.modelGroup.add(mesh);
    }
  }

  private getIBeamGeometry(lengthMm: number, profile: ProfileDto): THREE.BufferGeometry {
    const key = `${profile.designation}|${lengthMm.toFixed(3)}`;
    const cached = this.geometryCache.get(key);
    if (cached) {
      return cached;
    }

    const d = profile.depth;
    const bf = profile.flangeWidth;
    const tw = profile.webThickness;
    const tf = profile.flangeThickness;

    const topFlange = new THREE.BoxGeometry(lengthMm, bf, tf);
    topFlange.translate(lengthMm / 2, 0, -tf / 2);

    const webHeight = Math.max(d - 2 * tf, 1);
    const web = new THREE.BoxGeometry(lengthMm, tw, webHeight);
    web.translate(lengthMm / 2, 0, -d / 2);

    const bottomFlange = new THREE.BoxGeometry(lengthMm, bf, tf);
    bottomFlange.translate(lengthMm / 2, 0, -(d - tf / 2));

    const merged = mergeGeometries([topFlange, web, bottomFlange], false);
    topFlange.dispose();
    web.dispose();
    bottomFlange.dispose();
    if (!merged) {
      throw new Error('Falha ao gerar a geometria do perfil I.');
    }
    merged.computeBoundingSphere();
    this.geometryCache.set(key, merged);
    return merged;
  }

  // -------------------------------------------------------------------
  // Câmera e projeção
  // -------------------------------------------------------------------

  private ensureSize(): boolean {
    const width = this.canvas.clientWidth;
    const height = this.canvas.clientHeight;
    if (width <= 0 || height <= 0) {
      return false;
    }
    const dpr = Math.max(1, Math.min(2, window.devicePixelRatio || 1));
    if (width !== this.width || height !== this.height || dpr !== this.dpr) {
      this.width = width;
      this.height = height;
      this.dpr = dpr;
      this.renderer.setPixelRatio(dpr);
      this.renderer.setSize(width, height, false);
      this.pickCanvas.width = Math.round(width * dpr);
      this.pickCanvas.height = Math.round(height * dpr);
      if (this.grid && !this.userAdjusted) {
        this.needsFit = true;
      }
    }
    return true;
  }

  private getBasis(): {
    right: THREE.Vector3;
    up: THREE.Vector3;
    lookDir: THREE.Vector3;
    toCam: THREE.Vector3;
  } {
    const az = (this.azimuthDeg * Math.PI) / 180;
    const el = (this.elevationDeg * Math.PI) / 180;
    const toCam = new THREE.Vector3(
      Math.cos(el) * Math.cos(az),
      Math.cos(el) * Math.sin(az),
      Math.sin(el),
    );
    const lookDir = toCam.clone().negate();
    const worldUp = new THREE.Vector3(0, 0, 1);
    const right = new THREE.Vector3().crossVectors(lookDir, worldUp).normalize();
    const up = new THREE.Vector3().crossVectors(right, lookDir).normalize();
    return { right, up, lookDir, toCam };
  }

  private updateCamera(): void {
    if (this.width <= 0 || this.height <= 0) {
      return;
    }
    const { toCam } = this.getBasis();
    const distance = Math.max(this.viewWidth * 2.5, 5000);
    const aspect = this.width / this.height;
    const halfW = this.viewWidth / 2;
    const halfH = halfW / aspect;

    this.camera.left = -halfW;
    this.camera.right = halfW;
    this.camera.top = halfH;
    this.camera.bottom = -halfH;
    this.camera.near = 1;
    this.camera.far = distance + this.viewWidth * 3 + 10_000;
    this.camera.position.copy(this.target).addScaledVector(toCam, distance);
    this.camera.up.set(0, 0, 1);
    this.camera.lookAt(this.target);
    this.camera.updateProjectionMatrix();
    this.camera.updateMatrixWorld(true);
  }

  private getSceneBounds(): SceneBounds {
    const grid = this.grid;
    if (!grid || grid.xAxes.length === 0 || grid.yAxes.length === 0) {
      return { minX: -1000, maxX: 1000, minY: -1000, maxY: 1000, minZ: 0, maxZ: 0 };
    }

    const minX = grid.xAxes[0].pos;
    const maxX = grid.xAxes[grid.xAxes.length - 1].pos;
    const minY = grid.yAxes[0].pos;
    const maxY = grid.yAxes[grid.yAxes.length - 1].pos;
    let minBx = minX - FIT_BOUNDS_PADDING_MM;
    let maxBx = maxX + FIT_BOUNDS_PADDING_MM;
    let minBy = minY - FIT_BOUNDS_PADDING_MM;
    let maxBy = maxY + FIT_BOUNDS_PADDING_MM;
    let minBz = 0;
    let maxBz = 0;

    for (const column of this.model.columns) {
      const radius = Math.max(column.profile.depth, column.profile.flangeWidth) / 2;
      minBx = Math.min(minBx, column.x - radius);
      maxBx = Math.max(maxBx, column.x + radius);
      minBy = Math.min(minBy, column.y - radius);
      maxBy = Math.max(maxBy, column.y + radius);
      minBz = Math.min(minBz, column.base);
      maxBz = Math.max(maxBz, column.top);
    }

    for (const beam of this.model.beams) {
      for (const corner of getBeamCorners(beam)) {
        minBx = Math.min(minBx, corner.x);
        maxBx = Math.max(maxBx, corner.x);
        minBy = Math.min(minBy, corner.y);
        maxBy = Math.max(maxBy, corner.y);
        minBz = Math.min(minBz, corner.z);
        maxBz = Math.max(maxBz, corner.z);
      }
    }

    return { minX: minBx, maxX: maxBx, minY: minBy, maxY: maxBy, minZ: minBz, maxZ: maxBz };
  }

  private fitToScene(): void {
    const grid = this.grid;
    if (!grid || this.width <= 0 || this.height <= 0) {
      return;
    }
    const b = this.getSceneBounds();
    this.target.set((b.minX + b.maxX) / 2, (b.minY + b.maxY) / 2, (b.minZ + b.maxZ) / 2);
    const { right, up } = this.getBasis();

    const corners: Array<[number, number, number]> = [
      [b.minX, b.minY, b.minZ],
      [b.maxX, b.minY, b.minZ],
      [b.maxX, b.maxY, b.minZ],
      [b.minX, b.maxY, b.minZ],
      [b.minX, b.minY, b.maxZ],
      [b.maxX, b.minY, b.maxZ],
      [b.maxX, b.maxY, b.maxZ],
      [b.minX, b.maxY, b.maxZ],
    ];

    let maxRight = 0;
    let maxUp = 0;
    const v = new THREE.Vector3();
    for (const [cx, cy, cz] of corners) {
      v.set(cx - this.target.x, cy - this.target.y, cz - this.target.z);
      maxRight = Math.max(maxRight, Math.abs(v.dot(right)));
      maxUp = Math.max(maxUp, Math.abs(v.dot(up)));
    }

    const aspect = this.width / this.height;
    const needed = Math.max(2 * maxRight, (2 * maxUp) / aspect) * 1.18;
    this.viewWidth = Math.min(MAX_VIEW_WIDTH, Math.max(MIN_VIEW_WIDTH, needed));
    this.needsFit = false;
  }

  // -------------------------------------------------------------------
  // Render e overlay
  // -------------------------------------------------------------------

  private render(): void {
    const sized = this.ensureSize();
    if (!sized) {
      return;
    }

    if (this.grid) {
      if (this.needsFit) {
        this.fitToScene();
      }
      this.updateCamera();
    }

    this.renderer.render(this.scene, this.camera);
    this.updateLabels();
    this.updateTriad();
    this.drawPickOverlay3D();
  }

  private updateLabels(): void {
    if (!this.grid || this.labels.length === 0) {
      return;
    }
    const v = new THREE.Vector3();
    for (const entry of this.labels) {
      v.copy(entry.point).project(this.camera);
      const x = (v.x * 0.5 + 0.5) * this.width;
      const y = (-v.y * 0.5 + 0.5) * this.height;
      const visible = x > -40 && x < this.width + 40 && y > -40 && y < this.height + 40;
      entry.el.style.display = visible ? 'flex' : 'none';
      entry.el.style.left = `${x}px`;
      entry.el.style.top = `${y}px`;
    }
  }

  private createTriad(host: HTMLElement): TriadRefs {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('class', 'mv-triad-svg');
    svg.setAttribute('viewBox', '0 0 72 72');
    svg.setAttribute('width', '72');
    svg.setAttribute('height', '72');

    const circle = document.createElementNS(ns, 'circle');
    circle.setAttribute('cx', '36');
    circle.setAttribute('cy', '36');
    circle.setAttribute('r', '33');
    circle.setAttribute('fill', 'rgba(16, 23, 32, 0.85)');
    circle.setAttribute('stroke', '#2A3748');
    circle.setAttribute('stroke-width', '1');
    svg.appendChild(circle);

    const colors = { x: '#5FB0FF', y: '#FFB454', z: '#7FD88F' } as const;
    const lines = {} as Record<'x' | 'y' | 'z', SVGLineElement>;
    const texts = {} as Record<'x' | 'y' | 'z', SVGTextElement>;

    for (const key of ['x', 'y', 'z'] as const) {
      const line = document.createElementNS(ns, 'line');
      line.setAttribute('stroke', colors[key]);
      line.setAttribute('stroke-width', '2');
      line.setAttribute('stroke-linecap', 'round');
      svg.appendChild(line);
      lines[key] = line;

      const text = document.createElementNS(ns, 'text');
      text.setAttribute('fill', colors[key]);
      text.setAttribute('font-size', '10.5');
      text.setAttribute('font-weight', '600');
      text.setAttribute('font-family', 'Segoe UI, system-ui, sans-serif');
      text.setAttribute('text-anchor', 'middle');
      text.setAttribute('dominant-baseline', 'central');
      text.textContent = key.toUpperCase();
      svg.appendChild(text);
      texts[key] = text;
    }

    const wrapper = document.createElement('div');
    wrapper.className = 'mv-triad';
    wrapper.appendChild(svg);
    host.appendChild(wrapper);

    return { svg, lines, texts };
  }

  private updateTriad(): void {
    if (!this.grid) {
      return;
    }
    const { right, up } = this.getBasis();
    const axes: Array<['x' | 'y' | 'z', THREE.Vector3]> = [
      ['x', new THREE.Vector3(1, 0, 0)],
      ['y', new THREE.Vector3(0, 1, 0)],
      ['z', new THREE.Vector3(0, 0, 1)],
    ];
    const cx = 36;
    const cy = 36;
    const length = 20;
    for (const [key, axis] of axes) {
      let sx = axis.dot(right);
      let sy = -axis.dot(up);
      const norm = Math.hypot(sx, sy);
      if (norm < 1e-6) {
        this.triad.lines[key].setAttribute('x1', `${cx}`);
        this.triad.lines[key].setAttribute('y1', `${cy}`);
        this.triad.lines[key].setAttribute('x2', `${cx}`);
        this.triad.lines[key].setAttribute('y2', `${cy}`);
        continue;
      }
      sx /= norm;
      sy /= norm;
      this.triad.lines[key].setAttribute('x1', `${cx}`);
      this.triad.lines[key].setAttribute('y1', `${cy}`);
      this.triad.lines[key].setAttribute('x2', `${cx + sx * length}`);
      this.triad.lines[key].setAttribute('y2', `${cy + sy * length}`);
      this.triad.texts[key].setAttribute('x', `${cx + sx * (length + 10)}`);
      this.triad.texts[key].setAttribute('y', `${cy + sy * (length + 10)}`);
    }
  }

  // -------------------------------------------------------------------
  // Snaps 3D e seleção de viga por cliques
  // -------------------------------------------------------------------

  private projectToScreen(p: Vec3): ScreenPoint {
    const v = new THREE.Vector3(p.x, p.y, p.z).project(this.camera);
    return {
      x: (v.x * 0.5 + 0.5) * this.width,
      y: (-v.y * 0.5 + 0.5) * this.height,
    };
  }

  private freePointFromScreen(px: number, py: number): Vec3 {
    const { right, up } = this.getBasis();
    const scale = this.viewWidth / Math.max(1, this.width);
    const p = this.target
      .clone()
      .addScaledVector(right, (px - this.width / 2) * scale)
      .addScaledVector(up, -(py - this.height / 2) * scale);
    return { x: p.x, y: p.y, z: p.z };
  }

  private ensureSnap3DCache(): void {
    if (!this.grid) {
      this.snap3DNodes = [];
      this.snap3DMidpoints = [];
      this.snap3DLines = [];
      this.snapCacheKey = '';
      return;
    }
    const key = `${this.gridRevision}`;
    if (key === this.snapCacheKey) {
      return;
    }

    const xs = this.grid.xAxes;
    const ys = this.grid.yAxes;
    const minX = xs[0].pos;
    const maxX = xs[xs.length - 1].pos;
    const minY = ys[0].pos;
    const maxY = ys[ys.length - 1].pos;

    const nodes: SnapPoint3D[] = [];
    const midpoints: SnapPoint3D[] = [];
    const lines: SnapLine3D[] = [];

    for (const x of xs) {
      for (const y of ys) {
        nodes.push({
          x: x.pos,
          y: y.pos,
          z: 0,
          kind: 'intersect',
          label: `Nó (${x.label}, ${y.label})`,
        });
      }
    }
    for (const y of ys) {
      for (let i = 0; i + 1 < xs.length; i++) {
        const a = xs[i];
        const b = xs[i + 1];
        midpoints.push({
          x: (a.pos + b.pos) / 2,
          y: y.pos,
          z: 0,
          kind: 'midpoint',
          label: `Midpoint (${a.label}–${b.label}, ${y.label})`,
        });
      }
    }
    for (const x of xs) {
      for (let j = 0; j + 1 < ys.length; j++) {
        const a = ys[j];
        const b = ys[j + 1];
        midpoints.push({
          x: x.pos,
          y: (a.pos + b.pos) / 2,
          z: 0,
          kind: 'midpoint',
          label: `Midpoint (${x.label}, ${a.label}–${b.label})`,
        });
      }
    }
    for (const x of xs) {
      lines.push({
        a: { x: x.pos, y: minY - LINE_EXTENSION_MM, z: 0 },
        b: { x: x.pos, y: maxY + LINE_EXTENSION_MM, z: 0 },
        label: `eixo ${x.label}`,
      });
    }
    for (const y of ys) {
      lines.push({
        a: { x: minX - LINE_EXTENSION_MM, y: y.pos, z: 0 },
        b: { x: maxX + LINE_EXTENSION_MM, y: y.pos, z: 0 },
        label: `eixo ${y.label}`,
      });
    }

    this.snap3DNodes = nodes;
    this.snap3DMidpoints = midpoints;
    this.snap3DLines = lines;
    this.snapCacheKey = key;
  }

  private findSnap3D(px: number, py: number): SnapResult3D | null {
    if (!this.grid) {
      return null;
    }
    this.ensureSnap3DCache();
    const settings = this.pickSettings;
    const thresholdSq = SNAP_THRESHOLD_PX * SNAP_THRESHOLD_PX;
    let best: SnapResult3D | null = null;
    let bestDistSq = thresholdSq;
    let bestPriority = 99;

    const consider = (snap: SnapPoint3D, screen: ScreenPoint): void => {
      const dx = screen.x - px;
      const dy = screen.y - py;
      const distSq = dx * dx + dy * dy;
      if (distSq > thresholdSq) {
        return;
      }
      const priority = snapPriority(snap.kind);
      if (
        best === null ||
        distSq < bestDistSq - 1e-9 ||
        (Math.abs(distSq - bestDistSq) <= 1e-9 && priority < bestPriority)
      ) {
        best = { snap, screen };
        bestDistSq = distSq;
        bestPriority = priority;
      }
    };

    if (settings.intersect) {
      for (const node of this.snap3DNodes) {
        consider(node, this.projectToScreen(node));
      }
    }
    if (settings.midpoint) {
      for (const midpoint of this.snap3DMidpoints) {
        consider(midpoint, this.projectToScreen(midpoint));
      }
    }
    if (settings.nearest) {
      for (const line of this.snap3DLines) {
        const sa = this.projectToScreen(line.a);
        const sb = this.projectToScreen(line.b);
        const dx = sb.x - sa.x;
        const dy = sb.y - sa.y;
        const lenSq = dx * dx + dy * dy;
        let t = 0;
        if (lenSq > 1e-9) {
          t = ((px - sa.x) * dx + (py - sa.y) * dy) / lenSq;
          t = Math.min(1, Math.max(0, t));
        }
        const sx = sa.x + dx * t;
        const sy = sa.y + dy * t;
        const snapPoint: SnapPoint3D = {
          x: line.a.x + (line.b.x - line.a.x) * t,
          y: line.a.y + (line.b.y - line.a.y) * t,
          z: line.a.z + (line.b.z - line.a.z) * t,
          kind: 'nearest',
          label: `Nearest (${line.label})`,
        };
        consider(snapPoint, { x: sx, y: sy });
      }
    }

    if (best !== null) {
      return best;
    }

    if (settings.free) {
      const point = this.freePointFromScreen(px, py);
      return {
        snap: { ...point, kind: 'free', label: 'Free' },
        screen: { x: px, y: py },
      };
    }

    return null;
  }

  private handlePickClick(): void {
    const hover = this.hoverSnap;
    if (!hover) {
      return;
    }

    if (!this.pickStart) {
      this.pickStart = hover;
      this.onBeamPickStart?.(hover);
      this.render();
      return;
    }

    if (
      Math.abs(hover.x - this.pickStart.x) < 1e-6 &&
      Math.abs(hover.y - this.pickStart.y) < 1e-6 &&
      Math.abs(hover.z - this.pickStart.z) < 1e-6
    ) {
      return;
    }

    const start = this.pickStart;
    const end = hover;
    this.pickMode = false;
    this.pickStart = null;
    this.hoverSnap = null;
    this.hoverScreen = null;
    this.pickCanvas.style.display = 'none';
    this.render();
    this.onBeamPickComplete?.(start, end);
  }

  private cancelPickFromUser(): void {
    if (!this.pickMode) {
      return;
    }
    // Esc limpa o ponto inicial e mantém o modo viga armado para a próxima captura.
    this.pickStart = null;
    this.hoverSnap = null;
    this.hoverScreen = null;
    this.render();
    this.onBeamPickCancel?.();
  }

  private resetPickState(): void {
    this.pickMode = false;
    this.pickStart = null;
    this.hoverSnap = null;
    this.hoverScreen = null;
    this.pointerValid = false;
    this.pickCanvas.style.display = 'none';
  }

  private drawPickOverlay3D(): void {
    const ctx = this.pickCtx;
    if (!ctx) {
      return;
    }
    if (this.width <= 0 || this.height <= 0) {
      return;
    }
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.clearRect(0, 0, this.width, this.height);
    if (!this.pickMode || !this.grid) {
      return;
    }

    this.ensureSnap3DCache();
    const settings = this.pickSettings;
    const w = this.width;
    const h = this.height;
    const inView = (p: ScreenPoint): boolean => p.x >= -8 && p.x <= w + 8 && p.y >= -8 && p.y <= h + 8;

    if (settings.intersect && this.snap3DNodes.length <= 800) {
      for (const node of this.snap3DNodes) {
        const p = this.projectToScreen(node);
        if (inView(p)) {
          this.drawOverlayShape(ctx, p.x, p.y, 'intersect', 2.6, 'rgba(231, 237, 244, 0.50)', false);
        }
      }
    }
    if (settings.midpoint && this.snap3DMidpoints.length <= 800) {
      for (const midpoint of this.snap3DMidpoints) {
        const p = this.projectToScreen(midpoint);
        if (inView(p)) {
          this.drawOverlayShape(ctx, p.x, p.y, 'midpoint', 2.8, 'rgba(94, 211, 163, 0.60)', false);
        }
      }
    }

    const start = this.pickStart;
    let end: SnapPoint3D | null = this.hoverSnap;
    if (!end && settings.free && this.pointerValid) {
      const point = this.freePointFromScreen(this.pointerX, this.pointerY);
      end = { ...point, kind: 'free', label: 'Free' };
    }

    if (start && end) {
      const sp = this.projectToScreen(start);
      const ep: ScreenPoint =
        this.hoverSnap && this.hoverScreen
          ? this.hoverScreen
          : this.hoverSnap
            ? this.projectToScreen(this.hoverSnap)
            : { x: this.pointerX, y: this.pointerY };

      ctx.save();
      ctx.setLineDash([6, 4]);
      ctx.strokeStyle = '#FFB454';
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(sp.x, sp.y);
      ctx.lineTo(ep.x, ep.y);
      ctx.stroke();
      ctx.restore();

      const length3D = Math.hypot(end.x - start.x, end.y - start.y, end.z - start.z);
      if (length3D > 1e-6) {
        const lengthFmt = new Intl.NumberFormat('pt-BR', {
          minimumFractionDigits: 2,
          maximumFractionDigits: 2,
        }).format(length3D / 1000);
        this.drawOverlayLabel(ctx, (sp.x + ep.x) / 2 + 10, (sp.y + ep.y) / 2 - 12, `L = ${lengthFmt} m`, '#FFB454');
      }

      this.drawOverlayShape(ctx, sp.x, sp.y, start.kind, 5.5, SNAP_COLORS[start.kind], true);
      this.drawOverlayLabel(ctx, sp.x + 14, sp.y + 16, 'Início', SNAP_COLORS[start.kind]);
    }

    if (this.hoverSnap && this.hoverScreen) {
      const color = SNAP_COLORS[this.hoverSnap.kind];
      const hs = this.hoverScreen;
      ctx.beginPath();
      ctx.arc(hs.x, hs.y, 10, 0, Math.PI * 2);
      ctx.strokeStyle = color;
      ctx.lineWidth = 1.6;
      ctx.stroke();
      this.drawOverlayShape(ctx, hs.x, hs.y, this.hoverSnap.kind, 6, color, true);
      this.drawOverlayLabel(ctx, hs.x + 14, hs.y - 26, this.hoverSnap.label, color);
    } else if (this.pointerValid && !settings.free) {
      this.drawOverlayLabel(ctx, this.pointerX + 16, this.pointerY - 12, 'Sem snap neste ponto', '#8FA0B3');
    }
  }

  private drawOverlayShape(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    kind: SnapKind,
    size: number,
    color: string,
    strong: boolean,
  ): void {
    ctx.save();
    ctx.strokeStyle = color;
    ctx.fillStyle = color;
    ctx.lineWidth = strong ? 1.8 : 1.2;
    if (kind === 'intersect') {
      ctx.strokeRect(x - size, y - size, size * 2, size * 2);
      if (strong) {
        ctx.beginPath();
        ctx.arc(x, y, 2.4, 0, Math.PI * 2);
        ctx.fill();
      }
    } else if (kind === 'midpoint') {
      ctx.beginPath();
      ctx.moveTo(x, y - size);
      ctx.lineTo(x + size, y);
      ctx.lineTo(x, y + size);
      ctx.lineTo(x - size, y);
      ctx.closePath();
      if (strong) {
        ctx.fill();
      } else {
        ctx.stroke();
      }
    } else if (kind === 'nearest') {
      ctx.beginPath();
      ctx.moveTo(x - size, y);
      ctx.lineTo(x + size, y);
      ctx.moveTo(x, y - size);
      ctx.lineTo(x, y + size);
      ctx.stroke();
      if (strong) {
        ctx.beginPath();
        ctx.arc(x, y, 2.4, 0, Math.PI * 2);
        ctx.fill();
      }
    } else {
      ctx.beginPath();
      ctx.arc(x, y, strong ? 3 : size, 0, Math.PI * 2);
      if (strong) {
        ctx.fill();
        ctx.beginPath();
        ctx.arc(x, y, size + 2, 0, Math.PI * 2);
        ctx.stroke();
      } else {
        ctx.stroke();
      }
    }
    ctx.restore();
  }

  private drawOverlayLabel(
    ctx: CanvasRenderingContext2D,
    x: number,
    y: number,
    text: string,
    color: string,
  ): void {
    ctx.save();
    ctx.font = '600 11px "Segoe UI", system-ui, sans-serif';
    const textWidth = ctx.measureText(text).width;
    const boxW = textWidth + 14;
    const boxH = 19;
    const bx = Math.min(Math.max(4, x), Math.max(4, this.width - boxW - 4));
    const by = Math.min(Math.max(4, y), Math.max(4, this.height - boxH - 4));

    const radius = 4;
    ctx.beginPath();
    ctx.moveTo(bx + radius, by);
    ctx.lineTo(bx + boxW - radius, by);
    ctx.quadraticCurveTo(bx + boxW, by, bx + boxW, by + radius);
    ctx.lineTo(bx + boxW, by + boxH - radius);
    ctx.quadraticCurveTo(bx + boxW, by + boxH, bx + boxW - radius, by + boxH);
    ctx.lineTo(bx + radius, by + boxH);
    ctx.quadraticCurveTo(bx, by + boxH, bx, by + boxH - radius);
    ctx.lineTo(bx, by + radius);
    ctx.quadraticCurveTo(bx, by, bx + radius, by);
    ctx.closePath();
    ctx.fillStyle = 'rgba(13, 18, 24, 0.92)';
    ctx.fill();
    ctx.strokeStyle = '#2A3748';
    ctx.lineWidth = 1;
    ctx.stroke();

    ctx.fillStyle = color;
    ctx.textAlign = 'left';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, bx + 7, by + boxH / 2 + 0.5);
    ctx.restore();
  }

  // -------------------------------------------------------------------
  // Interação 3D (órbita, pan, zoom, duplo clique e seleção por cliques)
  // -------------------------------------------------------------------

  private bindEvents(): void {
    const canvas = this.canvas;

    canvas.addEventListener('contextmenu', (e) => e.preventDefault());

    canvas.addEventListener('pointerdown', (e) => {
      if (!this.active || !this.grid) {
        return;
      }

      if (this.pickMode && e.button === 0 && !e.shiftKey) {
        const rect = canvas.getBoundingClientRect();
        this.pointerX = e.clientX - rect.left;
        this.pointerY = e.clientY - rect.top;
        this.pointerValid = true;
        const result = this.findSnap3D(this.pointerX, this.pointerY);
        this.hoverSnap = result?.snap ?? null;
        this.hoverScreen = result?.screen ?? null;
        this.handlePickClick();
        e.preventDefault();
        return;
      }

      this.dragMode = e.button === 2 || e.shiftKey ? 'pan' : 'orbit';
      this.lastX = e.clientX;
      this.lastY = e.clientY;
      canvas.setPointerCapture(e.pointerId);
      canvas.classList.add('mv-grabbing');
      e.preventDefault();
    });

    canvas.addEventListener('pointermove', (e) => {
      if (!this.active || !this.grid) {
        return;
      }

      if (this.pickMode) {
        if (this.dragMode === null) {
          const rect = canvas.getBoundingClientRect();
          this.pointerX = e.clientX - rect.left;
          this.pointerY = e.clientY - rect.top;
          this.pointerValid = true;
          if (this.hoverSnap || this.pointerValid) {
            const result = this.findSnap3D(this.pointerX, this.pointerY);
            this.hoverSnap = result?.snap ?? null;
            this.hoverScreen = result?.screen ?? null;
          }
          this.render();
          return;
        }
      }

      if (!this.dragMode) {
        return;
      }
      const dx = e.clientX - this.lastX;
      const dy = e.clientY - this.lastY;
      this.lastX = e.clientX;
      this.lastY = e.clientY;

      if (this.dragMode === 'orbit') {
        this.azimuthDeg -= dx * 0.35;
        this.elevationDeg = Math.min(85, Math.max(-85, this.elevationDeg - dy * 0.3));
      } else {
        const unitsPerPixel = this.viewWidth / Math.max(1, this.width);
        const { right, up } = this.getBasis();
        this.target.addScaledVector(right, -dx * unitsPerPixel);
        this.target.addScaledVector(up, dy * unitsPerPixel);
      }

      this.userAdjusted = true;
      this.updateCamera();
      this.render();
      e.preventDefault();
    });

    canvas.addEventListener('pointerleave', () => {
      if (!this.pickMode) {
        return;
      }
      this.pointerValid = false;
      this.hoverSnap = null;
      this.hoverScreen = null;
      this.render();
    });

    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && this.pickMode) {
        e.preventDefault();
        this.cancelPickFromUser();
      }
    });

    const endDrag = (e: PointerEvent): void => {
      if (!this.dragMode) {
        return;
      }
      this.dragMode = null;
      try {
        canvas.releasePointerCapture(e.pointerId);
      } catch {
        // ignore
      }
      canvas.classList.remove('mv-grabbing');
    };
    canvas.addEventListener('pointerup', endDrag);
    canvas.addEventListener('pointercancel', endDrag);

    canvas.addEventListener(
      'wheel',
      (e) => {
        if (!this.active || !this.grid || this.width <= 0) {
          return;
        }
        e.preventDefault();
        const factor = e.deltaY < 0 ? 1 / 1.15 : 1.15;
        const oldWidth = this.viewWidth;
        const newWidth = Math.min(MAX_VIEW_WIDTH, Math.max(MIN_VIEW_WIDTH, oldWidth * factor));
        if (Math.abs(newWidth - oldWidth) < 1e-9) {
          return;
        }

        const rect = canvas.getBoundingClientRect();
        const u = e.clientX - rect.left - this.width / 2;
        const v = e.clientY - rect.top - this.height / 2;
        const deltaWidth = oldWidth - newWidth;
        const { right, up } = this.getBasis();
        this.target.addScaledVector(right, (u * deltaWidth) / this.width);
        this.target.addScaledVector(up, (-v * deltaWidth) / this.width);
        this.viewWidth = newWidth;

        this.userAdjusted = true;
        this.updateCamera();

        if (this.pickMode) {
          this.pointerX = e.clientX - rect.left;
          this.pointerY = e.clientY - rect.top;
          this.pointerValid = true;
          const result = this.findSnap3D(this.pointerX, this.pointerY);
          this.hoverSnap = result?.snap ?? null;
          this.hoverScreen = result?.screen ?? null;
        }

        this.render();
      },
      { passive: false },
    );

    canvas.addEventListener('dblclick', (e) => {
      if (!this.active || !this.grid || this.pickMode) {
        return;
      }
      e.preventDefault();
      this.resetAngles();
      this.needsFit = true;
      this.userAdjusted = false;
      this.render();
    });
  }

  private endDrag(): void {
    this.dragMode = null;
    this.canvas.classList.remove('mv-grabbing');
  }
}
