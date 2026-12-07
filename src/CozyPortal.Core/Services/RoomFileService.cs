using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CozyPortal.Core.Models;

namespace CozyPortal.Core.Services;

public sealed class RoomFileService
{
    private const int MaxUndoHistory = 30;

    private static readonly string[] WarmSpinePalette =
    [
        "#C86D51", // terracotta
        "#5E8B7E", // sage green
        "#D4A359", // honey ochre
        "#7D6B91", // muted plum
        "#4E7A96", // dusty slate blue
        "#B95C6E", // rose clay
        "#8D7B68", // warm taupe
        "#6B9080", // eucalyptus
        "#C9896B", // apricot brick
        "#5A6E8C"  // denim ink
    ];

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".heic", ".ico"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".webm", ".avi"
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".ogg", ".m4a"
    };

    private static readonly HashSet<string> NoteExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".rtf"
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".csv", ".json", ".xml"
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".gz"
    };

    private readonly RoomConfig _config;
    private readonly IRecycleBinProvider _recycleBin;
    private readonly LinkedList<FileActionRecord> _undoStack = new();
    private readonly object _syncLock = new();

    public RoomFileService(RoomConfig config, IRecycleBinProvider? recycleBin = null)
    {
        _config = config;
        _recycleBin = recycleBin ?? new WindowsRecycleBinProvider();
    }

    public bool CanUndo
    {
        get
        {
            lock (_syncLock) return _undoStack.Count > 0;
        }
    }

    public string? LastUndoDescription
    {
        get
        {
            lock (_syncLock) return _undoStack.First?.Value.Description;
        }
    }

    public FurnitureZoneConfig? FindZone(string zoneId) =>
        _config.Zones.FirstOrDefault(z => string.Equals(z.Id, zoneId, StringComparison.OrdinalIgnoreCase));

    public string? HitTestZone(double normalizedX, double normalizedY)
    {
        foreach (var zone in _config.Zones)
        {
            if (zone.Hitbox.Contains(normalizedX, normalizedY))
            {
                return zone.Id;
            }
        }
        return null;
    }

    public DropResult HandleDrop(string zoneId, IReadOnlyList<string> sourcePaths)
    {
        var zone = FindZone(zoneId);
        if (zone is null)
        {
            return new DropResult(false, zoneId, "none", 0, Array.Empty<string>(), $"Unknown zone '{zoneId}'.");
        }

        if (sourcePaths is null || sourcePaths.Count == 0)
        {
            return new DropResult(false, zoneId, "none", 0, Array.Empty<string>(), "No files provided.");
        }

        var processedNames = new List<string>();
        var moveEntries = new List<FileMoveEntry>();
        var errors = new List<string>();

        foreach (var rawPath in sourcePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var isFile = File.Exists(rawPath);
            var isDir = !isFile && Directory.Exists(rawPath);
            if (!isFile && !isDir)
            {
                errors.Add($"Missing: {rawPath}");
                continue;
            }

            var name = Path.GetFileName(rawPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            if (zone.IsTrash)
            {
                if (_recycleBin.SendToRecycleBin(rawPath))
                {
                    processedNames.Add(name);
                }
                else
                {
                    errors.Add($"Failed to recycle: {name}");
                }
                continue;
            }

            try
            {
                Directory.CreateDirectory(zone.FolderPath);

                var fullSource = Path.GetFullPath(rawPath);
                var fullTargetDir = Path.GetFullPath(zone.FolderPath);
                var sourceParent = Path.GetDirectoryName(fullSource.TrimEnd(Path.DirectorySeparatorChar));

                if (string.Equals(sourceParent, fullTargetDir, StringComparison.OrdinalIgnoreCase))
                {
                    // Already in this zone; treat as no-op success for visual confirmation
                    processedNames.Add(name);
                    continue;
                }

                if (isDir && IsSubPathOf(fullTargetDir, fullSource))
                {
                    errors.Add($"Cannot move parent folder into itself: {name}");
                    continue;
                }

                var destination = GetUniqueDestinationPath(fullTargetDir, name, isDir);
                MovePathSafely(fullSource, destination, isDir);

                moveEntries.Add(new FileMoveEntry(fullSource, destination));
                processedNames.Add(Path.GetFileName(destination));
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }

        if (moveEntries.Count > 0)
        {
            var label = moveEntries.Count == 1
                ? $"Move '{Path.GetFileName(moveEntries[0].DestinationPath)}' -> {zone.DisplayName}"
                : $"Move {moveEntries.Count} items -> {zone.DisplayName}";

            PushUndo(new FileActionRecord(Guid.NewGuid(), DateTime.UtcNow, zone.Id, label, moveEntries));
        }

        var effect = zone.Id.ToLowerInvariant() switch
        {
            "bookshelf" => "shelve",
            "corkboard" => "pin",
            "inbox" => "inbox",
            "trash" => "trash",
            _ => "shelve"
        };

        return new DropResult(
            Success: processedNames.Count > 0,
            ZoneId: zone.Id,
            EffectType: effect,
            ProcessedCount: processedNames.Count,
            FileNames: processedNames,
            ErrorMessage: errors.Count > 0 ? string.Join("; ", errors) : null);
    }

    /// <summary>
    /// Safely COPIES files or shortcuts into a furniture zone (used by the '+' picker so Start Menu
    /// shortcuts or user source files are never removed from their original location).
    /// </summary>
    public DropResult CopyToZone(string zoneId, IReadOnlyList<string> sourcePaths)
    {
        var zone = FindZone(zoneId);
        if (zone is null || zone.IsTrash)
        {
            return new DropResult(false, zoneId, "none", 0, Array.Empty<string>(), $"Invalid target zone '{zoneId}'.");
        }

        if (sourcePaths is null || sourcePaths.Count == 0)
        {
            return new DropResult(false, zoneId, "none", 0, Array.Empty<string>(), "No files provided.");
        }

        Directory.CreateDirectory(zone.FolderPath);
        var targetDir = Path.GetFullPath(zone.FolderPath);
        var copiedNames = new List<string>();
        var errors = new List<string>();

        foreach (var rawPath in sourcePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(rawPath))
            {
                errors.Add($"Missing: {rawPath}");
                continue;
            }

            var name = Path.GetFileName(rawPath);
            try
            {
                var exactDest = Path.Combine(targetDir, name);
                if (File.Exists(exactDest))
                {
                    // Avoid creating duplicate copies of the exact same shortcut name if already present
                    copiedNames.Add(name);
                    continue;
                }

                File.Copy(rawPath, exactDest, overwrite: false);
                copiedNames.Add(name);
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }

        var effect = zone.Id.ToLowerInvariant() switch
        {
            "bookshelf" => "shelve",
            "corkboard" => "pin",
            "inbox" => "inbox",
            _ => "shelve"
        };

        return new DropResult(
            Success: copiedNames.Count > 0,
            ZoneId: zone.Id,
            EffectType: effect,
            ProcessedCount: copiedNames.Count,
            FileNames: copiedNames,
            ErrorMessage: errors.Count > 0 ? string.Join("; ", errors) : null);
    }

    /// <summary>
    /// Removes a placed file/shortcut copy from a furniture zone (sent safely to Recycle Bin).
    /// </summary>
    public (bool Success, string Message) RemoveFromZone(string zoneId, string fileName)
    {
        var zone = FindZone(zoneId);
        if (zone is null || zone.IsTrash || string.IsNullOrWhiteSpace(fileName))
        {
            return (false, "找不到對應的家具或檔案。");
        }

        var safeName = Path.GetFileName(fileName);
        var targetDir = Path.GetFullPath(zone.FolderPath);
        var fullTarget = Path.GetFullPath(Path.Combine(targetDir, safeName));

        if (!fullTarget.StartsWith(targetDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "不合法的檔案路徑。");
        }

        if (!File.Exists(fullTarget) && !Directory.Exists(fullTarget))
        {
            return (false, "該項目已不在這個位置。");
        }

        var ok = _recycleBin.SendToRecycleBin(fullTarget);
        return ok
            ? (true, $"已從 {zone.DisplayName} 取消放置：{Path.GetFileNameWithoutExtension(safeName)}")
            : (false, $"無法移除：{safeName}");
    }

    public (bool Success, string Message) UndoLastAction()
    {
        FileActionRecord? record;
        lock (_syncLock)
        {
            if (_undoStack.Count == 0)
            {
                return (false, "Nothing to undo.");
            }

            record = _undoStack.First!.Value;
            _undoStack.RemoveFirst();
        }

        var restored = 0;
        foreach (var entry in record.Entries)
        {
            var isFile = File.Exists(entry.DestinationPath);
            var isDir = !isFile && Directory.Exists(entry.DestinationPath);
            if (!isFile && !isDir) continue;

            try
            {
                var targetDir = Path.GetDirectoryName(entry.SourcePath)!;
                Directory.CreateDirectory(targetDir);
                var originalName = Path.GetFileName(entry.SourcePath);
                var restoreTarget = (File.Exists(entry.SourcePath) || Directory.Exists(entry.SourcePath))
                    ? GetUniqueDestinationPath(targetDir, originalName, isDir)
                    : entry.SourcePath;

                MovePathSafely(entry.DestinationPath, restoreTarget, isDir);
                restored++;
            }
            catch
            {
                // Best-effort restore of remaining items
            }
        }

        return restored > 0
            ? (true, $"Undid: {record.Description}")
            : (false, "Items were already moved or deleted.");
    }

    public string CreateQuickNote(string content, string? zoneId = "corkboard")
    {
        var zone = FindZone(zoneId ?? "corkboard") ?? _config.Zones.First(z => !z.IsTrash);
        Directory.CreateDirectory(zone.FolderPath);

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var path = GetUniqueDestinationPath(zone.FolderPath, $"Note_{stamp}.txt", isDirectory: false);
        File.WriteAllText(path, content.Trim());
        return path;
    }

    public string SaveScreenshotToCorkboard(byte[] pngBytes)
    {
        var zone = FindZone("corkboard") ?? _config.Zones.First(z => !z.IsTrash);
        Directory.CreateDirectory(zone.FolderPath);

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var path = GetUniqueDestinationPath(zone.FolderPath, $"Capture_{stamp}.png", isDirectory: false);
        File.WriteAllBytes(path, pngBytes);
        return path;
    }

    public IReadOnlyList<ZoneSnapshot> GetAllZoneSnapshots()
    {
        return _config.Zones.Select(GetZoneSnapshot).ToList();
    }

    public ZoneSnapshot GetZoneSnapshot(FurnitureZoneConfig zone)
    {
        if (zone.IsTrash || string.IsNullOrWhiteSpace(zone.FolderPath) || !Directory.Exists(zone.FolderPath))
        {
            return new ZoneSnapshot(zone.Id, zone.DisplayName, zone.HintText, zone.FolderPath, zone.IsTrash, 0, 0, Array.Empty<RoomFileItem>());
        }

        var entries = new List<RoomFileItem>();
        try
        {
            var dirInfo = new DirectoryInfo(zone.FolderPath);
            var rawEntries = dirInfo
                .EnumerateFileSystemInfos()
                .Where(e => !e.Attributes.HasFlag(FileAttributes.Hidden) && !e.Attributes.HasFlag(FileAttributes.System))
                .OrderByDescending(e => e.LastWriteTimeUtc)
                .ToList();

            var totalCount = rawEntries.Count;
            var maxVisible = System.Math.Max(1, zone.MaxVisibleItems);

            foreach (var info in rawEntries.Take(maxVisible))
            {
                var isDir = info is DirectoryInfo;
                var ext = isDir ? string.Empty : info.Extension;
                var size = info is FileInfo fi ? fi.Length : 0L;
                var display = isDir ? info.Name : Path.GetFileNameWithoutExtension(info.Name);
                var hash = ComputeStableHash(info.Name);

                entries.Add(new RoomFileItem(
                    FullPath: info.FullName,
                    FileName: info.Name,
                    DisplayTitle: string.IsNullOrWhiteSpace(display) ? info.Name : display,
                    Extension: ext.ToLowerInvariant(),
                    Category: ClassifyCategory(ext, isDir),
                    SizeBytes: size,
                    LastModifiedUtc: info.LastWriteTimeUtc,
                    SpineColor: WarmSpinePalette[hash % WarmSpinePalette.Length],
                    TiltDeg: ((int)(hash % 11) - 5) * 0.9, // -4.5 to +4.5 deg
                    HeightRatio: 0.72 + ((int)(hash % 29) / 100.0) // 0.72 to 1.00
                ));
            }

            var overflow = System.Math.Max(0, totalCount - entries.Count);
            return new ZoneSnapshot(zone.Id, zone.DisplayName, zone.HintText, zone.FolderPath, false, totalCount, overflow, entries);
        }
        catch
        {
            return new ZoneSnapshot(zone.Id, zone.DisplayName, zone.HintText, zone.FolderPath, false, 0, 0, Array.Empty<RoomFileItem>());
        }
    }

    public static string GetUniqueDestinationPath(string targetDirectory, string fileName, bool isDirectory)
    {
        var candidate = Path.Combine(targetDirectory, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
        {
            return candidate;
        }

        var stem = isDirectory ? fileName : Path.GetFileNameWithoutExtension(fileName);
        var ext = isDirectory ? string.Empty : Path.GetExtension(fileName);

        for (var i = 1; i < 10_000; i++)
        {
            var next = Path.Combine(targetDirectory, $"{stem} ({i}){ext}");
            if (!File.Exists(next) && !Directory.Exists(next))
            {
                return next;
            }
        }

        return Path.Combine(targetDirectory, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static void MovePathSafely(string source, string destination, bool isDirectory)
    {
        if (!isDirectory)
        {
            File.Move(source, destination);
            return;
        }

        try
        {
            Directory.Move(source, destination);
        }
        catch (IOException)
        {
            // Cross-volume directory move fallback: copy recursively then delete original
            CopyDirectoryRecursive(source, destination);
            Directory.Delete(source, recursive: true);
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)));
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryRecursive(subDir, Path.Combine(destDir, Path.GetFileName(subDir)));
        }
    }

    private static bool IsSubPathOf(string candidateChild, string potentialParent)
    {
        var parentWithSep = potentialParent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var childWithSep = candidateChild.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return childWithSep.StartsWith(parentWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private void PushUndo(FileActionRecord record)
    {
        lock (_syncLock)
        {
            _undoStack.AddFirst(record);
            while (_undoStack.Count > MaxUndoHistory)
            {
                _undoStack.RemoveLast();
            }
        }
    }

    private static FileCategory ClassifyCategory(string ext, bool isDirectory)
    {
        if (isDirectory) return FileCategory.Folder;
        if (ImageExtensions.Contains(ext)) return FileCategory.Image;
        if (VideoExtensions.Contains(ext)) return FileCategory.Video;
        if (AudioExtensions.Contains(ext)) return FileCategory.Audio;
        if (NoteExtensions.Contains(ext)) return FileCategory.Note;
        if (DocumentExtensions.Contains(ext)) return FileCategory.Document;
        if (ArchiveExtensions.Contains(ext)) return FileCategory.Archive;
        return FileCategory.Other;
    }

    private static uint ComputeStableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var c in text)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
