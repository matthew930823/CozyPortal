import type { HostInboundMessage, NormalizedRect, RoomStateSnapshot } from '../types';

interface WebView2Bridge {
  postMessage(message: unknown): void;
  postMessageWithAdditionalObjects(message: unknown, additionalObjects: ArrayLike<unknown>): void;
  addEventListener(type: 'message', listener: (ev: { data: unknown }) => void): void;
  removeEventListener(type: 'message', listener: (ev: { data: unknown }) => void): void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Bridge;
    };
  }
}

export const isHostedInWebView2 = (): boolean => Boolean(window.chrome?.webview);

export function sendToHost(type: string, payload?: unknown): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  wv.postMessage(JSON.stringify({ type, payload }));
}

export function sendFileDropToHost(zoneId: string, files: FileList): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  const arr = Array.from(files);
  wv.postMessageWithAdditionalObjects(
    JSON.stringify({ type: 'room:drop', payload: { zoneId } }),
    arr
  );
}

export function sendPinAppsToHost(files: FileList): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  const arr = Array.from(files);
  wv.postMessageWithAdditionalObjects(
    JSON.stringify({ type: 'room:pin-apps', payload: {} }),
    arr
  );
}

export function reportHitboxesToHost(hitboxes: Record<string, NormalizedRect>): void {
  sendToHost('room:report-hitboxes', hitboxes);
}

export function subscribeHostMessages(handler: (msg: HostInboundMessage) => void): () => void {
  const wv = window.chrome?.webview;
  if (!wv) return () => {};

  const listener = (ev: { data: unknown }) => {
    try {
      const parsed = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data;
      if (parsed && typeof parsed === 'object' && 'type' in parsed) {
        handler(parsed as HostInboundMessage);
      }
    } catch {
      // Ignore malformed payload
    }
  };

  wv.addEventListener('message', listener);
  return () => wv.removeEventListener('message', listener);
}

export function getThumbnailUrl(fullPath: string): string {
  if (!isHostedInWebView2()) return '';
  return `https://api.room.local/api/thumb?path=${encodeURIComponent(fullPath)}`;
}

export function getAppIconUrl(fullPath: string): string {
  if (!isHostedInWebView2()) return '';
  return `https://api.room.local/api/icon?path=${encodeURIComponent(fullPath)}`;
}

export function getWindowThumbnailUrl(handle: number, nonce: number): string {
  if (!isHostedInWebView2()) return '';
  return `https://api.room.local/api/winthumb?hwnd=${handle}&t=${nonce}`;
}

export function getSkinAssetUrl(skinId: string, fileName: string): string {
  if (!isHostedInWebView2()) return '';
  return `https://api.room.local/api/skin?id=${encodeURIComponent(skinId)}&file=${encodeURIComponent(fileName)}`;
}

