import { Canvas2DView } from './draw2d';
import { Viewer3D } from './viewer3d';
import type { ActiveViewKind, SnapPoint3D, SnapSettings, ViewerStateDto } from './types';

interface DotNetReference {
  invokeMethodAsync(methodName: string, ...args: unknown[]): Promise<unknown>;
}

class MetalicaViewerController {
  private dotNetRef: DotNetReference | null = null;
  private lastState: ViewerStateDto | null = null;
  private host: HTMLElement | null = null;
  private root: HTMLDivElement | null = null;
  private canvas2d: HTMLCanvasElement | null = null;
  private canvas3d: HTMLCanvasElement | null = null;
  private pickCanvas3d: HTMLCanvasElement | null = null;
  private labelsLayer: HTMLDivElement | null = null;
  private empty3d: HTMLDivElement | null = null;
  private view2d: Canvas2DView | null = null;
  private view3d: Viewer3D | null = null;
  private resizeObserver: ResizeObserver | null = null;
  private initialized = false;
  private activeKind: ActiveViewKind = 'plan';
  private pickViewKind: ActiveViewKind | null = null;

  private ensureInitialized(): boolean {
    const host = document.getElementById('viewer-host');
    if (!host) {
      return false;
    }
    if (this.initialized && this.host === host && this.root?.isConnected) {
      return true;
    }

    this.host = host;
    host.innerHTML = '';

    const root = document.createElement('div');
    root.className = 'mv-root mv-mode-2d';

    const canvas2d = document.createElement('canvas');
    canvas2d.className = 'mv-canvas mv-canvas-2d';

    const canvas3d = document.createElement('canvas');
    canvas3d.className = 'mv-canvas mv-canvas-3d';

    const pickCanvas = document.createElement('canvas');
    pickCanvas.className = 'mv-canvas-3d-pick';

    const labels = document.createElement('div');
    labels.className = 'mv-labels-layer';
    labels.style.display = 'none';

    const empty = document.createElement('div');
    empty.className = 'mv-empty3d';
    empty.style.display = 'none';
    empty.innerHTML =
      '<div class="mv-empty-icon"><svg viewBox="0 0 76 76" width="76" height="76">' +
      '<rect x="1" y="1" width="74" height="74" rx="14" fill="#121A24" stroke="#273648" stroke-width="1.2"/>' +
      '<path d="M38 17 L57 28 L38 39 L19 28 Z M19 28 V48 L38 60 L57 48 V28 M38 39 V60" ' +
      'fill="none" stroke="#3B526D" stroke-width="1.4"/></svg></div>' +
      '<div class="mv-empty-title">Nenhuma grade gerada</div>' +
      '<div class="mv-empty-sub">Gere a grade no painel ao lado para visualizá-la em 3D.</div>';

    root.appendChild(canvas2d);
    root.appendChild(canvas3d);
    root.appendChild(pickCanvas);
    root.appendChild(labels);
    root.appendChild(empty);
    host.appendChild(root);

    this.root = root;
    this.canvas2d = canvas2d;
    this.canvas3d = canvas3d;
    this.pickCanvas3d = pickCanvas;
    this.labelsLayer = labels;
    this.empty3d = empty;

    this.view2d = new Canvas2DView(canvas2d);
    this.view3d = new Viewer3D(canvas3d, labels, pickCanvas);

    const startHandler = (snap: SnapPoint3D): void => {
      void this.invokeDotNet('OnBeamPickStartChosen', snap.x, snap.y, snap.z);
    };
    const completeHandler = (start: SnapPoint3D, end: SnapPoint3D): void => {
      void this.invokeDotNet('OnBeamPickedFromViewer', start.x, start.y, start.z, end.x, end.y, end.z);
    };
    const cancelHandler = (): void => {
      void this.invokeDotNet('OnBeamPickCancelledFromViewer');
    };

    this.view2d.onBeamPickStart = startHandler;
    this.view2d.onBeamPickComplete = completeHandler;
    this.view2d.onBeamPickCancel = cancelHandler;
    this.view3d.onBeamPickStart = startHandler;
    this.view3d.onBeamPickComplete = completeHandler;
    this.view3d.onBeamPickCancel = cancelHandler;

    this.resizeObserver?.disconnect();
    this.resizeObserver = new ResizeObserver(() => {
      this.view2d?.render();
      this.view3d?.resize();
    });
    this.resizeObserver.observe(root);

    this.initialized = true;
    return true;
  }

  setDotNetRef(ref: DotNetReference | null): void {
    this.dotNetRef = ref;
  }

  private cancelPickInViewer(): void {
    this.view2d?.setBeamPickActive(false, null);
    this.view3d?.setBeamPickActive(false, null);
    this.pickViewKind = null;
  }

