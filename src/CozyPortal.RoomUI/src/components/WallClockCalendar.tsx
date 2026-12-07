import React, { useEffect, useState } from 'react';
import type { PomodoroState } from '../types';
import { sendToHost } from '../bridge/hostBridge';

interface WallClockCalendarProps {
  pomodoro: PomodoroState;
}

function formatPomodoro(seconds: number): string {
  const m = Math.floor(seconds / 60).toString().padStart(2, '0');
  const s = (seconds % 60).toString().padStart(2, '0');
  return `${m}:${s}`;
}

function formatTime24(date: Date): string {
  const h = date.getHours().toString().padStart(2, '0');
  const m = date.getMinutes().toString().padStart(2, '0');
  const s = date.getSeconds().toString().padStart(2, '0');
  return `${h}:${m}:${s}`;
}

function formatFullDateZh(date: Date): string {
  const weekdays = ['星期日', '星期一', '星期二', '星期三', '星期四', '星期五', '星期六'];
  return `${date.getFullYear()}年${date.getMonth() + 1}月${date.getDate()}日 ${weekdays[date.getDay()]}`;
}

/**
 * Isolated clock & tear-off calendar widget so its 1-second tick ONLY updates
 * this small subtree instead of re-rendering the entire CozyRoom every second!
 */
export const WallClockCalendar: React.FC<WallClockCalendarProps> = React.memo(({ pomodoro }) => {
  const [now, setNow] = useState(() => new Date());
  const [showTimeCard, setShowTimeCard] = useState(false);

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);

  useEffect(() => {
    if (!showTimeCard) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setShowTimeCard(false);
    };
    const onClickOutside = () => setShowTimeCard(false);
    window.addEventListener('keydown', onKey);
    window.addEventListener('click', onClickOutside);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('click', onClickOutside);
    };
  }, [showTimeCard]);

  const secDeg = now.getSeconds() * 6;
  const minDeg = now.getMinutes() * 6 + now.getSeconds() * 0.1;
  const hourDeg = (now.getHours() % 12) * 30 + now.getMinutes() * 0.5;
  const monthLabel = now.toLocaleString('en-US', { month: 'long' }).toUpperCase();
  const weekdayLabel = now.toLocaleString('en-US', { weekday: 'long' }).toUpperCase();
  const pomodoroArcOffset = 251.2 * (1 - (pomodoro.progress || 0));

  return (
    <div className="wall-right-widgets" onClick={(e) => e.stopPropagation()}>
      <div className="clock-anchor">
        <div
          className="hand-clock"
          onClick={() => setShowTimeCard((v) => !v)}
          title="點擊查看目前時間"
        >
          <svg viewBox="0 0 100 100" width="100%" height="100%">
            {(pomodoro.isRunning || pomodoro.progress > 0) && (
              <circle
                cx="50"
                cy="50"
                r="40"
                fill="none"
                stroke={pomodoro.isBreak ? '#5E8B7E' : '#CF6E56'}
                strokeWidth="6"
                strokeLinecap="round"
                strokeDasharray="251.2"
                strokeDashoffset={pomodoroArcOffset}
                transform="rotate(-90 50 50)"
              />
            )}
            {[0, 30, 60, 90, 120, 150, 180, 210, 240, 270, 300, 330].map((deg) => (
              <line
                key={deg}
                x1="50"
                y1="13"
                x2="50"
                y2={deg % 90 === 0 ? '19' : '16'}
                stroke="#5B483A"
                strokeWidth={deg % 90 === 0 ? '2.4' : '1.4'}
                transform={`rotate(${deg} 50 50)`}
              />
            ))}
            <line x1="50" y1="50" x2="50" y2="29" stroke="#4A3A2D" strokeWidth="3.4" strokeLinecap="round" transform={`rotate(${hourDeg} 50 50)`} />
            <line x1="50" y1="50" x2="50" y2="21" stroke="#5B483A" strokeWidth="2.2" strokeLinecap="round" transform={`rotate(${minDeg} 50 50)`} />
            <line x1="50" y1="54" x2="50" y2="18" stroke="#CF6E56" strokeWidth="1.2" strokeLinecap="round" transform={`rotate(${secDeg} 50 50)`} />
            <circle cx="50" cy="50" r="3.2" fill="#4A3A2D" />
          </svg>
        </div>

        {showTimeCard && (
          <div className="clock-time-popover">
            <div className="clock-digital-time">{formatTime24(now)}</div>
            <div className="clock-full-date">{formatFullDateZh(now)}</div>
            <button
              type="button"
              className="clock-pomodoro-btn"
              onClick={() => sendToHost('room:toggle-pomodoro')}
            >
              {pomodoro.isRunning
                ? `暫停專注 (${formatPomodoro(pomodoro.remainingSeconds)})`
                : pomodoro.progress > 0
                ? `繼續專注 (${formatPomodoro(pomodoro.remainingSeconds)})`
                : '啟動 25 分鐘番茄鐘'}
            </button>
          </div>
        )}

        {(pomodoro.isRunning || pomodoro.progress > 0) && !showTimeCard && (
          <div className="pomodoro-chip">
            {pomodoro.isBreak ? 'Break ' : 'Focus '}
            {formatPomodoro(pomodoro.remainingSeconds)}
          </div>
        )}
      </div>

      <div className="hand-calendar" onClick={() => setShowTimeCard((v) => !v)} style={{ cursor: 'pointer' }}>
        <div className="cal-top">{monthLabel}</div>
        <div className="cal-num">{now.getDate()}</div>
        <div className="cal-dayname">{weekdayLabel}</div>
      </div>
    </div>
  );
});
