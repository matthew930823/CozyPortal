import React, { useCallback, useEffect, useState } from 'react';
import type { DockWindowPickerPayload, DropFxPayload, ResolvedTheme, RoomStateSnapshot, SearchEntry } from './types';
import { createDemoState, isHostedInWebView2, sendToHost, subscribeHostMessages } from './bridge/hostBridge';
import { CozyRoom } from './components/CozyRoom';
import { AppDock } from './components/AppDock';
import { cozySounds } from './audio/cozySounds';
import {
  IconMoon,
  IconPortal,
  IconPower,
  IconRain,
  IconSettings,
  IconSun,
  IconSunset,
  IconTaskbar,
  IconUndo,
} from './components/RoomIcons';

const THEME_CYCLE: ResolvedTheme[] = ['Day', 'Sunset', 'Night'];

export const App: React.FC = () => {
  const [state, setState] = useState<RoomStateSnapshot>(() => createDemoState());
  const [installedApps, setInstalledApps] = useState<SearchEntry[]>([]);
  const [dockCounts, setDockCounts] = useState<Record<string, number>>({});
  const [dockWindowPicker, setDockWindowPicker] = useState<(DockWindowPickerPayload & { nonce: number }) | null>(null);
  const [activeFx, setActiveFx] = useState<(DropFxPayload & { key: number }) | null>(null);
  const [toast, setToast] = useState<string | null>(null);
  const [powerOpen, setPowerOpen] = useState(false);
  const [powerConfirm, setPowerConfirm] = useState<'restart' | 'shutdown' | null>(null);

  const showToast = useCallback((text: string) => {
    setToast(text);
    window.setTimeout(() => {
      setToast((cur) => (cur === text ? null : cur));
    }, 2800);
  }, []);

  useEffect(() => {
    const unsubscribe = subscribeHostMessages((msg) => {
      if (msg.type === 'room:state-updated') {
        setState(msg.payload);
        cozySounds.setEnabled(msg.payload.config.soundEnabled);
        cozySounds.setRain(msg.payload.config.ambientRainEnabled);
      } else if (msg.type === 'room:drop-fx') {
        setActiveFx({ ...msg.payload, key: Date.now() + Math.random() });
      } else if (msg.type === 'room:pomodoro-tick') {
        setState((prev) => ({ ...prev, pomodoro: msg.payload }));
      } else if (msg.type === 'room:installed-apps') {
        setInstalledApps(msg.payload);
      } else if (msg.type === 'room:dock-counts') {
        setDockCounts(msg.payload);
      } else if (msg.type === 'room:dock-window-picker') {
        setDockWindowPicker({ ...msg.payload, nonce: Date.now() });
      } else if (msg.type === 'room:toast') {
        showToast(msg.payload.text);
      }
    });

    sendToHost('room:ready');
    return () => {
      unsubscribe();
      cozySounds.setRain(false);
    };
  }, [showToast]);

  const handleLocalThemeCycle = useCallback(() => {
    if (isHostedInWebView2()) return;
    setState((prev) => {
      const idx = THEME_CYCLE.indexOf(prev.resolvedTheme);
      const next = THEME_CYCLE[(idx + 1) % THEME_CYCLE.length];
      return { ...prev, resolvedTheme: next };
    });
  }, []);

  const handleLocalStickyChange = useCallback((text: string) => {
    setState((prev) => ({ ...prev, config: { ...prev.config, stickyNoteText: text } }));
  }, []);

  const handleRainToggle = () => {
    const next = !state.config.ambientRainEnabled;
    cozySounds.setRain(next);
    if (!isHostedInWebView2()) {
      setState((prev) => ({ ...prev, config: { ...prev.config, ambientRainEnabled: next } }));
    } else {
      sendToHost('room:toggle-rain');
    }
  };

  const taskbarLabel =
    state.config.taskbarMode === 'Hidden'
      ? 'Bar Off'
      : state.config.taskbarMode === 'AutoHide'
      ? 'Bar Auto'
      : 'Taskbar';

  return (
    <>
      <CozyRoom
        state={state}
        activeFx={activeFx}
        onLocalThemeCycle={handleLocalThemeCycle}
        onLocalStickyChange={handleLocalStickyChange}
      />

      {/* Floating Bottom Cozy App Dock */}
      {state.config.showAppDock && (
        <AppDock
          theme={state.resolvedTheme}
          pinnedApps={state.config.pinnedApps ?? []}
          zones={state.zones}
          installedApps={installedApps}
          dockCounts={dockCounts}
          windowPicker={dockWindowPicker}
          onCloseWindowPicker={() => setDockWindowPicker(null)}
        />
      )}

      {/* Quiet Zero-Emoji Minimal HUD Pill (always provides Taskbar restore & Settings even if tray is hidden!) */}
      <div className="room-hud" data-theme={state.resolvedTheme}>
        {state.canUndo && (
          <button
            className="hud-pill-btn"
            onClick={() => sendToHost('room:undo')}
            title={state.lastUndoDescription ?? 'Undo last file move'}
          >
            <IconUndo size={14} /> Undo
          </button>
        )}

        <button
          className={`hud-pill-btn ${state.config.taskbarMode !== 'Normal' ? 'active' : ''}`}
          onClick={() => sendToHost('room:cycle-taskbar')}
          title="切換 Windows 工作列：顯示 → 自動隱藏 → 徹底隱藏（結束自動還原）"
        >
          <IconTaskbar size={14} /> {taskbarLabel}
        </button>

        <button
          className={`hud-pill-btn ${state.config.ambientRainEnabled ? 'active' : ''}`}
          onClick={handleRainToggle}
          title="Toggle Lo-fi window rain ambience"
        >
          <IconRain size={14} /> Rain
        </button>

        <button
          className="hud-pill-btn"
          onClick={() => {
            handleLocalThemeCycle();
            sendToHost('room:cycle-theme');
          }}
          title="Cycle Day / Sunset / Night"
        >
          {state.resolvedTheme === 'Night' ? (
            <><IconMoon size={14} /> Night</>
          ) : state.resolvedTheme === 'Sunset' ? (
            <><IconSunset size={14} /> Sunset</>
          ) : (
            <><IconSun size={14} /> Day</>
          )}
        </button>

        <button
          className="hud-pill-btn"
          onClick={() => sendToHost('room:summon-wheel')}
          title="Open Radial Portal (Alt + Space anywhere)"
        >
          <IconPortal size={14} /> Portal
        </button>

        <button
          className="hud-pill-btn"
          onClick={() => sendToHost('room:open-settings')}
          title="開啟 CozyPortal 設定"
        >
          <IconSettings size={14} />
        </button>

        <button
          className={`hud-pill-btn ${powerOpen ? 'active' : ''}`}
          onClick={(e) => {
            e.stopPropagation();
            setPowerConfirm(null);
            setPowerOpen((v) => !v);
          }}
          title="電源選項（睡眠 / 鎖定 / 重新啟動 / 關機）"
        >
          <IconPower size={14} />
        </button>
      </div>

      {/* Safe Power Dropdown Menu (with 2-step confirmation for Restart / Shutdown) */}
      {powerOpen && (
        <>
          <div
            className="win-picker-backdrop"
            onClick={() => {
              setPowerOpen(false);
              setPowerConfirm(null);
            }}
          />
          <div className="power-popover" data-theme={state.resolvedTheme} onClick={(e) => e.stopPropagation()}>
            {powerConfirm ? (
              <div className="power-confirm-box">
                <div className="power-confirm-text">
                  {powerConfirm === 'shutdown' ? '確定要立即關機嗎？' : '確定要重新啟動電腦嗎？'}
                </div>
                <div className="power-confirm-btns">
                  <button
                    type="button"
                    className="power-cancel-btn"
                    onClick={() => setPowerConfirm(null)}
                  >
                    取消
                  </button>
                  <button
                    type="button"
                    className="power-exec-btn"
                    onClick={() => {
                      sendToHost('room:power-action', { action: powerConfirm });
                      setPowerOpen(false);
                      setPowerConfirm(null);
                    }}
                  >
                    {powerConfirm === 'shutdown' ? '確認關機' : '確認重開機'}
                  </button>
                </div>
              </div>
            ) : (
              <>
                <div className="dock-ctx-title">電源選項</div>
                <button
                  type="button"
                  className="dock-ctx-btn"
                  onClick={() => {
                    setPowerOpen(false);
                    sendToHost('room:power-action', { action: 'sleep' });
                  }}
                >
                  睡眠（Sleep）
                </button>
                <button
                  type="button"
                  className="dock-ctx-btn"
                  onClick={() => {
                    setPowerOpen(false);
                    sendToHost('room:power-action', { action: 'lock' });
                  }}
                >
                  鎖定螢幕（Lock）
                </button>
                <button
                  type="button"
                  className="dock-ctx-btn warn"
                  onClick={() => setPowerConfirm('restart')}
                >
                  重新啟動（Restart）
                </button>
                <button
                  type="button"
                  className="dock-ctx-btn danger"
                  onClick={() => setPowerConfirm('shutdown')}
                >
                  關機（Shut Down）
                </button>
              </>
            )}
          </div>
        </>
      )}

      {toast && <div className="room-toast">{toast}</div>}
    </>
  );
};
