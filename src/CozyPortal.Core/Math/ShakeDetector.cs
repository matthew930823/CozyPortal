using System;
using System.Collections.Generic;

namespace CozyPortal.Core.Math;

/// <summary>
/// Detects a deliberate quick horizontal mouse wiggle ("Shake-to-Summon", inspired by Dropover)
/// while dragging a file, without false positives on normal straight-line drags.
/// </summary>
public sealed class ShakeDetector
{
    private readonly double _minSegmentPx;
    private readonly long _windowMs;
    private readonly int _requiredReversals;
    private readonly Queue<long> _reversalTimes = new();

    private int _lastX;
    private int _anchorX;
    private int _lastDirection; // -1 left, +1 right, 0 none
    private bool _initialized;
    private long _lastTriggerMs = -10_000;

    public ShakeDetector(double minSegmentPx = 28.0, long windowMs = 420, int requiredReversals = 3)
    {
        _minSegmentPx = minSegmentPx;
        _windowMs = windowMs;
        _requiredReversals = requiredReversals;
    }

    public void Reset()
    {
        _initialized = false;
        _lastDirection = 0;
        _reversalTimes.Clear();
    }

    public bool FeedSample(int x, long timestampMs)
    {
        if (!_initialized)
        {
            _initialized = true;
            _lastX = x;
            _anchorX = x;
            _lastDirection = 0;
            return false;
        }

        // Prevent rapid double-triggers within 900ms
        if (timestampMs - _lastTriggerMs < 900)
        {
            _lastX = x;
            _anchorX = x;
            return false;
        }

        var step = x - _lastX;
        _lastX = x;
        if (step == 0) return false;

        var dir = step > 0 ? 1 : -1;

        if (_lastDirection == 0)
        {
            if (System.Math.Abs(x - _anchorX) >= _minSegmentPx)
            {
                _lastDirection = dir;
                _anchorX = x;
            }
            return false;
        }

        if (dir == _lastDirection)
        {
            // Continue extending the furthest extreme in the current direction
            _anchorX = x;
            return false;
        }

        // Moving opposite to current direction: count reversal once displacement exceeds threshold
        if (System.Math.Abs(x - _anchorX) >= _minSegmentPx)
        {
            _lastDirection = dir;
            _anchorX = x;

            _reversalTimes.Enqueue(timestampMs);
            while (_reversalTimes.Count > 0 && (timestampMs - _reversalTimes.Peek()) > _windowMs)
            {
                _reversalTimes.Dequeue();
            }

            if (_reversalTimes.Count >= _requiredReversals)
            {
                _reversalTimes.Clear();
                _lastTriggerMs = timestampMs;
                _lastDirection = 0;
                return true;
            }
        }

        return false;
    }
}
