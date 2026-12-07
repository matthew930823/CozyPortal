export type ThemeMode = 'Auto' | 'Day' | 'Sunset' | 'Night';
export type ResolvedTheme = 'Day' | 'Sunset' | 'Night';
export type TaskbarMode = 'Normal' | 'AutoHide' | 'Hidden';

export interface PinnedAppItem {
  id: string;
  title: string;
  targetPath: string;
}

export interface StickyNoteItem {
  id: string;
  text: string;
  color: string;
  tiltDeg: number;
}

export interface BookshelfPlacement {
  shelfIndex: number;
  orderIndex: number;
}

export interface SearchEntry {
  id: string;
  title: string;
  subtitle: string;
  targetPath: string;
  kind: string;
}

export interface DockWindowOption {
  handle: number;
  title: string;
  processName: string;
}

export interface DockWindowPickerPayload {
  appId: string;
  appTitle: string;
  targetPath: string;
  windows: DockWindowOption[];
}

export interface NormalizedRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface RoomFileItem {
  fullPath: string;
  fileName: string;
  displayTitle: string;
  extension: string;
  category: 'Document' | 'Image' | 'Video' | 'Audio' | 'Archive' | 'Note' | 'Folder' | 'Other';
  sizeBytes: number;
  lastModifiedUtc: string;
  spineColor: string;
  tiltDeg: number;
  heightRatio: number;
}

export interface ZoneSnapshot {
  zoneId: string;
  displayName: string;
  hintText: string;
  folderPath: string;
  isTrash: boolean;
  totalCount: number;
  overflowCount: number;
  items: RoomFileItem[];
}

export interface PomodoroState {
  isRunning: boolean;
  isBreak: boolean;
  totalSeconds: number;
  remainingSeconds: number;
  progress: number;
}

export interface SkinManifest {
  id: string;
  name: string;
  author: string;
  backgroundImage?: string | null;
  nightOverlayImage?: string | null;
  trashFrontImage?: string | null;
  accentDay?: string | null;
  accentNight?: string | null;
  zoneHitboxes?: Record<string, NormalizedRect> | null;
}

export interface RoomConfig {
  workspaceRoot: string;
  themeMode: ThemeMode;
  hotkeyMode: string;
  taskbarMode: TaskbarMode;
  showAppDock: boolean;
  soundEnabled: boolean;
  ambientRainEnabled: boolean;
  autoStartWithWindows: boolean;
  activeSkin: string;
  stickyNoteText: string;
  stickyNotes: StickyNoteItem[];
  bookshelfLayout: Record<string, BookshelfPlacement>;
  pinnedApps: PinnedAppItem[];
}

export interface RoomStateSnapshot {
  config: RoomConfig;
  resolvedTheme: ResolvedTheme;
  zones: ZoneSnapshot[];
  pomodoro: PomodoroState;
  canUndo: boolean;
  lastUndoDescription?: string | null;
  skins: SkinManifest[];
}

export interface DropFxPayload {
  zoneId: string;
  effectType: 'shelve' | 'pin' | 'inbox' | 'trash';
  fileNames: string[];
  origin: 'room' | 'wheel' | 'peek' | 'tool';
}

export type HostInboundMessage =
  | { type: 'room:state-updated'; payload: RoomStateSnapshot }
  | { type: 'room:drop-fx'; payload: DropFxPayload }
  | { type: 'room:pomodoro-tick'; payload: PomodoroState }
  | { type: 'room:installed-apps'; payload: SearchEntry[] }
  | { type: 'room:dock-window-picker'; payload: DockWindowPickerPayload }
  | { type: 'room:dock-counts'; payload: Record<string, number> }
  | { type: 'room:toast'; payload: { text: string; kind?: 'info' | 'success' | 'warn' } };
