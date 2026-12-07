import React, { useEffect, useMemo, useRef, useState } from 'react';
import type {
  BookshelfPlacement,
  DropFxPayload,
  NormalizedRect,
  RoomFileItem,
  RoomStateSnapshot,
  StickyNoteItem,
  ZoneSnapshot,
} from '../types';
import {
  getAppIconUrl,
  getSkinAssetUrl,
  getThumbnailUrl,
  reportHitboxesToHost,
  sendFileDropToHost,
  sendToHost,
} from '../bridge/hostBridge';
import { cozySounds } from '../audio/cozySounds';
import { IconClose, IconFile, IconFolder, IconPlus, IconTrash } from './RoomIcons';
import { WallClockCalendar } from './WallClockCalendar';

interface CozyRoomProps {
  state: RoomStateSnapshot;
  activeFx: (DropFxPayload & { key: number }) | null;
  onLocalThemeCycle: () => void;
  onLocalStickyChange: (text: string) => void;
}

const PIN_COLORS = ['#D96E54', '#5F8B79', '#DEB148', '#6B82B8', '#C96D84'];
const NOTE_PALETTE = ['#FFF19E', '#FFD6BA', '#CDE9D6', '#E4D6F6', '#D1E9FA'];
const BOOK_DRAG_MIME = 'application/x-cozy-book';

