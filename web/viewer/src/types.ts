export interface ProfileDto {
  designation: string;
  depth: number;
  flangeWidth: number;
  webThickness: number;
  flangeThickness: number;
}

export interface AxisDto {
  label: string;
  pos: number;
}

export interface LevelDto {
  label: string;
  elevation: number;
}

export interface GridDto {
  xAxes: AxisDto[];
  yAxes: AxisDto[];
  levels: LevelDto[];
}

export interface ColumnDto {
  mark: string;
  x: number;
  y: number;
  base: number;
  top: number;
  profile: ProfileDto;
}

export interface BeamDto {
  mark: string;
  sx: number;
  sy: number;
  sz: number;
  ex: number;
  ey: number;
  ez: number;
  profile: ProfileDto;
}

export interface ModelDto {
  columns: ColumnDto[];
  beams: BeamDto[];
}

export type ActiveViewKind = 'plan' | 'levelPlan' | 'elevationX' | 'elevationY' | '3d';

export interface ActiveViewDto {
  kind: ActiveViewKind;
  axisLabel: string | null;
  axisPosition: number | null;
  depth: number | null;
}

export interface ViewerStateDto {
  grid: GridDto | null;
  model: ModelDto;
  activeView: ActiveViewDto;
  gridRevision: number;
  modelRevision: number;
}

export interface SnapSettings {
  intersect: boolean;
  midpoint: boolean;
  nearest: boolean;
  free: boolean;
  planeZ?: number;
}

export type SnapKind = 'intersect' | 'midpoint' | 'nearest' | 'free';

export interface SnapPoint3D {
  x: number;
  y: number;
  z: number;
  kind: SnapKind;
  label: string;
}
