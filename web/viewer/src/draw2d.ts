import type {
  AxisDto,
  BeamDto,
  ColumnDto,
  GridDto,
  ModelDto,
  SnapKind,
  SnapPoint3D,
  SnapSettings,
  ViewerStateDto,
} from './types';

const COLORS = {
  bg: '#0D1218',
  dot: '#222D3B',
  x: '#5FB0FF',
  y: '#FFB454',
  xGlow: 'rgba(95, 176, 255, 0.11)',
  yGlow: 'rgba(255, 180, 84, 0.11)',
  level: '#5ED3A3',
  levelGlow: 'rgba(94, 211, 163, 0.13)',
  levelText: '#8CE6BC',
  levelTagBg: 'rgba(13, 18, 24, 0.90)',
  levelTagBorder: '#2E5E4D',
  bubbleFill: '#101720',
  label: '#EAF1F8',
  emptyTitle: '#D3DDE8',
  emptySubtitle: '#7C8DA1',
  emptyIconFill: '#121A24',
  emptyIconStroke: '#273648',
  emptyIconGrid: '#3B526D',
  baseline: '#334357',
  beamFill: 'rgba(224, 181, 106, 0.28)',
  beamStroke: '#E8C17F',
  columnFill: 'rgba(127, 168, 212, 0.53)',
  columnStroke: '#A9C7EB',
  tagBg: 'rgba(13, 18, 24, 0.80)',
};

const SNAP_COLORS: Record<SnapKind, string> = {
  intersect: '#FFB454',
  midpoint: '#5ED3A3',
  nearest: '#5FB0FF',
  free: '#C9D6E3',
};

const PLAN_BUBBLE_RADIUS = 16;
const ELEVATION_BUBBLE_RADIUS = 15;
const FIT_PADDING = 88;
const MIN_SCALE = 0.00005;
const MAX_SCALE = 4;
const SNAP_THRESHOLD_PX = 16;
const DEFAULT_SNAP_SETTINGS: SnapSettings = {
  intersect: true,
  midpoint: true,
  nearest: false,
  free: false,
};

interface Extents2D {
  minH: number;
  maxH: number;
  minZ: number;
  topZ: number;
}

