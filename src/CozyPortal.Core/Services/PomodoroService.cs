using System;
using System.Threading;
using CozyPortal.Core.Models;

namespace CozyPortal.Core.Services;

public sealed class PomodoroService : IDisposable
{
    private readonly Timer _timer;
    private readonly object _lock = new();
    private int _totalSeconds = 25 * 60;
    private int _remainingSeconds = 25 * 60;
    private bool _isRunning;
    private bool _isBreak;

    public event Action<PomodoroState>? StateChanged;
    public event Action<bool>? SessionCompleted;

    public PomodoroService()
    {
        _timer = new Timer(OnTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    public PomodoroState CurrentState
    {
        get
        {
            lock (_lock)
            {
                var progress = _totalSeconds > 0
                    ? 1.0 - ((double)_remainingSeconds / _totalSeconds)
                    : 0.0;
                return new PomodoroState(_isRunning, _isBreak, _totalSeconds, _remainingSeconds, System.Math.Clamp(progress, 0, 1));
            }
        }
    }

    public void ToggleStartPause()
    {
        PomodoroState snapshot;
        lock (_lock)
        {
            _isRunning = !_isRunning;
            _timer.Change(_isRunning ? 1000 : Timeout.Infinite, _isRunning ? 1000 : Timeout.Infinite);
            snapshot = CurrentState;
        }
        StateChanged?.Invoke(snapshot);
    }

    public void SetPresetMinutes(int minutes, bool isBreak = false)
    {
        PomodoroState snapshot;
        lock (_lock)
        {
            _isBreak = isBreak;
            _totalSeconds = System.Math.Max(60, minutes * 60);
            _remainingSeconds = _totalSeconds;
            _isRunning = true;
            _timer.Change(1000, 1000);
            snapshot = CurrentState;
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Reset()
    {
        PomodoroState snapshot;
        lock (_lock)
        {
            _isRunning = false;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _remainingSeconds = _totalSeconds;
            snapshot = CurrentState;
        }
        StateChanged?.Invoke(snapshot);
    }

    private void OnTick(object? state)
    {
        PomodoroState snapshot;
        bool completed = false;
        bool wasBreak = false;

        lock (_lock)
        {
            if (!_isRunning) return;

            if (_remainingSeconds > 0)
            {
                _remainingSeconds--;
            }

            if (_remainingSeconds <= 0)
            {
                completed = true;
                wasBreak = _isBreak;
                _isBreak = !_isBreak;
                _totalSeconds = _isBreak ? 5 * 60 : 25 * 60;
                _remainingSeconds = _totalSeconds;
                _isRunning = false;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }

            snapshot = CurrentState;
        }

        StateChanged?.Invoke(snapshot);
        if (completed)
        {
            SessionCompleted?.Invoke(wasBreak);
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}
