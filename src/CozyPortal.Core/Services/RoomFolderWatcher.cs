using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CozyPortal.Core.Models;

namespace CozyPortal.Core.Services;

public sealed class RoomFolderWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _debounceTimer;
    private readonly object _lock = new();
    private bool _disposed;

    public event Action? FoldersChanged;

    public RoomFolderWatcher()
    {
        _debounceTimer = new Timer(_ => FoldersChanged?.Invoke(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void WatchConfig(RoomConfig config)
    {
        lock (_lock)
        {
            ClearWatchersLocked();
            if (_disposed) return;

            foreach (var zone in config.Zones)
            {
                if (zone.IsTrash || string.IsNullOrWhiteSpace(zone.FolderPath)) continue;

                try
                {
                    Directory.CreateDirectory(zone.FolderPath);
                    var watcher = new FileSystemWatcher(zone.FolderPath)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        EnableRaisingEvents = true
                    };

                    watcher.Created += OnFileSystemEvent;
                    watcher.Deleted += OnFileSystemEvent;
                    watcher.Renamed += OnFileSystemEvent;
                    watcher.Changed += OnFileSystemEvent;
                    _watchers.Add(watcher);
                }
                catch
                {
                    // Skip unreadable directory gracefully
                }
            }
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        if (_disposed) return;
        _debounceTimer.Change(120, Timeout.Infinite);
    }

    private void ClearWatchersLocked()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            ClearWatchersLocked();
            _debounceTimer.Dispose();
        }
    }
}