function formatSize(bytes: number): string {
  if (bytes <= 0) return 'Folder';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export const CozyRoom: React.FC<CozyRoomProps> = ({
  state,
  activeFx,
  onLocalThemeCycle,
}) => {
  const [dragZone, setDragZone] = useState<string | null>(null);
  const [globalDragging, setGlobalDragging] = useState(false);
  const [catHearts, setCatHearts] = useState<number[]>([]);
  const [paperBallKey, setPaperBallKey] = useState(0);
  const [openDrawerZoneId, setOpenDrawerZoneId] = useState<string | null>(null);
  const [drawerQuery, setDrawerQuery] = useState('');

  // Multi-sticky editing state
  const [editingNoteId, setEditingNoteId] = useState<string | null>(null);
  const [noteDraft, setNoteDraft] = useState('');

  // Draggable 4-bay bookshelf state
  const [draggingBook, setDraggingBook] = useState<RoomFileItem | null>(null);
  const [hoverShelfBay, setHoverShelfBay] = useState<number | null>(null);
  const [hoverBookSlot, setHoverBookSlot] = useState<{ fileName: string; side: 'before' | 'after' } | null>(null);

  const dragCounterRef = useRef(0);
  const bookshelfRef = useRef<HTMLDivElement>(null);
  const corkboardRef = useRef<HTMLDivElement>(null);
  const inboxRef = useRef<HTMLDivElement>(null);
  const trashRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        if (openDrawerZoneId) setOpenDrawerZoneId(null);
        if (editingNoteId) setEditingNoteId(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [openDrawerZoneId, editingNoteId]);

  useEffect(() => {
    if (!activeFx) return;
    if (activeFx.effectType === 'trash') {
      setPaperBallKey(activeFx.key);
      cozySounds.playTrash();
    } else if (activeFx.effectType === 'shelve') {
      cozySounds.playShelve();
    } else if (activeFx.effectType === 'pin') {
      cozySounds.playPin();
    } else if (activeFx.effectType === 'inbox') {
      cozySounds.playInbox();
    }
  }, [activeFx]);

  // Report exact screen-normalized bounding boxes to C# so Peek Portal aligns perfectly
  useEffect(() => {
    const publishHitboxes = () => {
      const w = window.innerWidth || 1;
      const h = window.innerHeight || 1;
      const refs: [string, HTMLDivElement | null][] = [
        ['bookshelf', bookshelfRef.current],
        ['corkboard', corkboardRef.current],
        ['inbox', inboxRef.current],
        ['trash', trashRef.current],
      ];
      const map: Record<string, NormalizedRect> = {};
      for (const [id, el] of refs) {
        if (!el) continue;
        const r = el.getBoundingClientRect();
        map[id] = { x: r.left / w, y: r.top / h, width: r.width / w, height: r.height / h };
      }
      reportHitboxesToHost(map);
    };
    publishHitboxes();
    window.addEventListener('resize', publishHitboxes);
    return () => window.removeEventListener('resize', publishHitboxes);
  }, []);

  const zonesById = useMemo(() => {
    const map = new Map<string, ZoneSnapshot>();
    for (const z of state.zones) map.set(z.zoneId.toLowerCase(), z);
    return map;
  }, [state.zones]);

  const bookshelf = zonesById.get('bookshelf');
  const corkboard = zonesById.get('corkboard');
  const inbox = zonesById.get('inbox');
  const trash = zonesById.get('trash');
  const drawerZone = openDrawerZoneId ? zonesById.get(openDrawerZoneId) : null;

  const activeSkin = useMemo(
    () => state.skins.find((s) => s.id === state.config.activeSkin) ?? null,
    [state.skins, state.config.activeSkin]
  );

  // Sticky notes list (backwards-compatible fallback)
  const stickyNotes: StickyNoteItem[] = useMemo(() => {
    if (state.config.stickyNotes && state.config.stickyNotes.length > 0) {
      return state.config.stickyNotes;
    }
    if (state.config.stickyNoteText) {
      return [{ id: 'note-default', text: state.config.stickyNoteText, color: '#FFF19E', tiltDeg: -2.8 }];
    }
    return [];
  }, [state.config.stickyNotes, state.config.stickyNoteText]);

  // Distribute books across 4 shelves respecting user's custom BookshelfLayout placements!
  const shelfBays: RoomFileItem[][] = useMemo(() => {
    const bays: RoomFileItem[][] = [[], [], [], []];
    const items = bookshelf?.items ?? [];
    const layoutMap = new Map<string, BookshelfPlacement>();
    if (state.config.bookshelfLayout) {
      for (const [k, v] of Object.entries(state.config.bookshelfLayout)) {
        layoutMap.set(k.toLowerCase(), v);
      }
    }

    const placed: { item: RoomFileItem; shelf: number; order: number }[] = [];
    const unplaced: RoomFileItem[] = [];

    for (const item of items) {
      const p = layoutMap.get(item.fileName.toLowerCase());
      if (p && p.shelfIndex >= 0 && p.shelfIndex < 4) {
        placed.push({ item, shelf: p.shelfIndex, order: p.orderIndex });
      } else {
        unplaced.push(item);
      }
    }

    placed.sort((a, b) => a.order - b.order);
    for (const entry of placed) {
      bays[entry.shelf].push(entry.item);
    }

    // Auto-place newly added books into the first shelf with room (< 6 books)
    for (const item of unplaced) {
      const targetIdx = bays.findIndex((b) => b.length < 6);
      bays[targetIdx >= 0 ? targetIdx : 3].push(item);
    }

    return bays;
  }, [bookshelf, state.config.bookshelfLayout]);

  const commitBookshelfMove = (
    movedFileName: string,
    targetShelf: number,
    anchorFileName?: string,
    side: 'before' | 'after' = 'after'
  ) => {
    const nextBays = shelfBays.map((bay) => [...bay]);
    let movedItem: RoomFileItem | null = null;

    for (const bay of nextBays) {
      const idx = bay.findIndex((i) => i.fileName.toLowerCase() === movedFileName.toLowerCase());
      if (idx >= 0) {
        movedItem = bay.splice(idx, 1)[0];
        break;
      }
    }
    if (!movedItem) return;

    const destBay = nextBays[Math.max(0, Math.min(3, targetShelf))];
    if (anchorFileName) {
      const anchorIdx = destBay.findIndex((i) => i.fileName.toLowerCase() === anchorFileName.toLowerCase());
      if (anchorIdx >= 0) {
        destBay.splice(side === 'before' ? anchorIdx : anchorIdx + 1, 0, movedItem);
      } else {
        destBay.push(movedItem);
      }
    } else {
      destBay.push(movedItem);
    }

    const newLayout: Record<string, BookshelfPlacement> = {};
    nextBays.forEach((bay, shelfIdx) => {
      bay.forEach((book, orderIdx) => {
        newLayout[book.fileName] = { shelfIndex: shelfIdx, orderIndex: orderIdx };
      });
    });

    cozySounds.playShelve();
    sendToHost('room:save-bookshelf-layout', newLayout);
  };

  const clearBookDragState = () => {
    setDraggingBook(null);
    setHoverShelfBay(null);
    setHoverBookSlot(null);
  };

  const isInternalBookDrag = (e: React.DragEvent): boolean =>
    Boolean(draggingBook) || Array.from(e.dataTransfer.types || []).includes(BOOK_DRAG_MIME);

  const makeDropHandlers = (zoneId: string) => ({
    onDragEnter: (e: React.DragEvent) => {
      e.preventDefault();
      e.stopPropagation();
      if (isInternalBookDrag(e) && zoneId !== 'trash') return;
      setDragZone(zoneId);
    },
    onDragOver: (e: React.DragEvent) => {
      e.preventDefault();
      e.stopPropagation();
      e.dataTransfer.dropEffect = 'move';
      if (isInternalBookDrag(e) && zoneId !== 'trash') return;
      if (dragZone !== zoneId) setDragZone(zoneId);
    },
    onDragLeave: (e: React.DragEvent) => {
      e.preventDefault();
      if (!e.currentTarget.contains(e.relatedTarget as Node)) {
        setDragZone((cur) => (cur === zoneId ? null : cur));
      }
    },
    onDrop: (e: React.DragEvent) => {
      e.preventDefault();
      e.stopPropagation();
      dragCounterRef.current = 0;
      setGlobalDragging(false);
      setDragZone(null);

      // Dragging an internal book straight into the Trash bin!
      if (zoneId === 'trash' && draggingBook) {
        sendToHost('room:trash-file', { path: draggingBook.fullPath });
        clearBookDragState();
        return;
      }

      if (isInternalBookDrag(e)) {
        clearBookDragState();
        return;
      }

      if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
        sendFileDropToHost(zoneId, e.dataTransfer.files);
      }
    },
  });

  const handleOpenFile = (e: React.MouseEvent, item: RoomFileItem) => {
    e.stopPropagation();
    sendToHost('room:open-file', { path: item.fullPath });
  };

  const handleMiddleClickFile = (e: React.MouseEvent, item: RoomFileItem) => {
    if (e.button === 1) {
      e.preventDefault();
      e.stopPropagation();
      sendToHost('room:open-file-new', { path: item.fullPath });
    }
  };

  const handleOpenDrawer = (zoneId: string) => {
    setDrawerQuery('');
    setOpenDrawerZoneId(zoneId);
  };

  const handleCatClick = (e: React.MouseEvent) => {
    e.stopPropagation();
    cozySounds.playCatPurr();
    const id = Date.now();
    setCatHearts((prev) => [...prev.slice(-3), id]);
    window.setTimeout(() => setCatHearts((prev) => prev.filter((x) => x !== id)), 1180);
  };

  const handleLampClick = () => {
    cozySounds.playLampSwitch();
    onLocalThemeCycle();
    sendToHost('room:cycle-theme');
  };

  const handleAddSticky = (e: React.MouseEvent) => {
    e.stopPropagation();
    cozySounds.playPin();
    const nextColor = NOTE_PALETTE[stickyNotes.length % NOTE_PALETTE.length];
    sendToHost('room:add-sticky', { text: '點此輸入筆記...', color: nextColor });
  };

  const handleCycleNoteColor = (e: React.MouseEvent, note: StickyNoteItem) => {
    e.stopPropagation();
    const curIdx = NOTE_PALETTE.findIndex((c) => c.toLowerCase() === note.color.toLowerCase());
    const nextColor = NOTE_PALETTE[(curIdx + 1) % NOTE_PALETTE.length];
    sendToHost('room:edit-sticky', { id: note.id, color: nextColor });
  };

  const handleDeleteNote = (e: React.MouseEvent, noteId: string) => {
    e.stopPropagation();
    if (editingNoteId === noteId) setEditingNoteId(null);
    sendToHost('room:delete-sticky', { id: noteId });
  };

  const startEditingNote = (e: React.MouseEvent, note: StickyNoteItem) => {
    e.stopPropagation();
    setEditingNoteId(note.id);
    setNoteDraft(note.text === '點此輸入筆記...' ? '' : note.text);
  };

  const commitNoteEdit = (noteId: string) => {
    setEditingNoteId(null);
    sendToHost('room:edit-sticky', { id: noteId, text: noteDraft.trim() || '空白紙條' });
  };

  const daySrc = activeSkin?.backgroundImage
    ? getSkinAssetUrl(activeSkin.id, activeSkin.backgroundImage)
    : './art/studio_day.jpg';
  const nightSrc = activeSkin?.nightOverlayImage
    ? getSkinAssetUrl(activeSkin.id, activeSkin.nightOverlayImage)
    : './art/studio_night.jpg';

  const filteredDrawerItems = useMemo(() => {
    if (!drawerZone) return [];
    const q = drawerQuery.trim().toLowerCase();
    if (!q) return drawerZone.items;
    return drawerZone.items.filter((i) => i.fileName.toLowerCase().includes(q));
  }, [drawerZone, drawerQuery]);

  return (
    <div
      className={`room-root ${globalDragging ? 'global-dragging' : ''} ${draggingBook ? 'book-reordering' : ''}`}
      data-theme={state.resolvedTheme}
      onDragEnter={(e) => {
        e.preventDefault();
        if (isInternalBookDrag(e)) return;
        dragCounterRef.current += 1;
        setGlobalDragging(true);
      }}
      onDragOver={(e) => e.preventDefault()}
      onDragLeave={() => {
        if (draggingBook) return;
        dragCounterRef.current = Math.max(0, dragCounterRef.current - 1);
        if (dragCounterRef.current === 0) setGlobalDragging(false);
      }}
      onDrop={(e) => {
        e.preventDefault();
        dragCounterRef.current = 0;
        setGlobalDragging(false);
        setDragZone(null);
        clearBookDragState();
      }}
    >
      <div className="room-stage">
        {/* Hand-painted Editorial Gouache Studio Day & Night Crossfade Layers */}
        <img className="art-layer art-day" src={daySrc} alt="" decoding="async" />
        <img className="art-layer art-night" src={nightSrc} alt="" decoding="async" />

        {/* Optional delicate window rain streaks */}
        {state.config.ambientRainEnabled && (
          <div className="window-rain-layer">
            {Array.from({ length: 16 }).map((_, idx) => (
              <div
                key={idx}
                className="rain-streak"
                style={{
                  left: `${(idx * 6.5) % 100}%`,
                  animationDelay: `${(idx * 0.16) % 0.85}s`,
                  animationDuration: `${0.7 + (idx % 4) * 0.14}s`,
                }}
              />
            ))}
          </div>
        )}

        {/* ==================== 1. DRAGGABLE 4-BAY BOOKSHELF ==================== */}
        <div
          ref={bookshelfRef}
          className={`drop-zone bookshelf-zone ${dragZone === 'bookshelf' ? 'drag-active' : ''} ${
            activeFx?.zoneId === 'bookshelf' ? 'fx-pulse' : ''
          }`}
          onClick={() => handleOpenDrawer('bookshelf')}
          {...makeDropHandlers('bookshelf')}
        >
          <div className="zone-pill">
            <strong>Bookshelf</strong> ·{' '}
            {draggingBook
              ? '拖曳到任一層書架放開以調整位置'
              : bookshelf && bookshelf.totalCount > 0
              ? `${bookshelf.totalCount} shelved · 拖書本可換層排序`
              : 'drop documents to shelve'}
          </div>
          {activeFx?.zoneId === 'bookshelf' && <div key={activeFx.key} className="fx-ring" />}

          {shelfBays.map((bayItems, bayIdx) => (
            <div
              key={bayIdx}
              className={`shelf-bay shelf-bay-${bayIdx} ${
                draggingBook && hoverShelfBay === bayIdx ? 'bay-drop-target' : ''
              }`}
              onDragOver={(e) => {
                if (!isInternalBookDrag(e)) return;
                e.preventDefault();
                e.stopPropagation();
                e.dataTransfer.dropEffect = 'move';
                if (hoverShelfBay !== bayIdx) setHoverShelfBay(bayIdx);
              }}
              onDragLeave={(e) => {
                if (!e.currentTarget.contains(e.relatedTarget as Node)) {
                  setHoverShelfBay((cur) => (cur === bayIdx ? null : cur));
                }
              }}
              onDrop={(e) => {
                if (!isInternalBookDrag(e)) return;
                e.preventDefault();
                e.stopPropagation();
                const movedName = draggingBook?.fileName || e.dataTransfer.getData(BOOK_DRAG_MIME);
                if (movedName) {
                  commitBookshelfMove(movedName, bayIdx);
                }
                clearBookDragState();
              }}
            >
              {bayItems.map((item) => {
                const isBeingDragged = draggingBook?.fileName === item.fileName;
                const slotIndicator =
                  hoverBookSlot?.fileName === item.fileName && !isBeingDragged ? hoverBookSlot.side : null;

                return (
                  <div
                    key={item.fullPath}
                    draggable
                    className={`hand-book ${isBeingDragged ? 'is-dragging' : ''} ${
                      slotIndicator === 'before' ? 'drop-before' : slotIndicator === 'after' ? 'drop-after' : ''
                    }`}
                    title={`${item.fileName}（左鍵開啟/切換 · 拖曳換層排序）`}
                    onClick={(e) => handleOpenFile(e, item)}
                    onAuxClick={(e) => handleMiddleClickFile(e, item)}
                    onDragStart={(e) => {
                      e.stopPropagation();
                      e.dataTransfer.setData(BOOK_DRAG_MIME, item.fileName);
                      e.dataTransfer.effectAllowed = 'move';
                      setDraggingBook(item);
                    }}
                    onDragEnd={() => clearBookDragState()}
                    onDragOver={(e) => {
                      if (!isInternalBookDrag(e)) return;
                      e.preventDefault();
                      e.stopPropagation();
                      const rect = e.currentTarget.getBoundingClientRect();
                      const side: 'before' | 'after' = e.clientX < rect.left + rect.width / 2 ? 'before' : 'after';
                      setHoverShelfBay(bayIdx);
                      setHoverBookSlot({ fileName: item.fileName, side });
                    }}
                    onDrop={(e) => {
                      if (!isInternalBookDrag(e)) return;
                      e.preventDefault();
                      e.stopPropagation();
                      const movedName = draggingBook?.fileName || e.dataTransfer.getData(BOOK_DRAG_MIME);
                      const rect = e.currentTarget.getBoundingClientRect();
                      const side: 'before' | 'after' = e.clientX < rect.left + rect.width / 2 ? 'before' : 'after';
                      if (movedName && movedName !== item.fileName) {
                        commitBookshelfMove(movedName, bayIdx, item.fileName, side);
                      }
                      clearBookDragState();
                    }}
                    style={{
                      height: `${Math.round(item.heightRatio * 86)}%`,
                      backgroundColor: item.spineColor,
                      transform: `rotate(${item.tiltDeg * 0.3}deg)`,
                    }}
                  >
                    <span className="hand-book-title">{item.displayTitle}</span>
                  </div>
                );
              })}
              {bayIdx === 3 && bookshelf && bookshelf.overflowCount > 0 && (
                <span className="shelf-overflow-pill">+{bookshelf.overflowCount}</span>
              )}
            </div>
          ))}
        </div>

        {/* ==================== 2. MULTI-NOTE CORKBOARD ==================== */}
        <div
          ref={corkboardRef}
          className={`drop-zone corkboard-zone ${dragZone === 'corkboard' ? 'drag-active' : ''} ${
            activeFx?.zoneId === 'corkboard' ? 'fx-pulse' : ''
          }`}
          onClick={() => handleOpenDrawer('corkboard')}
          {...makeDropHandlers('corkboard')}
        >
          <div className="zone-pill">
            <strong>Corkboard</strong> ·{' '}
            {corkboard && corkboard.totalCount > 0
              ? `${corkboard.totalCount} pinned · ${stickyNotes.length} notes`
              : `${stickyNotes.length} notes · drop photos & apps to pin`}
          </div>
          {activeFx?.zoneId === 'corkboard' && <div key={activeFx.key} className="fx-ring" />}

          {/* Floating Add Sticky Note Button on Corkboard */}
          <button
            type="button"
            className="cork-add-note-btn"
            onClick={handleAddSticky}
            title="新增一張留言便利貼"
          >
            <IconPlus size={12} /> 便利貼
          </button>

          <div className="cork-inner">
            {stickyNotes.map((note) => (
              <div
                key={note.id}
                className="hand-sticky"
                style={{
                  background: note.color,
                  transform: `rotate(${note.tiltDeg}deg)`,
                }}
                onClick={(e) => startEditingNote(e, note)}
                title="點擊編輯文字 · 移上去可換色或刪除"
              >
                <div className="sticky-actions" onClick={(e) => e.stopPropagation()}>
                  <button
                    type="button"
                    className="sticky-color-btn"
                    title="切換紙條顏色"
                    onClick={(e) => handleCycleNoteColor(e, note)}
                  />
                  <button
                    type="button"
                    className="sticky-del-btn"
                    title="刪除此留言紙條"
                    onClick={(e) => handleDeleteNote(e, note.id)}
                  >
                    ×
                  </button>
                </div>

                {editingNoteId === note.id ? (
                  <textarea
                    className="sticky-editor"
                    autoFocus
                    value={noteDraft}
                    onChange={(e) => setNoteDraft(e.target.value)}
                    onBlur={() => commitNoteEdit(note.id)}
                    onClick={(e) => e.stopPropagation()}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' && !e.shiftKey) {
                        e.preventDefault();
                        commitNoteEdit(note.id);
                      } else if (e.key === 'Escape') {
                        setEditingNoteId(null);
                      }
                    }}
                  />
                ) : (
                  <span className="sticky-text-body">{note.text}</span>
                )}
              </div>
            ))}

            {(corkboard?.items ?? []).slice(0, Math.max(2, 6 - stickyNotes.length)).map((item, idx) => {
              const isShortcut = item.extension === '.lnk' || item.extension === '.exe' || item.extension === '.url';
              const isMedia = item.category === 'Image' || item.category === 'Video';
              const thumb = isShortcut ? getAppIconUrl(item.fullPath) : getThumbnailUrl(item.fullPath);
              return (
                <div
                  key={item.fullPath}
                  className="hand-polaroid"
                  title={`${item.fileName}（左鍵開啟/切換 · 中鍵開新視窗）`}
                  onClick={(e) => handleOpenFile(e, item)}
                  onAuxClick={(e) => handleMiddleClickFile(e, item)}
                  style={{ transform: `rotate(${item.tiltDeg}deg)` }}
                >
                  <span className="polaroid-pin" style={{ background: PIN_COLORS[idx % PIN_COLORS.length] }} />
                  {isShortcut && thumb ? (
                    <div className="polaroid-app-frame">
                      <img className="polaroid-app-icon" src={thumb} alt={item.displayTitle} loading="lazy" decoding="async" />
                    </div>
                  ) : isMedia && thumb ? (
                    <img className="polaroid-img" src={thumb} alt={item.displayTitle} loading="lazy" decoding="async" />
                  ) : (
                    <div className="polaroid-doc" style={{ background: item.spineColor }}>
                      {(item.extension || 'FILE').replace('.', '').slice(0, 4)}
                    </div>
                  )}
                  <span className="polaroid-label">{item.displayTitle}</span>
                </div>
              );
            })}
          </div>
        </div>

        {/* ==================== 3. ISOLATED HAND-INKED WALL CLOCK & CALENDAR ==================== */}
        <WallClockCalendar pomodoro={state.pomodoro} />

        {/* ==================== 4. DESK LAMP, COFFEE MUG, INBOX & CAT ==================== */}
        <div className="lamp-hitbox" onClick={handleLampClick}>
          <div className="zone-pill">
            <strong>Desk Lamp</strong> · 點擊切換白晝 / 黃昏 / 深夜
          </div>
        </div>

        <svg className="hand-mug" viewBox="0 0 46 52">
          <path className="steam-wisp" d="M16,17 Q13,10 17,5" />
          <path className="steam-wisp" d="M24,16 Q27,9 23,3" />
          <rect x="8" y="22" width="24" height="24" rx="5" fill="#FBF5EA" stroke="#4A3A2D" strokeWidth="1.8" />
          <path d="M32,27 C39,27 39,39 32,39" fill="none" stroke="#4A3A2D" strokeWidth="2.4" />
          <ellipse cx="20" cy="24" rx="9.5" ry="2.6" fill="#7A4F33" />
        </svg>

        <div
          ref={inboxRef}
          className={`drop-zone inbox-zone ${dragZone === 'inbox' ? 'drag-active' : ''} ${
            activeFx?.zoneId === 'inbox' ? 'fx-pulse' : ''
          }`}
          onClick={() => handleOpenDrawer('inbox')}
          {...makeDropHandlers('inbox')}
        >
          <div className="zone-pill">
            <strong>Inbox</strong> · {inbox?.totalCount ?? 0} to deal with
          </div>
          {activeFx?.zoneId === 'inbox' && <div key={activeFx.key} className="fx-ring" />}
          <div className="inbox-stack">
            {Array.from({ length: Math.min(7, inbox?.totalCount ?? 0) }).map((_, i) => (
              <div key={i} className="inbox-paper" style={{ transform: `rotate(${(i % 3 - 1) * 1.2}deg)` }} />
            ))}
          </div>
          <div className="inbox-tray">
            <span>INBOX</span>
            {(inbox?.totalCount ?? 0) > 0 && <span className="inbox-badge">{inbox!.totalCount}</span>}
          </div>
        </div>

        <div className="cat-hitbox" onClick={handleCatClick} title="Pet the studio cat">
          {catHearts.map((id) => (
            <span key={id} className="cat-heart">♡</span>
          ))}
        </div>

        {/* ==================== 5. HAND-INKED LAYERED TRASH BIN ==================== */}
        <div
          ref={trashRef}
          className={`drop-zone trash-zone ${dragZone === 'trash' ? 'drag-active' : ''} ${
            activeFx?.zoneId === 'trash' ? 'fx-pulse' : ''
          }`}
          onDoubleClick={() => sendToHost('room:open-recycle-bin')}
          {...makeDropHandlers('trash')}
        >
          <div className="zone-pill">
            <strong>Trash</strong> · {draggingBook ? '放開將此書本移入回收筒' : trash?.hintText ?? 'drop to toss into Recycle Bin'}
          </div>
          <div className="trash-stage">
            <svg className="trash-svg-back" viewBox="0 0 104 126">
              <ellipse cx="52" cy="116" rx="34" ry="7" fill="rgba(74, 52, 32, 0.22)" />
              <ellipse cx="52" cy="24" rx="34" ry="9.5" fill="#77818D" stroke="#4A3A2D" strokeWidth="1.8" />
              <ellipse cx="52" cy="25" rx="29" ry="7" fill="#4B535E" />
            </svg>

            {paperBallKey > 0 && (
              <svg key={paperBallKey} className="crumpled-ball" viewBox="0 0 32 32">
                <polygon points="16,2 25,6 30,15 26,25 16,30 6,26 2,16 7,6" fill="#FFFDF8" stroke="#4A3A2D" strokeWidth="1.6" />
                <path d="M9,12 L17,15 L23,11 M12,22 L17,15 L21,23" stroke="#9B8D7E" strokeWidth="1.2" fill="none" />
              </svg>
            )}

            <svg className="trash-svg-front" viewBox="0 0 104 126">
              <path d="M18,24 L27,111 C28,117 76,117 77,111 L86,24 C86,31 18,31 18,24 Z" fill="#B2BCC6" stroke="#4A3A2D" strokeWidth="1.8" strokeLinejoin="round" />
              <path d="M27,36 L33,106 M42,38 L45,108 M62,38 L59,108 M77,36 L71,106" stroke="#85919E" strokeWidth="1.8" strokeLinecap="round" opacity="0.7" />
              <path d="M18,24 C18,31 86,31 86,24" fill="none" stroke="#D5DCE3" strokeWidth="2.8" />
            </svg>
          </div>
        </div>
      </div>

      {/* ==================== IN-ROOM COZY FILE PREVIEW DRAWER ==================== */}
      {drawerZone && (
        <>
          <div className="drawer-backdrop" onClick={() => setOpenDrawerZoneId(null)} />
          <div className="room-drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div className="drawer-title-group">
                <span className="drawer-title">{drawerZone.displayName}</span>
                <span className="drawer-count">{drawerZone.totalCount} items</span>
              </div>
              <div className="drawer-actions">
                {drawerZone.zoneId === 'corkboard' && (
                  <button
                    type="button"
                    className="icon-btn"
                    onClick={handleAddSticky}
                    title="新增一張便利貼到留言板"
                  >
                    <IconPlus size={13} /> 新增便利貼
                  </button>
                )}
                <button
                  type="button"
                  className="icon-btn"
                  onClick={() => sendToHost('room:open-folder', { path: drawerZone.folderPath })}
                  title="Open folder in Windows Explorer"
                >
                  <IconFolder size={13} /> Explorer
                </button>
                <button type="button" className="icon-btn" onClick={() => setOpenDrawerZoneId(null)} title="Close">
                  <IconClose size={14} />
                </button>
              </div>
            </div>

            <input
              className="drawer-search"
              placeholder={`過濾 ${drawerZone.displayName} 裡的項目...`}
              value={drawerQuery}
              onChange={(e) => setDrawerQuery(e.target.value)}
            />

            <div className="drawer-list">
              {filteredDrawerItems.length === 0 ? (
                <div className="drawer-empty">
                  {drawerZone.totalCount === 0
                    ? `拖曳檔案到 ${drawerZone.displayName}，或點下方「+」挑選加入！`
                    : '找不到符合項目'}
                </div>
              ) : (
                filteredDrawerItems.map((item) => {
                  const isShortcut = item.extension === '.lnk' || item.extension === '.exe' || item.extension === '.url';
                  const isMedia = item.category === 'Image' || item.category === 'Video';
                  const thumb = isShortcut ? getAppIconUrl(item.fullPath) : getThumbnailUrl(item.fullPath);
                  return (
                    <div
                      key={item.fullPath}
                      className="drawer-item"
                      onClick={(e) => handleOpenFile(e, item)}
                      onAuxClick={(e) => handleMiddleClickFile(e, item)}
                    >
                      {isShortcut && thumb ? (
                        <img className="picker-app-icon" src={thumb} alt="" loading="lazy" decoding="async" />
                      ) : isMedia && thumb ? (
                        <img className="drawer-thumb" src={thumb} alt="" loading="lazy" decoding="async" />
                      ) : (
                        <div className="drawer-file-badge" style={{ background: item.spineColor }}>
                          {item.extension ? item.extension.replace('.', '').slice(0, 4).toUpperCase() : <IconFile size={14} />}
                        </div>
                      )}
                      <div className="drawer-meta">
                        <div className="drawer-name">{item.fileName}</div>
                        <div className="drawer-sub">{formatSize(item.sizeBytes)}</div>
                      </div>
                      <button
                        type="button"
                        className="drawer-trash-btn"
                        title="移入資源回收筒"
                        onClick={(e) => {
                          e.stopPropagation();
                          sendToHost('room:trash-file', { path: item.fullPath });
                        }}
                      >
                        <IconTrash size={14} />
                      </button>
                    </div>
                  );
                })
              )}
            </div>
          </div>
        </>
      )}
    </div>
  );
};