  startBeamPick(settings: SnapSettings): boolean {
    if (!this.ensureInitialized() || !this.lastState || !this.view2d || !this.view3d) {
      return false;
    }
    const kind = this.lastState.activeView.kind;
    if (!this.lastState.grid) {
      return false;
    }

    if (kind === '3d') {
      this.view2d.setBeamPickActive(false, settings, 0);
      this.view3d.setBeamPickActive(true, settings);
    } else {
      this.view3d.setBeamPickActive(false, settings);
      this.view2d.setBeamPickActive(true, settings, settings.planeZ ?? 0);
    }
    this.pickViewKind = kind;
    return true;
  }

  cancelBeamPick(): void {
    this.cancelPickInViewer();
  }

  updateBeamPickSettings(settings: SnapSettings): void {
    if (this.pickViewKind === '3d') {
      this.view3d?.updatePickSettings(settings);
    } else if (this.pickViewKind !== null) {
      this.view2d?.updatePickSettings(settings, settings.planeZ ?? 0);
    }
  }

  resetCurrentBeamPick(): void {
    if (this.pickViewKind === '3d') {
      this.view3d?.resetCurrentPick();
    } else {
      this.view2d?.resetCurrentPick();
    }
  }

  private async invokeDotNet(method: string, ...args: unknown[]): Promise<void> {
    if (!this.dotNetRef) {
      return;
    }
    try {
      await this.dotNetRef.invokeMethodAsync(method, ...args);
    } catch {
      // O circuito Blazor pode ter sido encerrado; ignora.
    }
  }

  update(state: ViewerStateDto): void {
    if (!this.ensureInitialized() || !this.root || !this.view2d || !this.view3d || !this.empty3d || !this.labelsLayer) {
      return;
    }

    this.lastState = state;
    this.activeKind = state.activeView.kind;

    if (this.pickViewKind !== null && this.pickViewKind !== this.activeKind) {
      this.cancelPickInViewer();
    }

    const is3d = this.activeKind === '3d';
    const hasGrid = !!state.grid;

    this.root.classList.toggle('mv-mode-3d', is3d);
    this.root.classList.toggle('mv-mode-2d', !is3d);
    this.empty3d.style.display = is3d && !hasGrid ? 'flex' : 'none';

    if (is3d) {
      this.view2d.setActive(false);
      this.labelsLayer.style.display = hasGrid ? 'block' : 'none';
      this.view3d.setActive(true);
      this.view3d.update(state);
    } else {
      this.view3d.setActive(false);
      this.labelsLayer.style.display = 'none';
      this.view2d.setActive(true);
      this.view2d.update(state);
    }
  }

  fitActive(): void {
    if (this.activeKind === '3d') {
      this.view3d?.fit();
    } else {
      this.view2d?.fit();
    }
  }

  loadSnapSettings(): SnapSettings | null {
    try {
      const raw = window.localStorage.getItem('metalicaBim.snapSettings.v1');
      if (!raw) {
        return null;
      }
      const parsed = JSON.parse(raw) as Partial<SnapSettings> | null;
      if (!parsed || typeof parsed !== 'object') {
        return null;
      }
      return {
        intersect: !!parsed.intersect,
        midpoint: !!parsed.midpoint,
        nearest: !!parsed.nearest,
        free: !!parsed.free,
      };
    } catch {
      return null;
    }
  }

  saveSnapSettings(settings: SnapSettings): void {
    try {
      window.localStorage.setItem(
        'metalicaBim.snapSettings.v1',
        JSON.stringify({
          intersect: !!settings.intersect,
          midpoint: !!settings.midpoint,
          nearest: !!settings.nearest,
          free: !!settings.free,
        }),
      );
    } catch {
      // localStorage indisponível; as preferências continuam em memória no circuito.
    }
  }
}

declare global {
  interface Window {
    metalicaViewer?: {
      update: (state: ViewerStateDto) => void;
      fitActive: () => void;
      setDotNetRef: (ref: DotNetReference | null) => void;
      startBeamPick: (settings: SnapSettings) => boolean;
      cancelBeamPick: () => void;
      updateBeamPickSettings: (settings: SnapSettings) => void;
      resetCurrentBeamPick: () => void;
      loadSnapSettings: () => SnapSettings | null;
      saveSnapSettings: (settings: SnapSettings) => void;
    };
  }
}

const controller = new MetalicaViewerController();
window.metalicaViewer = {
  update: (state: ViewerStateDto) => controller.update(state),
  fitActive: () => controller.fitActive(),
  setDotNetRef: (ref: DotNetReference | null) => controller.setDotNetRef(ref),
  startBeamPick: (settings: SnapSettings) => controller.startBeamPick(settings),
  cancelBeamPick: () => controller.cancelBeamPick(),
  updateBeamPickSettings: (settings: SnapSettings) => controller.updateBeamPickSettings(settings),
  resetCurrentBeamPick: () => controller.resetCurrentBeamPick(),
  loadSnapSettings: () => controller.loadSnapSettings(),
  saveSnapSettings: (settings: SnapSettings) => controller.saveSnapSettings(settings),
};
