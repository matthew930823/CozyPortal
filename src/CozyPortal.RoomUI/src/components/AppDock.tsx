import React, { useEffect, useMemo, useState } from 'react';
import type { DockWindowPickerPayload, PinnedAppItem, ResolvedTheme, SearchEntry, ZoneSnapshot } from '../types';
import { getAppIconUrl, getWindowThumbnailUrl, sendPinAppsToHost, sendToHost } from '../bridge/hostBridge';
import { IconClose, IconPlus } from './RoomIcons';

type TargetDest = 'dock' | 'bookshelf' | 'corkboard' | 'inbox';

interface AppDockProps {
  theme: ResolvedTheme;
  pinnedApps: PinnedAppItem[];
  zones: ZoneSnapshot[];
  installedApps: SearchEntry[];
  dockCounts: Record<string, number>;
  windowPicker: (DockWindowPickerPayload & { nonce: number }) | null;
  onCloseWindowPicker: () => void;
}

const DEST_OPTIONS: { id: TargetDest; label: string; actionLabel: string }[] = [
  { id: 'dock', label: '底部 Dock', actionLabel: '＋ 加入 Dock' },
  { id: 'bookshelf', label: '書櫃', actionLabel: '＋ 放上書櫃' },
  { id: 'corkboard', label: '軟木塞板', actionLabel: '＋ 釘上牆' },
  { id: 'inbox', label: '收件匣 Inbox', actionLabel: '＋ 放入 Inbox' },
];