interface PlanBounds {
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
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

/** Ponto de snap em coordenadas da vista: (x, y) na Planta; (h, z) na Elevação. */
interface SnapPoint2D {
  x: number;
  y: number;
  kind: SnapKind;
  label: string;
}

interface SnapLine2D {
  orientation: 'vertical' | 'horizontal';
  pos: number;
  min: number;
  max: number;
  label: string;
}

interface SnapCache {
  nodes: SnapPoint2D[];
  midpoints: SnapPoint2D[];
  lines: SnapLine2D[];
}

interface ViewMapper {
  centerH: number;
  centerV: number;
  mapH: (h: number) => number;
  mapV: (v: number) => number;
}

const PT_BR = new Intl.NumberFormat('pt-BR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function formatElevation(elevationMm: number): string {
  const meters = elevationMm / 1000;
  if (Math.abs(meters) < 0.0005) {
    return '0,00 m';
  }
  const formatted = PT_BR.format(meters);
  return meters > 0 ? `+${formatted} m` : `${formatted} m`;
}

function roundRectPath(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  w: number,
  h: number,
  r: number,
): void {
  const radius = Math.min(r, w / 2, h / 2);
  ctx.beginPath();
  ctx.moveTo(x + radius, y);
  ctx.lineTo(x + w - radius, y);
  ctx.quadraticCurveTo(x + w, y, x + w, y + radius);
  ctx.lineTo(x + w, y + h - radius);
  ctx.quadraticCurveTo(x + w, y + h, x + w - radius, y + h);
  ctx.lineTo(x + radius, y + h);
  ctx.quadraticCurveTo(x, y + h, x, y + h - radius);
  ctx.lineTo(x, y + radius);
  ctx.quadraticCurveTo(x, y, x + radius, y);
  ctx.closePath();
}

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

/** 8 cantos do sólido envolvente da viga (largura da mesa × altura da seção). */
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

function convexHull2D(points: ScreenPoint[]): ScreenPoint[] {
  if (points.length <= 1) {
    return points;
  }
  const pts = points
    .slice()
    .sort((a, b) => (a.x === b.x ? a.y - b.y : a.x - b.x));

  const cross = (o: ScreenPoint, a: ScreenPoint, b: ScreenPoint): number =>
    (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

  const lower: ScreenPoint[] = [];
  for (const p of pts) {
    while (lower.length >= 2 && cross(lower[lower.length - 2], lower[lower.length - 1], p) <= 0) {
      lower.pop();
    }
    lower.push(p);
  }
  const upper: ScreenPoint[] = [];
  for (let i = pts.length - 1; i >= 0; i--) {
    const p = pts[i];
    while (upper.length >= 2 && cross(upper[upper.length - 2], upper[upper.length - 1], p) <= 0) {
      upper.pop();
    }
    upper.push(p);
  }
  lower.pop();
  upper.pop();
  return lower.concat(upper);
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

export class Canvas2DView {
  private readonly canvas: HTMLCanvasElement;
  private readonly ctx: CanvasRenderingContext2D;
  private dotPattern: CanvasPattern | null = null;

  private grid: GridDto | null = null;
  private model: ModelDto = { columns: [], beams: [] };
  private viewKind: 'plan' | 'levelPlan' | 'elevationX' | 'elevationY' = 'plan';
  private axisLabel: string | null = null;
  private axisPosition = 0;
  private depth = 3000;

  private gridRevision = -1;
  private modelRevision = -1;
  private viewKey = '';

  private width = 0;
  private height = 0;
  private dpr = 1;
  private scale = 0.05;
  private panX = 0;
  private panY = 0;
  private needsFit = true;
  private userAdjusted = false;
  private dragging = false;
  private active = false;
  private lastX = 0;
  private lastY = 0;

  private pickMode = false;
  private pickSettings: SnapSettings = { ...DEFAULT_SNAP_SETTINGS };
  private pickPlaneZ = 0;
  private pickStart: SnapPoint2D | null = null;
  private hoverSnap: SnapPoint2D | null = null;
  private pointerX = 0;
  private pointerY = 0;
  private pointerValid = false;
  private snapCache: SnapCache = { nodes: [], midpoints: [], lines: [] };
  private snapCacheKey = '';

  public onBeamPickStart?: (snap: SnapPoint3D) => void;
  public onBeamPickComplete?: (start: SnapPoint3D, end: SnapPoint3D) => void;
  public onBeamPickCancel?: () => void;

  constructor(canvas: HTMLCanvasElement) {
    this.canvas = canvas;
    const context = canvas.getContext('2d');
    if (!context) {
      throw new Error('Canvas 2D não suportado neste navegador.');
    }
    this.ctx = context;
    this.createDotPattern();
    this.bindEvents();
  }

  setActive(active: boolean): void {
    this.active = active;
    if (!active) {
      this.endDrag();
    }
    this.canvas.classList.toggle('mv-active', active);
  }

  update(state: ViewerStateDto): void {
    const gridChanged = state.gridRevision !== this.gridRevision;
    const modelChanged = state.modelRevision !== this.modelRevision;

    this.grid = state.grid;
    this.model = state.model;
    this.viewKind =
      state.activeView.kind === 'elevationX' ||
      state.activeView.kind === 'elevationY' ||
      state.activeView.kind === 'levelPlan'
        ? state.activeView.kind
        : 'plan';
    this.axisLabel = state.activeView.axisLabel;
    this.axisPosition = state.activeView.axisPosition ?? 0;
    this.depth = Math.max(0, state.activeView.depth ?? 3000);

    const newKey = `${state.gridRevision}|${this.viewKind}|${this.axisLabel ?? ''}|${this.axisPosition}|${this.depth}`;
    const keyChanged = newKey !== this.viewKey;
    this.viewKey = newKey;

    if (this.pickMode && (keyChanged || gridChanged || !state.grid)) {
      // Mudança de plano/vista/grade durante a seleção encerra o modo de clique.
      this.pickMode = false;
      this.pickStart = null;
      this.hoverSnap = null;
      this.canvas.classList.remove('mv-picking');
    }

    if (gridChanged || keyChanged) {
      this.needsFit = true;
      this.userAdjusted = false;
    } else if (modelChanged) {
      if (!this.userAdjusted) {
        this.needsFit = true;
      }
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

  setBeamPickActive(active: boolean, settings: SnapSettings | null, planeZ = 0): void {
    if (active) {
      if (!this.grid || this.canvas.clientWidth <= 0) {
        return;
      }
      this.pickSettings = settings ? { ...settings } : { ...DEFAULT_SNAP_SETTINGS };
      this.pickPlaneZ = planeZ;
      this.pickMode = true;
      this.pickStart = null;
      this.hoverSnap = null;
      this.canvas.classList.add('mv-picking');
    } else {
      this.pickMode = false;
      this.pickStart = null;
      this.hoverSnap = null;
      this.canvas.classList.remove('mv-picking');
    }
    this.render();
  }

  cancelBeamPickSilently(): void {
    if (!this.pickMode) {
      return;
    }
    this.pickMode = false;
    this.pickStart = null;
    this.hoverSnap = null;
    this.canvas.classList.remove('mv-picking');
    this.render();
  }

  updatePickSettings(settings: SnapSettings | null, planeZ: number): void {
    if (!this.pickMode) {
      return;
    }
    this.pickSettings = settings ? { ...settings } : { ...DEFAULT_SNAP_SETTINGS };
    this.pickPlaneZ = planeZ;
    this.snapCacheKey = '';
    if (this.pointerValid) {
      this.hoverSnap = this.findSnapAt(this.pointerX, this.pointerY);
    }
    this.render();
  }

  resetCurrentPick(): void {
    if (!this.pickMode) {
      return;
    }
    this.pickStart = null;
    this.hoverSnap = null;
    this.render();
  }

  render(): void {
    const width = this.canvas.clientWidth;
    const height = this.canvas.clientHeight;
    if (width <= 0 || height <= 0) {
      return;
    }

    const dpr = Math.max(1, Math.min(2, window.devicePixelRatio || 1));
    if (width !== this.width || height !== this.height || dpr !== this.dpr) {
      this.width = width;
      this.height = height;
      this.dpr = dpr;
      this.canvas.width = Math.round(width * dpr);
      this.canvas.height = Math.round(height * dpr);
      if (!this.userAdjusted) {
        this.needsFit = true;
      }
    }

    const ctx = this.ctx;
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = COLORS.bg;
    ctx.fillRect(0, 0, width, height);
    if (this.dotPattern) {
      ctx.fillStyle = this.dotPattern;
      ctx.fillRect(0, 0, width, height);
    }

    if (!this.grid || this.grid.xAxes.length === 0 || this.grid.yAxes.length === 0) {
      this.drawEmptyState();
      return;
    }

    if (this.viewKind === 'plan' || this.viewKind === 'levelPlan') {
      if (this.needsFit) {
        this.fitPlan(this.grid);
        this.needsFit = false;
      }
      this.drawPlan(this.grid);
    } else {
      const extents = this.getElevationExtents(this.grid);
      if (this.needsFit) {
        this.fitElevation(extents);
        this.needsFit = false;
      }
      this.drawElevation(this.grid, extents);
    }
  }

  // -------------------------------------------------------------------
  // Planta
  // -------------------------------------------------------------------

  private getPlanBounds(grid: GridDto): PlanBounds {
    return {
      minX: grid.xAxes[0].pos,
      maxX: grid.xAxes[grid.xAxes.length - 1].pos,
      minY: grid.yAxes[0].pos,
      maxY: grid.yAxes[grid.yAxes.length - 1].pos,
    };
  }

  private fitPlan(grid: GridDto): void {
    const b = this.getPlanBounds(grid);
    const spanX = b.maxX - b.minX;
    const spanY = b.maxY - b.minY;
    const usableW = Math.max(1, this.width - 2 * FIT_PADDING);
    const usableH = Math.max(1, this.height - 2 * FIT_PADDING);
    const scaleX = spanX > 0.0001 ? usableW / spanX : Number.POSITIVE_INFINITY;
    const scaleY = spanY > 0.0001 ? usableH / spanY : Number.POSITIVE_INFINITY;
    let scale = Math.min(scaleX, scaleY);
    if (!Number.isFinite(scale)) {
      scale = 0.06;
    }
    this.scale = Math.min(MAX_SCALE, Math.max(MIN_SCALE, scale));
    this.panX = 0;
    this.panY = 0;
  }

  private drawPlan(grid: GridDto): void {
    const w = this.width;
    const h = this.height;
    const xs = grid.xAxes;
    const ys = grid.yAxes;
    const b = this.getPlanBounds(grid);
    const centerX = (b.minX + b.maxX) / 2;
    const centerY = (b.minY + b.maxY) / 2;

    const mapX = (x: number): number => w / 2 + (x - centerX) * this.scale + this.panX;
    const mapY = (y: number): number => h / 2 - (y - centerY) * this.scale + this.panY;

    const gridLeft = mapX(b.minX);
    const gridRight = mapX(b.maxX);
    const gridTop = mapY(b.maxY);
    const gridBottom = mapY(b.minY);
    const spanX = b.maxX - b.minX;
    const spanY = b.maxY - b.minY;
    const synHalfW = Math.max((gridRight - gridLeft) / 2, 46);
    const synHalfH = Math.max((gridBottom - gridTop) / 2, 46);
    const screenCenterX = mapX(centerX);
    const screenCenterY = mapY(centerY);

    // Eixos X (linhas verticais).
    for (const axis of xs) {
      const x = mapX(axis.pos);
      let top: number;
      let bottom: number;
      if (spanY > 0.0001) {
        top = gridTop - 26;
        bottom = gridBottom + 26;
      } else {
        top = screenCenterY - synHalfH - 26;
        bottom = screenCenterY + synHalfH + 26;
      }
      this.drawGlowLine(x, top, x, bottom, COLORS.xGlow, COLORS.x, 6, 1.6);
    }

    // Eixos Y (linhas horizontais).
    for (const axis of ys) {
      const y = mapY(axis.pos);
      let left: number;
      let right: number;
      if (spanX > 0.0001) {
        left = gridLeft - 26;
        right = gridRight + 26;
      } else {
        left = screenCenterX - synHalfW - 26;
        right = screenCenterX + synHalfW + 26;
      }
      this.drawGlowLine(left, y, right, y, COLORS.yGlow, COLORS.y, 6, 1.6);
    }

    this.drawPlanModel(mapX, mapY);

    // Bolhas: X embaixo, Y à esquerda.
    for (const axis of xs) {
      const x = mapX(axis.pos);
      const bottom = spanY > 0.0001 ? gridBottom + 26 : screenCenterY + synHalfH + 26;
      this.drawBubble(x, bottom + 14 + PLAN_BUBBLE_RADIUS, PLAN_BUBBLE_RADIUS, axis.label, COLORS.x);
    }

    for (const axis of ys) {
      const y = mapY(axis.pos);
      const left = spanX > 0.0001 ? gridLeft - 26 : screenCenterX - synHalfW - 26;
      this.drawBubble(left - 14 - PLAN_BUBBLE_RADIUS, y, PLAN_BUBBLE_RADIUS, axis.label, COLORS.y);
    }

    this.drawPickOverlay(mapX, mapY, centerX, centerY);
  }

  private isBeamWithinLevelWindow(beam: BeamDto): boolean {
    const lo = this.axisPosition - this.depth;
    const hi = this.axisPosition + this.depth;
    let minZ = Number.POSITIVE_INFINITY;
    let maxZ = Number.NEGATIVE_INFINITY;
    for (const corner of getBeamCorners(beam)) {
      minZ = Math.min(minZ, corner.z);
      maxZ = Math.max(maxZ, corner.z);
    }
    return maxZ >= lo && minZ <= hi;
  }

  private drawPlanModel(mapX: (x: number) => number, mapY: (y: number) => number): void {
    const ctx = this.ctx;
    const levelPlan = this.viewKind === 'levelPlan';
    const levelLo = this.axisPosition - this.depth;
    const levelHi = this.axisPosition + this.depth;

    for (const beam of this.model.beams) {
      if (levelPlan && !this.isBeamWithinLevelWindow(beam)) {
        continue;
      }
      const p1x = mapX(beam.sx);
      const p1y = mapY(beam.sy);
      const p2x = mapX(beam.ex);
      const p2y = mapY(beam.ey);
      const dx = p2x - p1x;
      const dy = p2y - p1y;
      const length = Math.hypot(dx, dy);
      if (length < 0.5) {
        continue;
      }

      let nx = -dy / length;
      let ny = dx / length;
      const halfWidth = Math.min(40, Math.max(1.5, (beam.profile.flangeWidth / 2) * this.scale));

      ctx.beginPath();
      ctx.moveTo(p1x + nx * halfWidth, p1y + ny * halfWidth);
      ctx.lineTo(p2x + nx * halfWidth, p2y + ny * halfWidth);
      ctx.lineTo(p2x - nx * halfWidth, p2y - ny * halfWidth);
      ctx.lineTo(p1x - nx * halfWidth, p1y - ny * halfWidth);
      ctx.closePath();
      ctx.fillStyle = COLORS.beamFill;
      ctx.fill();
      ctx.strokeStyle = COLORS.beamStroke;
      ctx.lineWidth = 1.2;
      ctx.stroke();

      if (ny > 0) {
        nx = -nx;
        ny = -ny;
      }
      const fraction = length > 140 ? 0.3 : 0.5;
      const tx = p1x + (p2x - p1x) * fraction + nx * (halfWidth + 11);
      const ty = p1y + (p2y - p1y) * fraction + ny * (halfWidth + 11);
      this.drawTag(tx, ty, beam.mark, COLORS.beamStroke);
    }

    for (const column of this.model.columns) {
      if (levelPlan && !(column.top >= levelLo && column.base <= levelHi)) {
        continue;
      }
      const cx = mapX(column.x);
      const cy = mapY(column.y);
      const halfW = Math.max((column.profile.depth / 2) * this.scale, 3);
      const halfH = Math.max((column.profile.flangeWidth / 2) * this.scale, 3);
      ctx.fillStyle = COLORS.columnFill;
      ctx.strokeStyle = COLORS.columnStroke;
      ctx.lineWidth = 1.3;
      ctx.fillRect(cx - halfW, cy - halfH, halfW * 2, halfH * 2);
      ctx.strokeRect(cx - halfW, cy - halfH, halfW * 2, halfH * 2);
      this.drawTag(cx, cy - halfH - 11, column.mark, COLORS.columnStroke);
    }
  }

  // -------------------------------------------------------------------
  // Elevação
  // -------------------------------------------------------------------

  private getHorizontalAxes(grid: GridDto): AxisDto[] {
    return this.viewKind === 'elevationX' ? grid.yAxes : grid.xAxes;
  }

  private getElevationExtents(grid: GridDto): Extents2D {
    const axes = this.getHorizontalAxes(grid);
    const minH = axes[0].pos;
    const maxH = axes[axes.length - 1].pos;
    let minZ = 0;
    let maxZ = 0;

    for (const level of grid.levels ?? []) {
      minZ = Math.min(minZ, level.elevation);
      maxZ = Math.max(maxZ, level.elevation);
    }

    for (const column of this.model.columns) {
      if (this.isColumnVisible(column)) {
        minZ = Math.min(minZ, column.base);
        maxZ = Math.max(maxZ, column.top);
      }
    }
    for (const beam of this.model.beams) {
      if (this.isBeamVisible(beam)) {
        for (const corner of getBeamCorners(beam)) {
          minZ = Math.min(minZ, corner.z);
          maxZ = Math.max(maxZ, corner.z);
        }
      }
    }

    return { minH, maxH, minZ, topZ: Math.max(3500, maxZ + 1000) };
  }

  private isOnXAxis(): boolean {
    return this.viewKind === 'elevationX';
  }

  private isColumnVisible(column: ColumnDto): boolean {
    const lo = this.axisPosition - this.depth;
    const hi = this.axisPosition + this.depth;
    const center = this.isOnXAxis() ? column.x : column.y;
    const half = (this.isOnXAxis() ? column.profile.depth : column.profile.flangeWidth) / 2;
    return center + half >= lo && center - half <= hi;
  }

  private isBeamVisible(beam: BeamDto): boolean {
    const lo = this.axisPosition - this.depth;
    const hi = this.axisPosition + this.depth;
    const onX = this.isOnXAxis();
    let minD = Number.POSITIVE_INFINITY;
    let maxD = Number.NEGATIVE_INFINITY;
    for (const corner of getBeamCorners(beam)) {
      const d = onX ? corner.x : corner.y;
      minD = Math.min(minD, d);
      maxD = Math.max(maxD, d);
    }
    return maxD >= lo && minD <= hi;
  }

  private fitElevation(extents: Extents2D): void {
    const spanH = extents.maxH - extents.minH;
    const spanZ = extents.topZ - extents.minZ;
    const usableW = Math.max(1, this.width - 2 * FIT_PADDING);
    const usableH = Math.max(1, this.height - 2 * FIT_PADDING);
    const scaleX = spanH > 0.0001 ? usableW / spanH : Number.POSITIVE_INFINITY;
    const scaleY = spanZ > 0.0001 ? usableH / spanZ : Number.POSITIVE_INFINITY;
    let scale = Math.min(scaleX, scaleY);
    if (!Number.isFinite(scale)) {
      scale = 0.06;
    }
    this.scale = Math.min(MAX_SCALE, Math.max(MIN_SCALE, scale));
    this.panX = 0;
    this.panY = 0;
  }

  private drawElevation(grid: GridDto, extents: Extents2D): void {
    const ctx = this.ctx;
    const w = this.width;
    const h = this.height;
    const axes = this.getHorizontalAxes(grid);
    const onX = this.isOnXAxis();
    const centerH = (extents.minH + extents.maxH) / 2;
    const centerZ = (extents.minZ + extents.topZ) / 2;

    const mapX = (hh: number): number => w / 2 + (hh - centerH) * this.scale + this.panX;
    const mapZ = (zz: number): number => h / 2 - (zz - centerZ) * this.scale + this.panY;

    const axisColor = onX ? COLORS.y : COLORS.x;
    const axisGlow = onX ? COLORS.yGlow : COLORS.xGlow;

    // Linha de base (Z = 0).
    const baselineY = mapZ(0);
    const gridLeft = mapX(extents.minH);
    const gridRight = mapX(extents.maxH);
    ctx.strokeStyle = COLORS.baseline;
    ctx.lineWidth = 1.2;
    ctx.beginPath();
    if (extents.maxH - extents.minH > 0.0001) {
      ctx.moveTo(gridLeft - 36, baselineY);
      ctx.lineTo(gridRight + 36, baselineY);
    } else {
      ctx.moveTo(gridLeft - 60, baselineY);
      ctx.lineTo(gridRight + 60, baselineY);
    }
    ctx.stroke();

    // Níveis (Z): linhas horizontais atravessando toda a largura.
    for (const level of grid.levels ?? []) {
      const levelY = mapZ(level.elevation);
      if (levelY < -40 || levelY > h + 40) {
        continue;
      }
      this.drawGlowLine(0, levelY, w, levelY, COLORS.levelGlow, COLORS.level, 5, 1.4);
    }

    // Eixos perpendiculares (linhas verticais).
    const lineTop = mapZ(extents.topZ);
    const lineBottom = mapZ(extents.minZ);
    for (const axis of axes) {
      const x = mapX(axis.pos);
      this.drawGlowLine(x, lineTop, x, lineBottom, axisGlow, axisColor, 6, 1.6);
    }

    this.drawElevationModel(extents, mapX, mapZ);

    // Bolhas dos eixos abaixo da linha de base.
    for (const axis of axes) {
      const x = mapX(axis.pos);
      this.drawBubble(x, lineBottom + 42, ELEVATION_BUBBLE_RADIUS, axis.label, axisColor);
    }

    // Etiquetas dos níveis no canto direito, abaixo de cada linha.
    for (const level of grid.levels ?? []) {
      const levelY = mapZ(level.elevation);
      if (levelY < 14 || levelY > h - 14) {
        continue;
      }
      this.drawLevelTag(w, levelY, level.label, level.elevation);
    }

    this.drawPickOverlay(mapX, mapZ, centerH, centerZ);
  }

  private drawElevationModel(
    _extents: Extents2D,
    mapX: (hh: number) => number,
    mapZ: (zz: number) => number,
  ): void {
    const ctx = this.ctx;
    const onX = this.isOnXAxis();

    // Vigas: silhueta projetada do sólido envolvente 3D (suporta vigas inclinadas).
    for (const beam of this.model.beams) {
      if (!this.isBeamVisible(beam)) {
        continue;
      }
      const corners = getBeamCorners(beam);
      const projected = corners.map((corner) => ({
        x: mapX(onX ? corner.y : corner.x),
        y: mapZ(corner.z),
      }));
      const hull = convexHull2D(projected);
      if (hull.length < 3) {
        continue;
      }

      ctx.beginPath();
      ctx.moveTo(hull[0].x, hull[0].y);
      for (let i = 1; i < hull.length; i++) {
        ctx.lineTo(hull[i].x, hull[i].y);
      }
      ctx.closePath();
      ctx.fillStyle = COLORS.beamFill;
      ctx.fill();
      ctx.strokeStyle = COLORS.beamStroke;
      ctx.lineWidth = 1.2;
      ctx.stroke();

      const basis = getBeamBasis(beam);
      const midH = (onX ? beam.sy : beam.sx) + basis.ax.y * (onX ? basis.length / 2 : 0) + basis.ax.x * (onX ? 0 : basis.length / 2);
      const midZ = (beam.sz + beam.ez) / 2;
      const topY = Math.min(...projected.map((p) => p.y));
      this.drawTag(mapX(midH), topY - 11, beam.mark, COLORS.beamStroke);
      void midZ;
    }

    // Colunas.
    for (const column of this.model.columns) {
      if (!this.isColumnVisible(column)) {
        continue;
      }
      const hh = onX ? column.y : column.x;
      const halfWidth = (onX ? column.profile.flangeWidth : column.profile.depth) / 2;
      let left = mapX(hh - halfWidth);
      let right = mapX(hh + halfWidth);
      const top = mapZ(column.top);
      const bottom = mapZ(column.base);
      if (right - left < 3) {
        const mid = (left + right) / 2;
        left = mid - 1.5;
        right = mid + 1.5;
      }
      ctx.fillStyle = COLORS.columnFill;
      ctx.strokeStyle = COLORS.columnStroke;
      ctx.lineWidth = 1.3;
      ctx.fillRect(left, top, right - left, bottom - top);
      ctx.strokeRect(left, top, right - left, bottom - top);
      this.drawTag((left + right) / 2, top - 11, column.mark, COLORS.columnStroke);
    }
  }

  // -------------------------------------------------------------------
  // Desenho auxiliar
  // -------------------------------------------------------------------

  private drawGlowLine(
    x1: number,
    y1: number,
    x2: number,
    y2: number,
    glowColor: string,
    color: string,
    glowWidth: number,
    width: number,
  ): void {
    const ctx = this.ctx;
    ctx.lineCap = 'round';
    ctx.strokeStyle = glowColor;
    ctx.lineWidth = glowWidth;
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.stroke();

    ctx.strokeStyle = color;
    ctx.lineWidth = width;
    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2, y2);
    ctx.stroke();
  }

  private drawBubble(x: number, y: number, radius: number, label: string, stroke: string): void {
    const ctx = this.ctx;
    ctx.beginPath();
    ctx.arc(x, y, radius, 0, Math.PI * 2);
    ctx.fillStyle = COLORS.bubbleFill;
    ctx.fill();
    ctx.strokeStyle = stroke;
    ctx.lineWidth = 1.5;
    ctx.stroke();

    let fontSize = radius >= 16 ? 12.5 : 12;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    for (;;) {
      ctx.font = `600 ${fontSize}px "Segoe UI", system-ui, sans-serif`;
      if (ctx.measureText(label).width <= radius * 1.7 || fontSize <= 8) {
        break;
      }
      fontSize -= 0.5;
    }
    ctx.fillStyle = COLORS.label;
    ctx.fillText(label, x, y + 0.5);
  }

  private drawTag(x: number, y: number, text: string, color: string): void {
    const ctx = this.ctx;
    ctx.font = '600 10.5px "Segoe UI", system-ui, sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    const textWidth = ctx.measureText(text).width;
    const rectW = textWidth + 8;
    const rectH = 17;
    roundRectPath(ctx, x - rectW / 2, y - rectH / 2, rectW, rectH, 3);
    ctx.fillStyle = COLORS.tagBg;
    ctx.fill();
    ctx.fillStyle = color;
    ctx.fillText(text, x, y + 0.5);
  }

  private drawLevelTag(viewportWidth: number, lineY: number, label: string, elevationMm: number): void {
    const ctx = this.ctx;
    const text = `${label} · ${formatElevation(elevationMm)}`;
    ctx.font = '600 11px "Segoe UI", system-ui, sans-serif';
    const textWidth = ctx.measureText(text).width;
    const tagW = textWidth + 14;
    const tagH = 18;
    const x = viewportWidth - 16 - tagW;
    const y = lineY + 3;

    roundRectPath(ctx, x, y, tagW, tagH, 4);
    ctx.fillStyle = COLORS.levelTagBg;
    ctx.fill();
    ctx.strokeStyle = COLORS.levelTagBorder;
    ctx.lineWidth = 1;
    ctx.stroke();

    ctx.fillStyle = COLORS.levelText;
    ctx.textAlign = 'left';
    ctx.textBaseline = 'middle';
    ctx.fillText(text, x + 7, y + tagH / 2 + 0.5);
  }

  private drawEmptyState(): void {
    const ctx = this.ctx;
    const w = this.width;
    const h = this.height;
    const cx = w / 2;
    const cy = h / 2;
    const iconSize = 76;
    const iconX = cx - iconSize / 2;
    const iconY = cy - 92;
    const iconBottom = iconY + iconSize;

    roundRectPath(ctx, iconX, iconY, iconSize, iconSize, 14);
    ctx.fillStyle = COLORS.emptyIconFill;
    ctx.fill();
    ctx.strokeStyle = COLORS.emptyIconStroke;
    ctx.lineWidth = 1.2;
    ctx.stroke();

    const isPlanLike = this.viewKind === 'plan' || this.viewKind === 'levelPlan';
    if (isPlanLike) {
      const inset = 17;
      const edge = iconSize - 2 * inset;
      ctx.strokeStyle = COLORS.emptyIconGrid;
      ctx.lineWidth = 1.4;
      for (let i = 1; i <= 2; i++) {
        const offset = (edge * i) / 3;
        const x = iconX + inset + offset;
        ctx.beginPath();
        ctx.moveTo(x, iconY + inset);
        ctx.lineTo(x, iconBottom - inset);
        ctx.stroke();
        const y = iconY + inset + offset;
        ctx.beginPath();
        ctx.moveTo(iconX + inset, y);
        ctx.lineTo(iconX + iconSize - inset, y);
        ctx.stroke();
      }
    } else {
      const left = iconX + 18;
      const right = iconX + iconSize - 18;
      const top = iconY + 18;
      const bottom = iconBottom - 16;
      ctx.strokeStyle = COLORS.emptyIconGrid;
      ctx.lineWidth = 1.4;
      ctx.beginPath();
      ctx.moveTo(left, top);
      ctx.lineTo(left, bottom);
      ctx.moveTo(right, top);
      ctx.lineTo(right, bottom);
      ctx.moveTo(left, top);
      ctx.lineTo(right, top);
      ctx.moveTo(left, bottom);
      ctx.lineTo(right, bottom);
      ctx.moveTo(cx, top);
      ctx.lineTo(cx, bottom);
      ctx.stroke();
    }

    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillStyle = COLORS.emptyTitle;
    ctx.font = '600 19px "Segoe UI", system-ui, sans-serif';
    const titleY = iconBottom + 34;
    ctx.fillText(
      isPlanLike ? 'Nenhuma grade gerada' : 'Nenhuma vista de elevação',
      cx,
      titleY,
    );

    ctx.fillStyle = COLORS.emptySubtitle;
    ctx.font = '13px "Segoe UI", system-ui, sans-serif';
    const subtitle = isPlanLike
      ? 'Ajuste os eixos no painel ao lado e clique em “Gerar grade”.'
      : 'Gere a grade e use “Criar vistas pela grade” para gerar as elevações.';
    ctx.fillText(subtitle, cx, titleY + 26);
  }

  // -------------------------------------------------------------------
  // Snaps e seleção de viga por cliques (planos de trabalho da vista)
  // -------------------------------------------------------------------

  private currentSnapCacheKey(): string {
    return `${this.gridRevision}|${this.modelRevision}|${this.viewKind}|${this.axisPosition}|${this.depth}|${this.axisLabel ?? ''}`;
  }

  private ensureSnapCache(): void {
    if (!this.grid) {
      this.snapCache = { nodes: [], midpoints: [], lines: [] };
      this.snapCacheKey = '';
      return;
    }
    const key = this.currentSnapCacheKey();
    if (key === this.snapCacheKey) {
      return;
    }

    const nodes: SnapPoint2D[] = [];
    const midpoints: SnapPoint2D[] = [];
    const lines: SnapLine2D[] = [];

    if (this.viewKind === 'plan' || this.viewKind === 'levelPlan') {
      const xs = this.grid.xAxes;
      const ys = this.grid.yAxes;
      const minX = xs[0].pos;
      const maxX = xs[xs.length - 1].pos;
      const minY = ys[0].pos;
      const maxY = ys[ys.length - 1].pos;

      for (const x of xs) {
        for (const y of ys) {
          nodes.push({ x: x.pos, y: y.pos, kind: 'intersect', label: `Nó (${x.label}, ${y.label})` });
        }
      }
      for (const y of ys) {
        for (let i = 0; i + 1 < xs.length; i++) {
          const a = xs[i];
          const b = xs[i + 1];
          midpoints.push({
            x: (a.pos + b.pos) / 2,
            y: y.pos,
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
            kind: 'midpoint',
            label: `Midpoint (${x.label}, ${a.label}–${b.label})`,
          });
        }
      }
      for (const x of xs) {
        lines.push({
          orientation: 'vertical',
          pos: x.pos,
          min: minY - 500,
          max: maxY + 500,
          label: `eixo ${x.label}`,
        });
      }
      for (const y of ys) {
        lines.push({
          orientation: 'horizontal',
          pos: y.pos,
          min: minX - 500,
          max: maxX + 500,
          label: `eixo ${y.label}`,
        });
      }
    } else {
      const extents = this.getElevationExtents(this.grid);
      const axes = this.getHorizontalAxes(this.grid);
      const levels = this.grid.levels ?? [];
      const zLines: Array<{ z: number; label: string; fullWidth: boolean }> = levels.map((level) => ({
        z: level.elevation,
        label: level.label,
        fullWidth: true,
      }));
      if (!zLines.some((zl) => Math.abs(zl.z) < 1e-6)) {
        zLines.push({ z: 0, label: '0', fullWidth: false });
      }
      zLines.sort((a, b) => a.z - b.z);

      for (const zl of zLines) {
        lines.push({
          orientation: 'horizontal',
          pos: zl.z,
          min: extents.minH - (zl.fullWidth ? 1_000_000 : 1000),
          max: extents.maxH + (zl.fullWidth ? 1_000_000 : 1000),
          label: zl.fullWidth ? `nível ${zl.label}` : 'base (Z 0)',
        });
      }
      for (const axis of axes) {
        lines.push({
          orientation: 'vertical',
          pos: axis.pos,
          min: extents.minZ,
          max: extents.topZ,
          label: `eixo ${axis.label}`,
        });
      }

      for (const axis of axes) {
        for (const zl of zLines) {
          nodes.push({
            x: axis.pos,
            y: zl.z,
            kind: 'intersect',
            label: `Nó (${axis.label}, ${zl.label})`,
          });
        }
      }
      for (const axis of axes) {
        for (let i = 0; i + 1 < zLines.length; i++) {
          midpoints.push({
            x: axis.pos,
            y: (zLines[i].z + zLines[i + 1].z) / 2,
            kind: 'midpoint',
            label: `Midpoint (${axis.label}, ${zLines[i].label}–${zLines[i + 1].label})`,
          });
        }
      }
      for (let i = 0; i + 1 < axes.length; i++) {
        for (const zl of zLines) {
          midpoints.push({
            x: (axes[i].pos + axes[i + 1].pos) / 2,
            y: zl.z,
            kind: 'midpoint',
            label: `Midpoint (${axes[i].label}–${axes[i + 1].label}, ${zl.label})`,
          });
        }
      }
    }

    this.snapCache = { nodes, midpoints, lines };
    this.snapCacheKey = key;
  }

  private getViewMapper(): ViewMapper | null {
    if (!this.grid) {
      return null;
    }
    let centerH: number;
    let centerV: number;
    if (this.viewKind === 'plan' || this.viewKind === 'levelPlan') {
      const b = this.getPlanBounds(this.grid);
      centerH = (b.minX + b.maxX) / 2;
      centerV = (b.minY + b.maxY) / 2;
    } else {
      const e = this.getElevationExtents(this.grid);
      centerH = (e.minH + e.maxH) / 2;
      centerV = (e.minZ + e.topZ) / 2;
    }
    return {
      centerH,
      centerV,
      mapH: (h: number): number => this.width / 2 + (h - centerH) * this.scale + this.panX,
      mapV: (v: number): number => this.height / 2 - (v - centerV) * this.scale + this.panY,
    };
  }

  private findSnapAt(px: number, py: number): SnapPoint2D | null {
    if (!this.grid) {
      return null;
    }
    const mapper = this.getViewMapper();
    if (!mapper) {
      return null;
    }
    this.ensureSnapCache();
    const settings = this.pickSettings;
    const thresholdSq = SNAP_THRESHOLD_PX * SNAP_THRESHOLD_PX;
    let best: SnapPoint2D | null = null;
    let bestDistSq = thresholdSq;
    let bestPriority = 99;

    const consider = (candidate: SnapPoint2D, sx: number, sy: number): void => {
      const dx = sx - px;
      const dy = sy - py;
      const distSq = dx * dx + dy * dy;
      if (distSq > thresholdSq) {
        return;
      }
      const priority = snapPriority(candidate.kind);
      if (
        best === null ||
        distSq < bestDistSq - 1e-9 ||
        (Math.abs(distSq - bestDistSq) <= 1e-9 && priority < bestPriority)
      ) {
        best = candidate;
        bestDistSq = distSq;
        bestPriority = priority;
      }
    };

    if (settings.intersect) {
      for (const node of this.snapCache.nodes) {
        consider(node, mapper.mapH(node.x), mapper.mapV(node.y));
      }
    }
    if (settings.midpoint) {
      for (const midpoint of this.snapCache.midpoints) {
        consider(midpoint, mapper.mapH(midpoint.x), mapper.mapV(midpoint.y));
      }
    }
    if (settings.nearest) {
      for (const line of this.snapCache.lines) {
        if (line.orientation === 'vertical') {
          const sx = mapper.mapH(line.pos);
          const syA = mapper.mapV(line.min);
          const syB = mapper.mapV(line.max);
          const yMin = Math.min(syA, syB);
          const yMax = Math.max(syA, syB);
          const clampedY = Math.min(Math.max(py, yMin), yMax);
          const t = Math.abs(syB - syA) < 1e-9 ? 0 : (clampedY - syA) / (syB - syA);
          const v = line.min + (line.max - line.min) * t;
          consider(
            { x: line.pos, y: v, kind: 'nearest', label: `Nearest (${line.label})` },
            sx,
            clampedY,
          );
        } else {
          const sy = mapper.mapV(line.pos);
          const sxA = mapper.mapH(line.min);
          const sxB = mapper.mapH(line.max);
          const xMin = Math.min(sxA, sxB);
          const xMax = Math.max(sxA, sxB);
          const clampedX = Math.min(Math.max(px, xMin), xMax);
          const t = Math.abs(sxB - sxA) < 1e-9 ? 0 : (clampedX - sxA) / (sxB - sxA);
          const h = line.min + (line.max - line.min) * t;
          consider(
            { x: h, y: line.pos, kind: 'nearest', label: `Nearest (${line.label})` },
            clampedX,
            sy,
          );
        }
      }
    }

    if (best !== null) {
      return best;
    }

    if (settings.free) {
      const h = mapper.centerH + (px - this.width / 2 - this.panX) / this.scale;
      const v = mapper.centerV - (py - this.height / 2 - this.panY) / this.scale;
      return { x: h, y: v, kind: 'free', label: 'Free' };
    }

    return null;
  }

  private snapToWorld(snap: SnapPoint2D): SnapPoint3D {
    if (this.viewKind === 'plan' || this.viewKind === 'levelPlan') {
      return { x: snap.x, y: snap.y, z: this.pickPlaneZ, kind: snap.kind, label: snap.label };
    }
    if (this.viewKind === 'elevationX') {
      return { x: this.axisPosition, y: snap.x, z: snap.y, kind: snap.kind, label: snap.label };
    }
    return { x: snap.x, y: this.axisPosition, z: snap.y, kind: snap.kind, label: snap.label };
  }

  private handlePickClick(): void {
    const snap = this.hoverSnap;
    if (!snap) {
      return;
    }

    if (!this.pickStart) {
      this.pickStart = snap;
      this.onBeamPickStart?.(this.snapToWorld(snap));
      this.render();
      return;
    }

    if (Math.abs(snap.x - this.pickStart.x) < 1e-6 && Math.abs(snap.y - this.pickStart.y) < 1e-6) {
      return;
    }

    const start = this.pickStart;
    const startWorld = this.snapToWorld(start);
    const endWorld = this.snapToWorld(snap);
    this.pickMode = false;
    this.pickStart = null;
    this.hoverSnap = null;
    this.canvas.classList.remove('mv-picking');
    this.render();
    this.onBeamPickComplete?.(startWorld, endWorld);
  }

  private cancelPickFromUser(): void {
    if (!this.pickMode) {
      return;
    }
    // Esc limpa o ponto inicial e mantém o modo viga armado para a próxima captura.
    this.pickStart = null;
    this.hoverSnap = null;
    this.render();
    this.onBeamPickCancel?.();
  }

  private drawPickOverlay(
    mapH: (h: number) => number,
    mapV: (v: number) => number,
    centerH: number,
    centerV: number,
  ): void {
    if (!this.pickMode || !this.grid) {
      return;
    }

    this.ensureSnapCache();
    const ctx = this.ctx;
    const w = this.width;
    const h = this.height;
    const settings = this.pickSettings;

    // Marcadores discretos nos snaps de nó e midpoint disponíveis.
    if (settings.intersect && this.snapCache.nodes.length <= 800) {
      for (const node of this.snapCache.nodes) {
        const sx = mapH(node.x);
        const sy = mapV(node.y);
        if (sx < -8 || sx > w + 8 || sy < -8 || sy > h + 8) {
          continue;
        }
        this.drawSnapShape(sx, sy, 'intersect', 2.6, 'rgba(231, 237, 244, 0.50)', false);
      }
    }
    if (settings.midpoint && this.snapCache.midpoints.length <= 800) {
      for (const midpoint of this.snapCache.midpoints) {
        const sx = mapH(midpoint.x);
        const sy = mapV(midpoint.y);
        if (sx < -8 || sx > w + 8 || sy < -8 || sy > h + 8) {
          continue;
        }
        this.drawSnapShape(sx, sy, 'midpoint', 2.8, 'rgba(94, 211, 163, 0.60)', false);
      }
    }

    const start = this.pickStart;
    let endView: SnapPoint2D | null = null;
    if (this.hoverSnap) {
      endView = this.hoverSnap;
    } else if (settings.free && this.pointerValid) {
      endView = {
        x: centerH + (this.pointerX - w / 2 - this.panX) / this.scale,
        y: centerV - (this.pointerY - h / 2 - this.panY) / this.scale,
        kind: 'free',
        label: 'Free',
      };
    }

    if (start && endView) {
      const sx = mapH(start.x);
      const sy = mapV(start.y);
      const ex = mapH(endView.x);
      const ey = mapV(endView.y);

      ctx.save();
      ctx.setLineDash([6, 4]);
      ctx.strokeStyle = '#FFB454';
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(sx, sy);
      ctx.lineTo(ex, ey);
      ctx.stroke();
      ctx.restore();

      const startWorld = this.snapToWorld(start);
      const endWorld = this.snapToWorld(endView);
      const length3D = Math.hypot(
        endWorld.x - startWorld.x,
        endWorld.y - startWorld.y,
        endWorld.z - startWorld.z,
      );
      if (length3D > 1e-6) {
        this.drawSnapLabel(
          (sx + ex) / 2 + 10,
          (sy + ey) / 2 - 12,
          `L = ${PT_BR.format(length3D / 1000)} m`,
          '#FFB454',
        );
      }

      this.drawSnapShape(sx, sy, start.kind, 5.5, SNAP_COLORS[start.kind], true);
      this.drawSnapLabel(sx + 14, sy + 16, 'Início', SNAP_COLORS[start.kind]);
    }

    if (this.hoverSnap) {
      const hx = mapH(this.hoverSnap.x);
      const hy = mapV(this.hoverSnap.y);
      const color = SNAP_COLORS[this.hoverSnap.kind];
      ctx.beginPath();
      ctx.arc(hx, hy, 10, 0, Math.PI * 2);
      ctx.strokeStyle = color;
      ctx.lineWidth = 1.6;
      ctx.stroke();
      this.drawSnapShape(hx, hy, this.hoverSnap.kind, 6, color, true);
      this.drawSnapLabel(hx + 14, hy - 26, this.hoverSnap.label, color);
    } else if (this.pointerValid && this.pointerX >= 0 && this.pointerY >= 0 && this.pointerX <= w && this.pointerY <= h) {
      this.drawSnapLabel(
        this.pointerX + 16,
        this.pointerY - 12,
        settings.free ? 'Free' : 'Sem snap neste ponto',
        '#8FA0B3',
      );
    }
  }

  private drawSnapShape(
    x: number,
    y: number,
    kind: SnapKind,
    size: number,
    color: string,
    strong: boolean,
  ): void {
    const ctx = this.ctx;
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

  private drawSnapLabel(x: number, y: number, text: string, color: string): void {
    const ctx = this.ctx;
    ctx.save();
    ctx.font = '600 11px "Segoe UI", system-ui, sans-serif';
    const textWidth = ctx.measureText(text).width;
    const boxW = textWidth + 14;
    const boxH = 19;
    const bx = Math.min(Math.max(4, x), Math.max(4, this.width - boxW - 4));
    const by = Math.min(Math.max(4, y), Math.max(4, this.height - boxH - 4));

    roundRectPath(ctx, bx, by, boxW, boxH, 4);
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
  // Interação (zoom, pan, duplo clique)
  // -------------------------------------------------------------------

  private getCenters(): { centerH: number; centerZ: number } | null {
    if (!this.grid) {
      return null;
    }
    const mapper = this.getViewMapper();
    if (!mapper) {
      return null;
    }
    return { centerH: mapper.centerH, centerZ: mapper.centerV };
  }

  private bindEvents(): void {
    const canvas = this.canvas;

    canvas.addEventListener(
      'wheel',
      (e) => {
        if (!this.active || !this.grid) {
          return;
        }
        e.preventDefault();
        const centers = this.getCenters();
        if (!centers || this.width <= 0) {
          return;
        }
        const rect = canvas.getBoundingClientRect();
        const px = e.clientX - rect.left;
        const py = e.clientY - rect.top;
        const oldScale = this.scale;
        const factor = e.deltaY < 0 ? 1.15 : 1 / 1.15;
        const newScale = Math.min(MAX_SCALE, Math.max(MIN_SCALE, oldScale * factor));
        if (Math.abs(newScale - oldScale) < 1e-12) {
          return;
        }
        const worldH = centers.centerH + (px - this.width / 2 - this.panX) / oldScale;
        const worldZ = centers.centerZ - (py - this.height / 2 - this.panY) / oldScale;
        this.panX = px - this.width / 2 - (worldH - centers.centerH) * newScale;
        this.panY = py - this.height / 2 + (worldZ - centers.centerZ) * newScale;
        this.scale = newScale;
        this.userAdjusted = true;

        if (this.pickMode) {
          this.pointerX = px;
          this.pointerY = py;
          this.pointerValid = true;
          this.hoverSnap = this.findSnapAt(px, py);
        }

        this.render();
      },
      { passive: false },
    );

    canvas.addEventListener('pointerdown', (e) => {
      if (!this.active || !this.grid || e.button !== 0) {
        return;
      }

      if (this.pickMode) {
        const rect = canvas.getBoundingClientRect();
        this.pointerX = e.clientX - rect.left;
        this.pointerY = e.clientY - rect.top;
        this.pointerValid = true;
        this.hoverSnap = this.findSnapAt(this.pointerX, this.pointerY);
        this.handlePickClick();
        e.preventDefault();
        return;
      }

      this.dragging = true;
      this.userAdjusted = true;
      this.lastX = e.clientX;
      this.lastY = e.clientY;
      canvas.setPointerCapture(e.pointerId);
      canvas.classList.add('mv-grabbing');
      e.preventDefault();
    });

    canvas.addEventListener('pointermove', (e) => {
      if (this.pickMode && this.active) {
        const rect = canvas.getBoundingClientRect();
        this.pointerX = e.clientX - rect.left;
        this.pointerY = e.clientY - rect.top;
        this.pointerValid = true;
        this.hoverSnap = this.findSnapAt(this.pointerX, this.pointerY);
        this.render();
        return;
      }

      if (!this.dragging) {
        return;
      }
      const dx = e.clientX - this.lastX;
      const dy = e.clientY - this.lastY;
      this.lastX = e.clientX;
      this.lastY = e.clientY;
      this.panX += dx;
      this.panY += dy;
      this.render();
    });

    canvas.addEventListener('pointerleave', () => {
      if (!this.pickMode) {
        return;
      }
      this.pointerValid = false;
      this.hoverSnap = null;
      this.render();
    });

    window.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && this.pickMode) {
        e.preventDefault();
        this.cancelPickFromUser();
      }
    });

    const endDrag = (e: PointerEvent): void => {
      if (!this.dragging) {
        return;
      }
      this.dragging = false;
      try {
        canvas.releasePointerCapture(e.pointerId);
      } catch {
        // ignore
      }
      canvas.classList.remove('mv-grabbing');
    };
    canvas.addEventListener('pointerup', endDrag);
    canvas.addEventListener('pointercancel', endDrag);

    canvas.addEventListener('dblclick', (e) => {
      if (!this.active || !this.grid || this.pickMode) {
        return;
      }
      e.preventDefault();
      this.fit();
    });
  }

  private endDrag(): void {
    this.dragging = false;
    this.canvas.classList.remove('mv-grabbing');
  }

  private createDotPattern(): void {
    const tile = document.createElement('canvas');
    tile.width = 28;
    tile.height = 28;
    const g = tile.getContext('2d');
    if (!g) {
      return;
    }
    g.fillStyle = COLORS.dot;
    g.beginPath();
    g.arc(3, 3, 1, 0, Math.PI * 2);
    g.fill();
    this.dotPattern = this.ctx.createPattern(tile, 'repeat');
  }
}