export function createDemoState(): RoomStateSnapshot {
  return {
    config: {
      workspaceRoot: 'C:\\Users\\Demo\\CozyPortal',
      themeMode: 'Day',
      hotkeyMode: 'AltSpace',
      taskbarMode: 'Normal',
      showAppDock: true,
      soundEnabled: true,
      ambientRainEnabled: false,
      autoStartWithWindows: false,
      activeSkin: 'default',
      stickyNoteText: 'drink water ♡',
      stickyNotes: [{ id: 'note-default', text: 'drink water ♡', color: '#FFF19E', tiltDeg: -2.8 }],
      bookshelfLayout: {},
      pinnedApps: [],
    },
    resolvedTheme: 'Day',
    canUndo: false,
    lastUndoDescription: null,
    pomodoro: {
      isRunning: false,
      isBreak: false,
      totalSeconds: 1500,
      remainingSeconds: 1500,
      progress: 0,
    },
    skins: [
      { id: 'default', name: 'Cozy Studio (Built-in)', author: 'CozyPortal' },
    ],
    zones: [
      {
        zoneId: 'bookshelf',
        displayName: 'Bookshelf',
        hintText: 'drop documents to shelve them',
        folderPath: 'C:\\Users\\Demo\\CozyPortal\\Bookshelf',
        isTrash: false,
        totalCount: 6,
        overflowCount: 0,
        items: [
          { fullPath: 'a', fileName: 'Design_Brief.pdf', displayTitle: 'Design Brief', extension: '.pdf', category: 'Document', sizeBytes: 12000, lastModifiedUtc: '', spineColor: '#C86D51', tiltDeg: -1, heightRatio: 0.96 },
          { fullPath: 'b', fileName: 'Project_Alpha.docx', displayTitle: 'Project Alpha', extension: '.docx', category: 'Document', sizeBytes: 8000, lastModifiedUtc: '', spineColor: '#5E8B7E', tiltDeg: 0, heightRatio: 0.88 },
          { fullPath: 'c', fileName: 'Meeting_Notes.md', displayTitle: 'Meeting Notes', extension: '.md', category: 'Note', sizeBytes: 2400, lastModifiedUtc: '', spineColor: '#D4A359', tiltDeg: 1, heightRatio: 0.82 },
          { fullPath: 'd', fileName: 'Budget_2026.xlsx', displayTitle: 'Budget 2026', extension: '.xlsx', category: 'Document', sizeBytes: 19000, lastModifiedUtc: '', spineColor: '#4E7A96', tiltDeg: 0, heightRatio: 0.92 },
          { fullPath: 'e', fileName: 'Shader_Ideas.txt', displayTitle: 'Shader Ideas', extension: '.txt', category: 'Note', sizeBytes: 1100, lastModifiedUtc: '', spineColor: '#7D6B91', tiltDeg: -1, heightRatio: 0.78 },
          { fullPath: 'f', fileName: 'Storyboards.zip', displayTitle: 'Storyboards', extension: '.zip', category: 'Archive', sizeBytes: 98000, lastModifiedUtc: '', spineColor: '#B95C6E', tiltDeg: 0, heightRatio: 0.95 },
        ],
      },
      {
        zoneId: 'corkboard',
        displayName: 'Corkboard',
        hintText: 'drop photos & notes to pin',
        folderPath: 'C:\\Users\\Demo\\CozyPortal\\Corkboard',
        isTrash: false,
        totalCount: 2,
        overflowCount: 0,
        items: [
          { fullPath: 'p1', fileName: 'Color_Palette.png', displayTitle: 'Color Palette', extension: '.png', category: 'Image', sizeBytes: 42000, lastModifiedUtc: '', spineColor: '#C86D51', tiltDeg: -3.5, heightRatio: 1 },
          { fullPath: 'p2', fileName: 'Moodboard_Ref.jpg', displayTitle: 'Moodboard Ref', extension: '.jpg', category: 'Image', sizeBytes: 51000, lastModifiedUtc: '', spineColor: '#5E8B7E', tiltDeg: 2.8, heightRatio: 1 },
        ],
      },
      {
        zoneId: 'inbox',
        displayName: 'Inbox',
        hintText: 'to deal with',
        folderPath: 'C:\\Users\\Demo\\CozyPortal\\Inbox',
        isTrash: false,
        totalCount: 2,
        overflowCount: 0,
        items: [
          { fullPath: 'i1', fileName: 'Invoice_Dec.pdf', displayTitle: 'Invoice Dec', extension: '.pdf', category: 'Document', sizeBytes: 15000, lastModifiedUtc: '', spineColor: '#8D7B68', tiltDeg: 0, heightRatio: 0.85 },
          { fullPath: 'i2', fileName: 'Voice_Memo.mp3', displayTitle: 'Voice Memo', extension: '.mp3', category: 'Audio', sizeBytes: 30000, lastModifiedUtc: '', spineColor: '#5A6E8C', tiltDeg: 0, heightRatio: 0.8 },
        ],
      },
      {
        zoneId: 'trash',
        displayName: 'Trash',
        hintText: 'drop to toss into Recycle Bin',
        folderPath: '',
        isTrash: true,
        totalCount: 0,
        overflowCount: 0,
        items: [],
      },
    ],
  };
}