export const AppDock: React.FC<AppDockProps> = ({
  theme,
  pinnedApps,
  zones,
  installedApps,
  dockCounts,
  windowPicker,
  onCloseWindowPicker,
}) => {
  const [dragHover, setDragHover] = useState(false);
  const [pickerOpen, setPickerOpen] = useState(false);
  const [target, setTarget] = useState<TargetDest>('dock');
  const [query, setQuery] = useState('');
  const [contextApp, setContextApp] = useState<PinnedAppItem | null>(null);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setContextApp(null);
        onCloseWindowPicker();
      }
    };
    const onGlobalClick = () => setContextApp(null);
    window.addEventListener('keydown', onKey);
    window.addEventListener('click', onGlobalClick);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('click', onGlobalClick);
    };
  }, [onCloseWindowPicker]);

  const pinnedSet = useMemo(
    () => new Set(pinnedApps.map((a) => a.targetPath.toLowerCase())),
    [pinnedApps]
  );

  const zoneFileNames = useMemo(() => {
    const map = new Map<string, Set<string>>();
    for (const z of zones) {
      map.set(
        z.zoneId.toLowerCase(),
        new Set(z.items.map((i) => i.fileName.toLowerCase()))
      );
    }
    return map;
  }, [zones]);

  const filteredApps = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = q
      ? installedApps.filter((a) => a.title.toLowerCase().includes(q))
      : installedApps;
    return list.slice(0, 50);
  }, [installedApps, query]);

  const activeDestMeta = DEST_OPTIONS.find((d) => d.id === target) ?? DEST_OPTIONS[0];

  const openPicker = () => {
    setQuery('');
    setContextApp(null);
    onCloseWindowPicker();
    setPickerOpen(true);
    sendToHost('room:get-installed-apps');
  };

  const isAlreadyInTarget = (app: SearchEntry): boolean => {
    if (target === 'dock') {
      return pinnedSet.has(app.targetPath.toLowerCase());
    }
    const fileName = app.targetPath.split(/[\\/]/).pop()?.toLowerCase() ?? '';
    return zoneFileNames.get(target)?.has(fileName) ?? false;
  };

  const handleSelectApp = (app: SearchEntry) => {
    if (target === 'dock') {
      const existing = pinnedApps.find(
        (p) => p.targetPath.toLowerCase() === app.targetPath.toLowerCase()
      );
      if (existing) {
        sendToHost('room:unpin-app', { id: existing.id });
      } else {
        sendToHost('room:pin-apps', { path: app.targetPath });
      }
      return;
    }

    const fileName = app.targetPath.split(/[\\/]/).pop() ?? '';
    if (isAlreadyInTarget(app)) {
      sendToHost('room:remove-from-zone', { zoneId: target, fileName });
      return;
    }

    sendToHost('room:add-to-zone', { zoneId: target, path: app.targetPath });
  };

  return (
    <>
      {/* Live Multi-Window Preview Popover (appears above Dock when an app has 2+ open windows) */}
      {windowPicker && (
        <>
          <div className="win-picker-backdrop" onClick={onCloseWindowPicker} />
          <div
            className="dock-win-popover"
            data-theme={theme}
            onClick={(e) => e.stopPropagation()}
          >
            <div className="win-popover-header">
              <div className="win-popover-title-wrap">
                <img
                  className="win-popover-icon"
                  src={getAppIconUrl(windowPicker.targetPath)}
                  alt=""
                  decoding="async"
                />
                <span className="win-popover-title">{windowPicker.appTitle}</span>
                <span className="win-popover-count">{windowPicker.windows.length} 個開啟視窗</span>
              </div>
              <div className="win-popover-actions">
                <button
                  type="button"
                  className="win-new-btn"
                  onClick={() => {
                    sendToHost('room:dock-app-new', { id: windowPicker.appId });
                    onCloseWindowPicker();
                  }}
                >
                  ＋ 開啟新視窗
                </button>
                <button type="button" className="icon-btn" onClick={onCloseWindowPicker}>
                  <IconClose size={13} />
                </button>
              </div>
            </div>

            <div className="win-cards-row">
              {windowPicker.windows.map((win) => (
                <button
                  key={win.handle}
                  type="button"
                  className="win-preview-card"
                  onClick={() => {
                    sendToHost('room:activate-window', { handle: win.handle });
                    onCloseWindowPicker();
                  }}
                  title={win.title}
                >
                  <div className="win-thumb-box">
                    <img
                      className="win-thumb-img"
                      src={getWindowThumbnailUrl(win.handle, windowPicker.nonce)}
                      alt={win.title}
                      decoding="async"
                      onError={(e) => {
                        // Minimized windows don't expose live PrintWindow pixels -> show clean app icon!
                        (e.currentTarget as HTMLImageElement).src = getAppIconUrl(windowPicker.targetPath);
                        e.currentTarget.classList.add('is-icon-fallback');
                      }}
                    />
                  </div>
                  <div className="win-card-title">{win.title}</div>
                </button>
              ))}
            </div>
          </div>
        </>
      )}

      {/* Compact Right-Click Mini Menu for Dock App (Open New Window / Unpin) */}
      {contextApp && (
        <div
          className="dock-ctx-menu"
          data-theme={theme}
          onClick={(e) => e.stopPropagation()}
        >
          <div className="dock-ctx-title">{contextApp.title}</div>
          <button
            type="button"
            className="dock-ctx-btn"
            onClick={() => {
              sendToHost('room:dock-app-new', { id: contextApp.id });
              setContextApp(null);
            }}
          >
            ＋ 開啟新視窗
          </button>
          <button
            type="button"
            className="dock-ctx-btn danger"
            onClick={() => {
              sendToHost('room:unpin-app', { id: contextApp.id });
              setContextApp(null);
            }}
          >
            ✕ 從 Dock 移除
          </button>
        </div>
      )}

      {/* Main Bottom Cozy App Dock */}
      <div
        className={`cozy-dock ${dragHover ? 'dock-drag-active' : ''}`}
        data-theme={theme}
        onDragEnter={(e) => {
          e.preventDefault();
          e.stopPropagation();
          setDragHover(true);
        }}
        onDragOver={(e) => {
          e.preventDefault();
          e.stopPropagation();
          e.dataTransfer.dropEffect = 'copy';
        }}
        onDragLeave={(e) => {
          if (!e.currentTarget.contains(e.relatedTarget as Node)) {
            setDragHover(false);
          }
        }}
        onDrop={(e) => {
          e.preventDefault();
          e.stopPropagation();
          setDragHover(false);
          if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
            sendPinAppsToHost(e.dataTransfer.files);
          }
        }}
      >
        {pinnedApps.map((app) => {
          const iconUrl = getAppIconUrl(app.targetPath);
          const openCount = dockCounts[app.id] ?? 0;
          return (
            <button
              key={app.id}
              type="button"
              className={`dock-app-btn ${openCount > 0 ? 'is-running' : ''}`}
              onClick={(e) => {
                e.stopPropagation();
                setContextApp(null);
                sendToHost('room:dock-app-click', { id: app.id });
              }}
              onAuxClick={(e) => {
                // Middle click always opens a fresh new instance just like native Windows Taskbar!
                if (e.button === 1) {
                  e.preventDefault();
                  sendToHost('room:dock-app-new', { id: app.id });
                }
              }}
              onContextMenu={(e) => {
                e.preventDefault();
                e.stopPropagation();
                onCloseWindowPicker();
                setContextApp(app);
              }}
              title={
                openCount > 1
                  ? `${app.title}（已開 ${openCount} 個視窗 · 左鍵挑選 · 中鍵/右鍵開新視窗）`
                  : openCount === 1
                  ? `${app.title}（已開啟 · 左鍵切換 · 中鍵/右鍵開新視窗）`
                  : `${app.title}（左鍵啟動 · 右鍵更多）`
              }
            >
              <span className="dock-tooltip">
                {openCount > 1 ? `${app.title} · ${openCount}` : app.title}
              </span>
              {iconUrl ? (
                <img className="dock-icon-img" src={iconUrl} alt={app.title} loading="lazy" decoding="async" />
              ) : (
                <span className="dock-icon-fallback">{app.title.slice(0, 2).toUpperCase()}</span>
              )}
              {openCount > 0 && (
                <span className={`dock-run-indicator ${openCount > 1 ? 'multi' : ''}`} />
              )}
            </button>
          );
        })}

        {pinnedApps.length > 0 && <div className="dock-divider" />}

        <button
          type="button"
          className="dock-add-btn"
          onClick={openPicker}
          title="加入應用程式或檔案到 Dock / 書櫃 / 軟木塞板 / 收件匣"
        >
          <span className="dock-tooltip">
            {dragHover ? '放開即可釘選至 Dock' : '加入至房間'}
          </span>
          <IconPlus size={18} />
        </button>
      </div>

      {/* Multi-Destination Picker Modal */}
      {pickerOpen && (
        <>
          <div className="drawer-backdrop" onClick={() => setPickerOpen(false)} />
          <div className="room-drawer" data-theme={theme} onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div className="drawer-title-group">
                <span className="drawer-title">加入至房間桌面</span>
                <span className="drawer-count">先選位置，再點選程式或瀏覽檔案</span>
              </div>
              <div className="drawer-actions">
                <button
                  type="button"
                  className="icon-btn"
                  onClick={() => sendToHost('room:browse-app-to-pin', { target })}
                  title={`從電腦瀏覽檔案加入「${activeDestMeta.label}」`}
                >
                  瀏覽檔案...
                </button>
                <button type="button" className="icon-btn" onClick={() => setPickerOpen(false)}>
                  <IconClose size={14} />
                </button>
              </div>
            </div>

            <div className="dest-tabs">
              {DEST_OPTIONS.map((opt) => (
                <button
                  key={opt.id}
                  type="button"
                  className={`dest-tab-btn ${target === opt.id ? 'active' : ''}`}
                  onClick={() => setTarget(opt.id)}
                >
                  {opt.label}
                </button>
              ))}
            </div>

            <input
              className="drawer-search"
              autoFocus
              placeholder={`搜尋要加入「${activeDestMeta.label}」的本機應用程式...`}
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />

            <div className="drawer-list">
              {filteredApps.length === 0 ? (
                <div className="drawer-empty">
                  找不到符合的程式，可點右上角「瀏覽檔案...」挑選任意檔案或 `.exe` 加入「{activeDestMeta.label}」！
                </div>
              ) : (
                filteredApps.map((app) => {
                  const inTarget = isAlreadyInTarget(app);
                  const iconUrl = getAppIconUrl(app.targetPath);
                  return (
                    <div key={app.id} className="drawer-item" onClick={() => handleSelectApp(app)}>
                      {iconUrl ? (
                        <img className="picker-app-icon" src={iconUrl} alt="" loading="lazy" decoding="async" />
                      ) : (
                        <div className="drawer-file-badge" style={{ background: '#C6744A' }}>
                          APP
                        </div>
                      )}
                      <div className="drawer-meta">
                        <div className="drawer-name">{app.title}</div>
                        <div className="drawer-sub">{app.targetPath}</div>
                      </div>
                      <button
                        type="button"
                        className={`pin-state-chip ${inTarget ? 'pinned' : ''}`}
                        title={inTarget ? '再點一次取消放置' : activeDestMeta.actionLabel}
                        onClick={(e) => {
                          e.stopPropagation();
                          handleSelectApp(app);
                        }}
                      >
                        {inTarget ? (
                          <>
                            <span className="chip-label-idle">{target === 'dock' ? '✓ 已釘選' : '✓ 已放置'}</span>
                            <span className="chip-label-hover">✕ 取消放置</span>
                          </>
                        ) : (
                          activeDestMeta.actionLabel
                        )}
                      </button>
                    </div>
                  );
                })
              )}
            </div>
          </div>
        </>
      )}
    </>
  );
};
